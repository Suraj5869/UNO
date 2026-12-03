using Uno.Api.Rooms;

public sealed class BotUnoPolicyTests
{
    [Fact]
    public void DeclarationDecisionIsStableAndDifficultyControlsDelay()
    {
        var match=Guid.NewGuid(); var player=Guid.NewGuid(); var deadline=DateTimeOffset.UtcNow;
        foreach(var difficulty in Enum.GetValues<BotDifficulty>())
        {
            var decision=BotUnoPolicy.ShouldDeclare(match,player,deadline,difficulty);
            Assert.Equal(decision,BotUnoPolicy.ShouldDeclare(match,player,deadline,difficulty));
            Assert.InRange(BotUnoPolicy.DelayMilliseconds(difficulty),1,2500);
        }
        Assert.True(BotUnoPolicy.DelayMilliseconds(BotDifficulty.Hard)<BotUnoPolicy.DelayMilliseconds(BotDifficulty.Easy));
    }
}
