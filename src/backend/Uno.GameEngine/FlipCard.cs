namespace Uno.GameEngine;

public enum FlipSide
{
    Light = 0,
    Dark = 1
}

public enum FlipCardColor
{
    None = 0,
    Blue,
    Green,
    Red,
    Yellow,
    Pink,
    Teal,
    Orange,
    Purple
}

public enum FlipCardType
{
    Number = 0,
    DrawOne,
    Reverse,
    Skip,
    Flip,
    Wild,
    WildDrawTwo,
    DrawFive,
    SkipEveryone,
    WildDrawColor
}

/// <summary>
/// The immutable face of a physical UNO Flip card.
/// Wild faces have no fixed color; number faces must have a value from 1 to 9.
/// </summary>
public sealed record FlipCardFace
{
    public FlipCardFace(
        FlipCardColor color,
        FlipCardType type,
        int? number = null)
    {
        if (!Enum.IsDefined(color))
        {
            throw new ArgumentOutOfRangeException(nameof(color));
        }

        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        var isWild = type is FlipCardType.Wild
            or FlipCardType.WildDrawTwo
            or FlipCardType.WildDrawColor;

        if (isWild && color != FlipCardColor.None)
        {
            throw new ArgumentException(
                "Wild faces must not have a fixed color.",
                nameof(color));
        }

        if (!isWild && color == FlipCardColor.None)
        {
            throw new ArgumentException(
                "Non-wild faces must have a color.",
                nameof(color));
        }

        if (type == FlipCardType.Number)
        {
            if (number is null or < 1 or > 9)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(number),
                    "UNO Flip number faces must have a value from 1 to 9.");
            }
        }
        else if (number is not null)
        {
            throw new ArgumentException(
                "Only number faces can have a number value.",
                nameof(number));
        }

        Color = color;
        Type = type;
        Number = number;
    }

    public FlipCardColor Color { get; }

    public FlipCardType Type { get; }

    public int? Number { get; }
}

/// <summary>
/// One physical double-sided card. Its identity remains stable across side changes.
/// </summary>
public sealed record FlipCard : IVariantCard
{
    public FlipCard(
        Guid id,
        FlipCardFace lightSide,
        FlipCardFace darkSide)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "A physical card must have a non-empty identity.",
                nameof(id));
        }

        ArgumentNullException.ThrowIfNull(lightSide);
        ArgumentNullException.ThrowIfNull(darkSide);

        if (!IsValidLightFace(lightSide))
        {
            throw new ArgumentException(
                "The supplied face is not valid for the Light Side.",
                nameof(lightSide));
        }

        if (!IsValidDarkFace(darkSide))
        {
            throw new ArgumentException(
                "The supplied face is not valid for the Dark Side.",
                nameof(darkSide));
        }

        if (IsWildFace(lightSide) && IsWildFace(darkSide))
        {
            throw new ArgumentException(
                "A Wild face must have a non-Wild face on the opposite side.");
        }

        Id = id;
        LightSide = lightSide;
        DarkSide = darkSide;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public GameVariant Variant => GameVariant.Flip;

    public Guid Id { get; }

    public FlipCardFace LightSide { get; }

    public FlipCardFace DarkSide { get; }

    private static bool IsWildFace(FlipCardFace face) =>
        face.Type is FlipCardType.Wild
            or FlipCardType.WildDrawTwo
            or FlipCardType.WildDrawColor;

    private static bool IsValidLightFace(FlipCardFace face) =>
        face.Color is (FlipCardColor.None
            or FlipCardColor.Blue
            or FlipCardColor.Green
            or FlipCardColor.Red
            or FlipCardColor.Yellow)
        && face.Type is (FlipCardType.Number
            or FlipCardType.DrawOne
            or FlipCardType.Reverse
            or FlipCardType.Skip
            or FlipCardType.Flip
            or FlipCardType.Wild
            or FlipCardType.WildDrawTwo);

    private static bool IsValidDarkFace(FlipCardFace face) =>
        face.Color is (FlipCardColor.None
            or FlipCardColor.Pink
            or FlipCardColor.Teal
            or FlipCardColor.Orange
            or FlipCardColor.Purple)
        && face.Type is (FlipCardType.Number
            or FlipCardType.DrawFive
            or FlipCardType.Reverse
            or FlipCardType.SkipEveryone
            or FlipCardType.Flip
            or FlipCardType.Wild
            or FlipCardType.WildDrawColor);

    public FlipCardFace GetFace(FlipSide side) => side switch
    {
        FlipSide.Light => LightSide,
        FlipSide.Dark => DarkSide,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };
}
