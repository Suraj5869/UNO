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
