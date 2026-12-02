using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.FileProviders;
using Uno.Api.Rooms;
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
    private sealed class ProductionEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task ProductionStartupRejectsPrivilegedDatabaseLogin()
    {
        var cs=Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true",Environment.GetEnvironmentVariable("CI"));
            return;
        }
        await using var source=NpgsqlDataSource.Create(cs);
        using var services=new ServiceCollection().AddSingleton(source)
            .AddSingleton<IHostEnvironment>(new ProductionEnvironment())
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["Security:CheckpointKey"]=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)) }).Build())
            .BuildServiceProvider();
        using var recovery=new RuntimeRecoveryService(new RoomStore(),services,NullLogger<RuntimeRecoveryService>.Instance);
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>recovery.StartAsync(default));
        Assert.Contains("Unsafe effective database runtime privileges",error.Message);
        Assert.False(recovery.Healthy);
    }

    [Fact]
    public async Task InvitationCleanupDeletesExpiredRowsInBoundedBatches()
    {
        var cs=Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true",Environment.GetEnvironmentVariable("CI"));
            return;
        }
        await using var db=new NpgsqlConnection(cs);
        await db.OpenAsync();
        var sender=Guid.NewGuid();
        var recipient=Guid.NewGuid();
        await using var tx=await db.BeginTransactionAsync();
        try
        {
            await db.ExecuteAsync("insert into uno.users(id,email,password_hash) values(@sender,@a,'test'),(@recipient,@b,'test')",new {sender,recipient,a=sender+"@example.test",b=recipient+"@example.test"},tx);
            await db.ExecuteAsync("insert into uno.live_room_invitations(sender_id,recipient_id,room_code,expires_at) select @sender,@recipient,'cleanup-'||g,now()-interval '1 day' from generate_series(1,1001) g",new {sender,recipient},tx);
            await db.ExecuteAsync("insert into uno.live_room_invitations(sender_id,recipient_id,room_code) values(@sender,@recipient,'active')",new {sender,recipient},tx);
            Assert.Equal(1000,await RuntimeRecoveryService.CleanupExpiredInvitations(db,default));
            Assert.Equal(1L,await db.ExecuteScalarAsync<long>("select count(*) from uno.live_room_invitations where sender_id=@sender and expires_at<=now()",new {sender},tx));
            Assert.Equal(1,await RuntimeRecoveryService.CleanupExpiredInvitations(db,default));
            Assert.Equal("active",await db.ExecuteScalarAsync<string>("select room_code from uno.live_room_invitations where sender_id=@sender",new {sender},tx));
        }
        finally { await tx.RollbackAsync(); }
    }
    [Theory]
    [InlineData("0.0.0.0",false)]
    [InlineData("::",false)]
    [InlineData("::ffff:0.0.0.0",false)]
    [InlineData("224.0.0.1",false)]
    [InlineData("255.255.255.255",false)]
    [InlineData("ff02::1",false)]
    [InlineData("192.0.2.1",true)]
    [InlineData("2001:db8::1",true)]
    public void TrustedProxyMustBeUnicast(string address,bool expected)
    {
        Assert.Equal(expected,Uno.Api.Authentication.ProductionConfiguration.IsTrustedProxyAddress(address));
    }
}
