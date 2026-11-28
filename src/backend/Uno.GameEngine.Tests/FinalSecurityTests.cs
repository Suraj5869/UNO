using System.Reflection;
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
}
