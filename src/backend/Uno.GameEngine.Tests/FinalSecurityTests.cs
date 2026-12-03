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

[Collection("Runtime writer lease")]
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
        var ips=new UnoHubThrottle.SharedBuckets(100);
        var seats=new UnoHubThrottle.SharedBuckets(100);
        for(var i=0;i<100;i++) Assert.Equal(UnoHubThrottle.Admission.Allowed,ips.Acquire(i.ToString(),0));
        var overflow=ips.Acquire("overflow",0);
        Assert.Equal(UnoHubThrottle.Admission.Capacity,overflow);
        Assert.False(UnoHubThrottle.AllowsInvocation(overflow,null));
        Assert.True(UnoHubThrottle.AllowsInvocation(overflow,seats.Acquire("valid-seat",0)));
        Assert.False(UnoHubThrottle.AllowsInvocation(UnoHubThrottle.Admission.Throttled,UnoHubThrottle.Admission.Allowed));
        Assert.False(UnoHubThrottle.AllowsInvocation(overflow,UnoHubThrottle.Admission.Throttled));
        Assert.False(UnoHubThrottle.AllowsInvocation(overflow,UnoHubThrottle.Admission.Capacity));
        Assert.Equal(100,ips.Count);
        Assert.Equal(1,seats.Count);
    }

    [Fact]
    public void LimiterCleanupIsBoundedAndPreservesActiveBuckets()
    {
        var buckets=new UnoHubThrottle.SharedBuckets(200);
        for(var i=0;i<200;i++) Assert.Equal(UnoHubThrottle.Admission.Allowed,buckets.Acquire(i.ToString(),0));
        Assert.Equal(UnoHubThrottle.Admission.Allowed,buckets.Acquire("199",60000));
        Assert.Equal(UnoHubThrottle.Admission.Allowed,buckets.Acquire("new",60001));
        Assert.Equal(137,buckets.Count);
        Assert.Equal(UnoHubThrottle.Admission.Allowed,buckets.Acquire("199",60001));
        Assert.Equal(73,buckets.Count);
        var single=new UnoHubThrottle.SharedBuckets(1);
        for(var i=0;i<40;i++) Assert.Equal(UnoHubThrottle.Admission.Allowed,single.Acquire("seat",0));
        Assert.Equal(UnoHubThrottle.Admission.Throttled,single.Acquire("seat",0));
        Assert.Equal(UnoHubThrottle.Admission.Allowed,single.Acquire("seat",50));
    }

    [Fact]
    public async Task EstablishedCheckpointCannotBeRecreatedAfterDeletion()
    {
        var cs=Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if(string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true",Environment.GetEnvironmentVariable("CI"));
            return;
        }
        await using var db=new NpgsqlConnection(cs);
        await db.OpenAsync();
        await using var tx=await db.BeginTransactionAsync();
        try
        {
            await db.ExecuteAsync("delete from uno.runtime_checkpoint where id=1",transaction:tx);
            Assert.Equal(0,await RuntimeRecoveryService.WriteCheckpoint(db,"{}",1,0,true,default));
            Assert.Equal(0,await RuntimeRecoveryService.WriteCheckpoint(db,"{}",8,7,true,default));
            Assert.Equal(0L,await db.ExecuteScalarAsync<long>("select count(*) from uno.runtime_checkpoint where id=1",transaction:tx));
            Assert.Equal(1,await RuntimeRecoveryService.WriteCheckpoint(db,"{}",1,0,false,default));
            Assert.Equal(0,await RuntimeRecoveryService.WriteCheckpoint(db,"{}",2,0,true,default));
            Assert.Equal(1,await RuntimeRecoveryService.WriteCheckpoint(db,"{}",2,1,true,default));
        }
        finally { await tx.RollbackAsync(); }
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
    [Fact]
    public void IndependentAnchorRejectsRollbackMissingAndChangedDigest()
    {
        const string json = """{"Version":2,"Nonce":"abc","Ciphertext":"def","Tag":"ghi","Generation":8}""";
        const string reordered = """{"Generation":8,"Tag":"ghi","Ciphertext":"def","Nonce":"abc","Version":2}""";
        var anchor=new CheckpointAnchor.AnchorRow(8,CheckpointAnchor.Digest(json));
        CheckpointAnchor.Verify(anchor,8,reordered);
        Assert.Throws<InvalidOperationException>(()=>CheckpointAnchor.Verify(anchor,7,json));
        Assert.Throws<InvalidOperationException>(()=>CheckpointAnchor.Verify(null,8,json));
        Assert.Throws<InvalidOperationException>(()=>CheckpointAnchor.Verify(anchor,8,json.Replace("def","xyz")));
    }
}
