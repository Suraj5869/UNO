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
        var ids = Enumerable.Range(0, 505).Select(_ => Guid.NewGuid()).ToArray();
        var publicIds = new Guid[ids.Length];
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
            // Fill 49 outgoing pending slots, then race for the final slot.
            await db.ExecuteAsync("insert into uno.friendships(requester_id,recipient_id,status) select @sender,unnest(@targets),'pending'",new {sender=ids[0],targets=ids.Skip(3).Take(49).ToArray()});
            var quota=await Task.WhenAll(Controller(ids[0]).RequestFriend(new(publicIds[52]),default),Controller(ids[0]).RequestFriend(new(publicIds[53]),default));
            Assert.Single(quota.OfType<NoContentResult>());
            Assert.Single(quota.OfType<ConflictObjectResult>());
            Assert.Equal(50L,await db.ExecuteScalarAsync<long>("select count(*) from uno.friendships where requester_id=@id and status='pending'",new {id=ids[0]}));
            // Independent recipient quota: 49 incoming requests, two competing senders.
            await db.ExecuteAsync("insert into uno.friendships(requester_id,recipient_id,status) select unnest(@senders),@recipient,'pending'",new {senders=ids.Skip(54).Take(49).ToArray(),recipient=ids[2]});
            var incoming=await Task.WhenAll(Controller(ids[103]).RequestFriend(new(publicIds[2]),default),Controller(ids[104]).RequestFriend(new(publicIds[2]),default));
            Assert.Single(incoming.OfType<NoContentResult>());
            Assert.Single(incoming.OfType<ConflictObjectResult>());
            Assert.Equal(50L,await db.ExecuteScalarAsync<long>("select count(*) from uno.friendships where recipient_id=@id and status='pending'",new {id=ids[2]}));
            // Fill 499 accepted relationships and race for the last total slot.
            await db.ExecuteAsync("insert into uno.friendships(requester_id,recipient_id,status) select @owner,unnest(@targets),'accepted'",new {owner=ids[504],targets=ids.Take(499).ToArray()});
            var total=await Task.WhenAll(Controller(ids[504]).RequestFriend(new(publicIds[499]),default),Controller(ids[504]).RequestFriend(new(publicIds[500]),default));
            Assert.Single(total.OfType<NoContentResult>());
            Assert.Single(total.OfType<ConflictObjectResult>());
            Assert.Equal(500L,await db.ExecuteScalarAsync<long>("select count(*) from uno.friendships where @id in(requester_id,recipient_id)",new {id=ids[504]}));
            var room=rooms.Create(new("Test",10),ids[0]);
            rooms.BindSession(room.PlayerId,sid);
            var invite=new SocialController.Invite(publicIds[1],room.Room.Code,room.AccessToken);
            var invitations=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Controller(ids[0]).InviteFriend(invite,default)));
            Assert.Single(invitations.OfType<NoContentResult>());
            Assert.Equal(7,invitations.OfType<ConflictObjectResult>().Count());
            var oldInvitationId=await db.ExecuteScalarAsync<Guid>("select id from uno.live_room_invitations where sender_id=@id",new {id=ids[0]});
            Assert.IsType<ConflictObjectResult>(await Controller(ids[0]).InviteFriend(invite with { RoomCode=" "+invite.RoomCode.ToLowerInvariant()+" " },default));
            await db.ExecuteAsync("update uno.live_room_invitations set expires_at=now()-interval '1 second' where sender_id=@id",new {id=ids[0]});
            var renewed=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Controller(ids[0]).InviteFriend(invite,default)));
            Assert.Single(renewed.OfType<NoContentResult>());
            Assert.Equal(7,renewed.OfType<ConflictObjectResult>().Count());
            var invitationId=await db.ExecuteScalarAsync<Guid>("select id from uno.live_room_invitations where sender_id=@id",new {id=ids[0]});
            Assert.NotEqual(oldInvitationId,invitationId);
            Assert.IsType<NotFoundResult>(await Controller(ids[1]).Respond(new(oldInvitationId,true),default));
            Assert.IsType<NotFoundResult>(await Controller(ids[2]).Respond(new(invitationId,true),default));
            var responses=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Controller(ids[1]).Respond(new(invitationId,true),default)));
            Assert.Single(responses.OfType<OkObjectResult>());
            Assert.Equal(7,responses.OfType<NotFoundResult>().Count());
            await Task.WhenAll(Controller(ids[0]).InviteFriend(invite,default),Controller(ids[1]).Remove(new(publicIds[0]),default));
            Assert.Equal(0L,await db.ExecuteScalarAsync<long>("select count(*) from uno.live_room_invitations where sender_id=@id",new {id=ids[0]}));
        }
        finally { await db.ExecuteAsync("delete from uno.users where id=any(@ids)",new {ids}); }
    }
}
