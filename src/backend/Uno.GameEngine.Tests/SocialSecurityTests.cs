using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Uno.Api.Controllers;
using Uno.Api.Rooms;

public sealed class SocialSecurityTests
{
    [Fact]
    public async Task ConcurrentRequestsAndInvitationsAreAtomic()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI"));
            return;
        }
        await using var source = NpgsqlDataSource.Create(cs);
        await using var db = await source.OpenConnectionAsync();
        using var services = new ServiceCollection().AddSingleton(source).BuildServiceProvider();
        var rooms = new RoomStore();
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        var publicIds = new Guid[3];
        var sid = Guid.NewGuid();
        SocialController Controller(Guid id) => new(services, rooms)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", id.ToString()), new Claim("sid", sid.ToString()) }, "test"))
            }}
        };
        try
        {
            for (var i=0; i<ids.Length; i++)
            {
                var id=ids[i];
                await db.ExecuteAsync("insert into uno.users(id,email,password_hash) values(@id,@email,'test')",new {id,email=id+"@example.test"});
                publicIds[i]=await db.ExecuteScalarAsync<Guid>("insert into uno.player_profiles(user_id,display_name) values(@id,'Test') returning public_player_id",new {id});
            }
            var results=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Controller(ids[0]).RequestFriend(new(publicIds[1]),default)));
            Assert.Single(results.OfType<NoContentResult>());
            Assert.Equal(7,results.OfType<ConflictObjectResult>().Count());
            Assert.IsType<NoContentResult>(await Controller(ids[1]).Accept(new(publicIds[0]),default));
            var room=rooms.Create(new("Test",10),ids[0]);
            rooms.BindSession(room.PlayerId,sid);
            var invite=new SocialController.Invite(publicIds[1],room.Room.Code,room.AccessToken);
            var invitations=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Controller(ids[0]).InviteFriend(invite,default)));
            Assert.Single(invitations.OfType<NoContentResult>());
            Assert.Equal(7,invitations.OfType<ConflictObjectResult>().Count());
            var invitationId=await db.ExecuteScalarAsync<Guid>("select id from uno.live_room_invitations where sender_id=@id",new {id=ids[0]});
            Assert.IsType<NotFoundResult>(await Controller(ids[2]).Respond(new(invitationId,true),default));
            var responses=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Controller(ids[1]).Respond(new(invitationId,true),default)));
            Assert.Single(responses.OfType<OkObjectResult>());
            Assert.Equal(7,responses.OfType<NotFoundResult>().Count());
        }
        finally { await db.ExecuteAsync("delete from uno.users where id=any(@ids)",new {ids}); }
    }
}
