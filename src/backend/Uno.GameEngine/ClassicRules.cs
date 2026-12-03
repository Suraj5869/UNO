namespace Uno.GameEngine;

public static class ClassicRules
{
    public static bool IsPlayable(
        UnoCard card,
        UnoCard topDiscard,
        CardColor activeColor)
    {
        if (card.Type is CardType.Wild or CardType.WildDrawFour)
        {
            return true;
        }

        return card.Color == activeColor ||
               (card.Type == CardType.Number &&
                topDiscard.Type == CardType.Number &&
                card.Number == topDiscard.Number) ||
               (card.Type != CardType.Number &&
                card.Type == topDiscard.Type);
    }

    public static bool IsPlayableColor(CardColor color) =>
        color is CardColor.Red or CardColor.Yellow
            or CardColor.Green or CardColor.Blue;

}
