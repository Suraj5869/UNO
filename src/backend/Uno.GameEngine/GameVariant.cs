namespace Uno.GameEngine;

public enum GameVariant { Classic = 0, Flip = 1, NoMercy = 2 }

public interface IGameVariantDefinition
{
    GameVariant Variant { get; }
    IUnoGameEngine CreateEngine(Random? random);
    UnoGameState CreateState(IReadOnlyList<string> names, Random? random, UnoRuleSet rules);
}

public sealed class ClassicVariantDefinition : IGameVariantDefinition
{
    public GameVariant Variant => GameVariant.Classic;
    public IUnoGameEngine CreateEngine(Random? random) => new UnoGameEngine(random);
    public UnoGameState CreateState(IReadOnlyList<string> names, Random? random, UnoRuleSet rules) => UnoGameFactory.CreateGame(names, random, rules);
}

public static class GameVariants
{
    public static IGameVariantDefinition Definition(GameVariant variant) => variant switch
    {
        GameVariant.Classic => new ClassicVariantDefinition(),
        _ => throw new ArgumentOutOfRangeException(nameof(variant), "This game variant is not available yet.")
    };

    public static void RequireAvailable(GameVariant variant) => _ = Definition(variant);

    public static string StorageName(GameVariant variant) => variant switch
    {
        GameVariant.Classic => "classic",
        GameVariant.Flip => "flip",
        GameVariant.NoMercy => "no_mercy",
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };

    public static IUnoGameEngine Resolve(GameVariant variant, Random? random = null)
    {
        return Definition(variant).CreateEngine(random);
    }

    public static UnoGameState Create(GameVariant variant, IReadOnlyList<string> names, Random? random, UnoRuleSet rules)
    {
        return Definition(variant).CreateState(names, random, rules);
    }
}
