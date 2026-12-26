namespace Uno.GameEngine;

public static class FlipDeck
{
    public const int CardCount = 112;

    private static readonly FlipCardColor[] LightColors =
    [
        FlipCardColor.Blue,
        FlipCardColor.Green,
        FlipCardColor.Red,
        FlipCardColor.Yellow
    ];

    private static readonly FlipCardColor[] DarkColors =
    [
        FlipCardColor.Pink,
        FlipCardColor.Teal,
        FlipCardColor.Orange,
        FlipCardColor.Purple
    ];

    /// <summary>
    /// Creates 112 unique physical cards. The Light and Dark face collections
    /// are independently shuffled before being paired, so both sides retain
    /// their exact official face counts while each physical card has a stable pair.
    /// </summary>
    public static IReadOnlyList<FlipCard> CreateStandardDeck(Random? random = null)
    {
        random ??= Random.Shared;

        var lightFaces = CreateLightFaces();
        var darkFaces = CreateDarkFaces();

        var lightWildFaces = lightFaces.Where(IsWild).ToList();
        var lightColoredFaces = lightFaces.Where(face => !IsWild(face)).ToList();
        var darkWildFaces = darkFaces.Where(IsWild).ToList();
        var darkColoredFaces = darkFaces.Where(face => !IsWild(face)).ToList();

        Shuffle(lightWildFaces, random);
        Shuffle(lightColoredFaces, random);
        Shuffle(darkWildFaces, random);
        Shuffle(darkColoredFaces, random);

        var pairs = new List<(FlipCardFace Light, FlipCardFace Dark)>(CardCount);

        // A Wild face must reveal a colored/action face after a side transition.
        // Otherwise a previously played discard could become a Wild without a
        // player action to choose its color.
        for (var index = 0; index < lightWildFaces.Count; index++)
        {
            pairs.Add((lightWildFaces[index], darkColoredFaces[index]));
            pairs.Add((lightColoredFaces[index], darkWildFaces[index]));
        }

        for (var index = lightWildFaces.Count; index < lightColoredFaces.Count; index++)
        {
            pairs.Add((lightColoredFaces[index], darkColoredFaces[index]));
        }

        Shuffle(pairs, random);

        var cards = pairs
            .Select(pair => new FlipCard(
                Guid.NewGuid(),
                pair.Light,
                pair.Dark))
            .ToList();

        return cards.AsReadOnly();
    }

    /// <summary>
    /// Creates a standard deck and shuffles the physical cards for dealing.
    /// Pass a seeded Random in tests to make the ordering reproducible.
    /// </summary>
    public static List<FlipCard> CreateShuffledDeck(Random? random = null)
    {
        random ??= Random.Shared;

        var cards = CreateStandardDeck(random).ToList();
        Shuffle(cards, random);
        return cards;
    }

    private static bool IsWild(FlipCardFace face) =>
        face.Type is FlipCardType.Wild
            or FlipCardType.WildDrawTwo
            or FlipCardType.WildDrawColor;

    private static List<FlipCardFace> CreateLightFaces()
    {
        var faces = new List<FlipCardFace>(CardCount);

        foreach (var color in LightColors)
        {
            AddNumberFaces(faces, color);

            AddFaces(faces, color, FlipCardType.DrawOne, copies: 2);
            AddFaces(faces, color, FlipCardType.Reverse, copies: 2);
            AddFaces(faces, color, FlipCardType.Skip, copies: 2);
            AddFaces(faces, color, FlipCardType.Flip, copies: 2);
        }

        AddWildFaces(faces, FlipCardType.Wild, copies: 4);
        AddWildFaces(faces, FlipCardType.WildDrawTwo, copies: 4);

        return faces;
    }

    private static List<FlipCardFace> CreateDarkFaces()
    {
        var faces = new List<FlipCardFace>(CardCount);

        foreach (var color in DarkColors)
        {
            AddNumberFaces(faces, color);

            AddFaces(faces, color, FlipCardType.DrawFive, copies: 2);
            AddFaces(faces, color, FlipCardType.Reverse, copies: 2);
            AddFaces(faces, color, FlipCardType.SkipEveryone, copies: 2);
            AddFaces(faces, color, FlipCardType.Flip, copies: 2);
        }

        AddWildFaces(faces, FlipCardType.Wild, copies: 4);
        AddWildFaces(faces, FlipCardType.WildDrawColor, copies: 4);

        return faces;
    }

    private static void AddNumberFaces(
        ICollection<FlipCardFace> faces,
        FlipCardColor color)
    {
        for (var number = 1; number <= 9; number++)
        {
            faces.Add(new FlipCardFace(color, FlipCardType.Number, number));
            faces.Add(new FlipCardFace(color, FlipCardType.Number, number));
        }
    }

    private static void AddFaces(
        ICollection<FlipCardFace> faces,
        FlipCardColor color,
        FlipCardType type,
        int copies)
    {
        for (var copy = 0; copy < copies; copy++)
        {
            faces.Add(new FlipCardFace(color, type));
        }
    }

    private static void AddWildFaces(
        ICollection<FlipCardFace> faces,
        FlipCardType type,
        int copies)
    {
        for (var copy = 0; copy < copies; copy++)
        {
            faces.Add(new FlipCardFace(FlipCardColor.None, type));
        }
    }

    private static void Shuffle<T>(IList<T> items, Random random)
    {
        for (var index = items.Count - 1; index > 0; index--)
        {
            var swapIndex = random.Next(index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }
}
