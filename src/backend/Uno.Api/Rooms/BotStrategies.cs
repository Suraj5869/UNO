using Uno.GameEngine;

namespace Uno.Api.Rooms;

public interface IBotStrategy
{
    UnoCard[] LegalCards(UnoGameState game);
    (UnoCard Card, CardColor Color) Choose(UnoGameState game, UnoCard[] legal, BotDifficulty difficulty);
}

public static class BotStrategies
{
    public static IBotStrategy Resolve(GameVariant variant) => variant switch
    {
        GameVariant.Classic => new ClassicBotStrategy(),
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };
}

public sealed class ClassicBotStrategy : IBotStrategy
{
    public UnoCard[] LegalCards(UnoGameState game)
    {
        var hand=game.CurrentPlayer.Hand;
        var legal=hand.Where(c=>
            (hand.Count>1 || c.Type==CardType.Number) &&
            (!game.CanPassAfterDraw || c==game.JustDrawnCardForCurrentPlayer) &&
            (game.PendingDrawAmount>0
                ? game.RuleSet==UnoRuleSet.House && c.Type==game.PendingDrawType
                : c.Type is CardType.Wild or CardType.WildDrawFour || c.Color==game.ActiveColor ||
                  (c.Type==game.TopDiscard.Type && (c.Type!=CardType.Number || c.Number==game.TopDiscard.Number))) &&
            (c.Type!=CardType.WildDrawFour || !hand.Any(h=>h.Color==game.ActiveColor && h.Type is not (CardType.Wild or CardType.WildDrawFour)))).ToArray();
        if(game.IsWildDrawFourChallengePending && game.RuleSet!=UnoRuleSet.House) legal=[];
        return legal;
    }

    public (UnoCard Card, CardColor Color) Choose(UnoGameState game, UnoCard[] legal, BotDifficulty difficulty)
    {
        var hand=game.CurrentPlayer.Hand;
            var nextIndex=(game.CurrentPlayerIndex+game.TurnDirection+game.Players.Count)%game.Players.Count;
            var threatened=game.Players[nextIndex].Hand.Count<=2;
            int Score(UnoCard c) => (c.Type is CardType.Wild or CardType.WildDrawFour ? -5 : hand.Count(h=>h.Color==c.Color))
                +(difficulty==BotDifficulty.Hard && threatened && c.Type is CardType.Skip or CardType.DrawTwo or CardType.WildDrawFour ? 20:0);
            var card=difficulty==BotDifficulty.Easy?legal[Random.Shared.Next(legal.Length)]:legal.OrderByDescending(Score).First();
            var color=card.Type is CardType.Wild or CardType.WildDrawFour
                ? new[]{CardColor.Red,CardColor.Yellow,CardColor.Green,CardColor.Blue}.OrderByDescending(c=>difficulty==BotDifficulty.Easy?Random.Shared.Next(100):hand.Count(h=>h.Color==c)).First()
                : CardColor.None;
        return (card,color);
    }
}
