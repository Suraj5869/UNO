using System.Reflection;
using Dapper;
using Npgsql;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Uno.Api.Controllers;
using Uno.Api.Hubs;

public sealed class FinalSecurityTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(10001)]
    [InlineData(int.MaxValue)]
    public async Task HistoryRejectsUnboundedOffsets(int offset)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var controller = new ProgressionController(services)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", Guid.NewGuid().ToString()) }, "test"))
                }
            }
        };
        Assert.IsType<BadRequestResult>(await controller.History(offset));
    }

    [Fact]
    public void SharedLimiterCapacityIsIndependentAcrossPartitions()
    {
        var acquire = typeof(UnoHubThrottle).GetMethod("AcquireShared", BindingFlags.NonPublic | BindingFlags.Static)!;
        var ips = new Dictionary<string,(double Tokens,long Updated)>();
        var seats = new Dictionary<string,(double Tokens,long Updated)>();
        for (var i = 0; i < 10000; i++)
            Assert.True((bool)acquire.Invoke(null, new object[] { ips, i.ToString() })!);
        Assert.False((bool)acquire.Invoke(null, new object[] { ips, "overflow" })!);
        Assert.True((bool)acquire.Invoke(null, new object[] { seats, "valid-seat" })!);
        Assert.Equal(10000, ips.Count);
        Assert.Single(seats);
    }
    [Fact]
    public async Task CheckpointWriterLeaseExcludesSecondDatabaseSession()
    {
        var cs=Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true",Environment.GetEnvironmentVariable("CI"));
            return;
        }
        await using var first=new NpgsqlConnection(cs);
        await using var second=new NpgsqlConnection(cs);
        await first.OpenAsync();
        await second.OpenAsync();
        Assert.True(await first.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(120603)"));
        try { Assert.False(await second.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(120603)")); }
        finally { await first.ExecuteAsync("select pg_advisory_unlock(120603)"); }
        Assert.True(await second.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(120603)"));
        await second.ExecuteAsync("select pg_advisory_unlock(120603)");
    }
}
