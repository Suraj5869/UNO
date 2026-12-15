using Uno.GameEngine;
using Uno.Api.Rooms;
using Npgsql;

[Collection("Runtime writer lease")]
public sealed class RuntimeHandoverTests
{
    [Fact]
    public async Task DrainRejectsNewWorkAndWaitsForAdmittedOperation()
    {
        var admission = new RuntimeAdmission();
        var ticket = admission.TryEnter();
        Assert.NotNull(ticket);
        var drain = admission.DrainAsync();
        Assert.False(drain.IsCompleted);
        Assert.Null(admission.TryEnter());
        ticket!.Dispose();
        await drain;
        Assert.False(admission.Active);
    }

    [Fact]
    public async Task DrainDisconnectsIdleClientsAfterAdmittedWork()
    {
        var admission = new RuntimeAdmission();
        var disconnected = false;
        Assert.True(admission.RegisterConnection("client", () => disconnected = true));
        using var ticket = admission.TryEnter();
        var drain = admission.DrainAsync();
        Assert.False(disconnected);
        Assert.False(admission.RegisterConnection("late", () => {}));
        ticket!.Dispose();
        await drain;
        Assert.True(disconnected);
    }

    [Fact]
    public async Task AbandonedReplacementAllowsPreviousOwnerToRecover()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs)) { Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI")); return; }
        await using var source = NpgsqlDataSource.Create(cs);
        await using var owner = await RuntimeWriterLease.AcquireAsync(source, CancellationToken.None);
        Assert.Null(await RuntimeWriterLease.TryRecoverAsync(source, CancellationToken.None));
        await owner.DisposeAsync();
        await using var recovered = await RuntimeWriterLease.TryRecoverAsync(source, CancellationToken.None);
        Assert.NotNull(recovered);
    }

    [Fact]
    public async Task MultiplayerCheckpointTransfersBetweenExclusiveOwners()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs)) { Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI")); return; }
        await using var source = NpgsqlDataSource.Create(cs);
        await using var owner = await RuntimeWriterLease.AcquireAsync(source, CancellationToken.None);
        var first = new RoomStore();
        var host = first.Create(new CreateRoomRequest("Host", 2, UnoRuleSet.Official));
        var guest = first.Join(host.Room.Code, "Guest");
        first.StartGame(host.Room.Code, host.AccessToken);
        var before = host.Room.Game!.ExportCheckpoint();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var replacement = RuntimeWriterLease.AcquireForDeploymentAsync(source, timeout.Token);
        while (!await owner.HandoverRequestedAsync(timeout.Token)) await Task.Delay(50, timeout.Token);
        var admission = new RuntimeAdmission();
        await admission.DrainAsync();
        var checkpoint = first.ExportRuntime(handover: true);
        await owner.DisposeAsync();
        await using var next = await replacement;
        await next.VerifyOwnershipAsync(timeout.Token);
        var second = new RoomStore();
        second.RestoreRuntime(checkpoint);
        var after = second.GetByCode(host.Room.Code).Game!.ExportCheckpoint();
        Assert.Equal(before.MatchId, after.MatchId);
        Assert.Equal(before.Index, after.Index);
        Assert.Equal(before.Draw, after.Draw);
        Assert.Equal(before.Discard, after.Discard);
        Assert.Equal(before.Players.SelectMany(x => x.Hand), after.Players.SelectMany(x => x.Hand));
        Assert.Equal(host.PlayerId, second.AuthorizeParticipant(host.Room.Code, host.AccessToken));
        Assert.Equal(guest.PlayerId, second.AuthorizeParticipant(host.Room.Code, guest.AccessToken));
    }

    [Fact]
    public async Task SharedAdvisoryLockDoesNotAuthorizeCheckpointWriter()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs)) { Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI")); return; }
        await using var source = NpgsqlDataSource.Create(cs);
        await using var owner = await RuntimeWriterLease.AcquireAsync(source, CancellationToken.None);
        await using var command = owner.Connection.CreateCommand();
        command.CommandText = "select pg_advisory_unlock(120603); select pg_advisory_lock_shared(120603)";
        await command.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => owner.VerifyOwnershipAsync(CancellationToken.None));
        }
        finally
        {
            command.CommandText = "select pg_advisory_unlock_shared(120603)";
            await command.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task ReplacementRequestsAndAcquiresExclusiveWriter()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs)) { Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI")); return; }
        await using var source = NpgsqlDataSource.Create(cs);
        await using var owner = await RuntimeWriterLease.AcquireAsync(source, CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var replacement = RuntimeWriterLease.AcquireForDeploymentAsync(source, timeout.Token);
        while (!await owner.HandoverRequestedAsync(timeout.Token)) await Task.Delay(50, timeout.Token);
        Assert.False(replacement.IsCompleted);
        await owner.DisposeAsync();
        await using var next = await replacement;
        Assert.False(await next.HandoverRequestedAsync(timeout.Token));
    }
}
