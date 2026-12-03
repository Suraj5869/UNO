using Uno.Api.Rooms;
using Uno.GameEngine;

public sealed class VariantIsolationTests
{
    [Fact]
    public void UnsupportedRequestsDoNotCreateRooms()
    {
        var store = new RoomStore();
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Create(new CreateRoomRequest("Alice", Variant: GameVariant.Flip)));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.FindMatch("Alice", variant: GameVariant.NoMercy));
        Assert.Throws<ArgumentOutOfRangeException>(() => BotStrategies.Resolve(GameVariant.Flip));
        var room = store.Create(new CreateRoomRequest("Alice"));
        Assert.Equal(GameVariant.Classic, room.Room.Variant);
        Assert.Equal(GameVariant.Classic, RoomResponse.From(room.Room).Variant);
    }

    [Fact]
    public async Task CleanupAndJoinPreserveLiveRoomCredentials()
    {
        var store = new RoomStore();
        var host = store.Create(new CreateRoomRequest("Alice"));
        var cleanup = Task.Run(() => { for (var i=0; i<100; i++) store.CleanupEmptyRooms(); });
        var join = Task.Run(() => store.Join(host.Room.Code, "Bob"));
        await Task.WhenAll(cleanup, join);
        Assert.Equal(host.PlayerId, store.AuthorizeParticipant(host.Room.Code, host.AccessToken));
        Assert.Equal(join.Result.PlayerId, store.AuthorizeParticipant(host.Room.Code, join.Result.AccessToken));
    }

    [Fact]
    public void ClassicBotStrategyChoosesOnlyFromLegalCards()
    {
        var game = UnoGameFactory.CreateGame(new[]{"Alice","Bob"}, new Random(42));
        var strategy = BotStrategies.Resolve(GameVariant.Classic);
        var legal = strategy.LegalCards(game);
        foreach (var difficulty in Enum.GetValues<BotDifficulty>())
        {
            if (legal.Length == 0) continue;
            var choice = strategy.Choose(game, legal, difficulty);
            Assert.Contains(choice.Card, legal);
        }
    }
}
