using Uno.Api.Rooms;
using Uno.GameEngine;

public sealed class DeploymentDrainTests
{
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
