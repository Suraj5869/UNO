namespace Uno.GameEngine;

public enum GameVariant { Classic = 0, Flip = 1, NoMercy = 2 }

public static class GameVariants
{
    public static void RequireAvailable(GameVariant variant)
    {
        if (variant != GameVariant.Classic)
            throw new ArgumentOutOfRangeException(nameof(variant), "This game variant is not available yet.");
    }

    public static string StorageName(GameVariant variant) => variant switch
    {
        GameVariant.Classic => "classic",
        GameVariant.Flip => "flip",
        GameVariant.NoMercy => "no_mercy",
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };

    public static IUnoGameEngine Resolve(GameVariant variant, Random? random = null)
    {
        RequireAvailable(variant);
        return new UnoGameEngine(random);
    }

    public static UnoGameState Create(GameVariant variant, IReadOnlyList<string> names, Random? random, UnoRuleSet rules)
    {
        RequireAvailable(variant);
        return UnoGameFactory.CreateGame(names, random, rules);
    }
}
