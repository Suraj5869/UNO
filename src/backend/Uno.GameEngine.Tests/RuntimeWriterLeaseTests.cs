using Npgsql;
using Uno.Api.Rooms;

[Collection("Runtime writer lease")]
public sealed class RuntimeWriterLeaseTests
{
    [Fact]
    public async Task CompetingWriterRejectedAndLeaseReleasedAfterFailure()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI"));
            return;
        }
        await using var source = NpgsqlDataSource.Create(cs);
        var first = await RuntimeWriterLease.AcquireAsync(source, CancellationToken.None);
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => RuntimeWriterLease.AcquireAsync(source, CancellationToken.None));
        }
        finally { await first.DisposeAsync(); }
        await first.DisposeAsync();
        await using var second = await RuntimeWriterLease.AcquireAsync(source, CancellationToken.None);
        Assert.Equal(System.Data.ConnectionState.Open, second.Connection.State);
    }
}
