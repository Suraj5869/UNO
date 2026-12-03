using Uno.Api.Rooms;
using Uno.GameEngine;

public sealed class DeploymentDrainTests
{
    [Fact]
    public void HandoverRestoresMatchAndExtendsTurnDeadline()
    {
        var rooms = new RoomStore();
        var match = rooms.CreatePractice("Player", 1, BotDifficulty.Easy, UnoRuleSet.Official, null);
        var game = match.Room.Game!;
        var deadline = game.TurnDeadlineUtc;
        var checkpoint = rooms.ExportRuntime(handover: true);
        var restored = new RoomStore(clock: new FutureClock());
        restored.RestoreRuntime(checkpoint);
        var recovered = restored.GetByCode(match.Room.Code).Game!;
        Assert.Equal(game.MatchId, recovered.MatchId);
        Assert.True(recovered.TurnDeadlineUtc >= deadline.AddSeconds(29));
        Assert.Equal(game.CurrentPlayerIndex, recovered.CurrentPlayerIndex);
        Assert.Equal(match.PlayerId, restored.AuthorizeParticipant(match.Room.Code, match.AccessToken));
    }
    private sealed class FutureClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddSeconds(30);
    }

    [Fact]
    public void DrainBlocksNewMatchesButPreservesExistingGame()
    {
        var rooms = new RoomStore();
        var match = rooms.CreatePractice("Player", 1, BotDifficulty.Easy, UnoRuleSet.Official, null);
        var id = Guid.NewGuid();
        var status = rooms.BeginDeployment(id, 30);
        Assert.True(status.Draining);
        Assert.Equal(1, status.ActiveMatches);
        Assert.Throws<InvalidOperationException>(() => rooms.CreatePractice("Other", 1, BotDifficulty.Easy, UnoRuleSet.Official, null));
        Assert.Throws<InvalidOperationException>(() => rooms.FindMatch("Other"));
        Assert.Throws<InvalidOperationException>(() => rooms.PlayAgain(match.Room.Code, match.AccessToken));
        Assert.Equal(match.PlayerId, rooms.AuthorizeParticipant(match.Room.Code, match.AccessToken));
        Assert.Equal(GameStatus.InProgress, match.Room.Game!.Status);
        rooms.CancelDeployment(Guid.NewGuid());
        Assert.True(rooms.GetDeploymentStatus().Draining);
        rooms.CancelDeployment(id);
        Assert.False(rooms.GetDeploymentStatus().Draining);
        rooms.FindMatch("Other");
    }
}
