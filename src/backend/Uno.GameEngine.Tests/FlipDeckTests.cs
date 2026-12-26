using Uno.GameEngine;

namespace Uno.GameEngine.Tests;

public sealed class FlipDeckTests
{
    [Fact]
    public void CreateStandardDeck_Returns112UniquePhysicalCards()
    {
        var deck = FlipDeck.CreateStandardDeck(new Random(42));

        Assert.Equal(FlipDeck.CardCount, deck.Count);
        Assert.Equal(FlipDeck.CardCount, deck.Select(card => card.Id).Distinct().Count());
        Assert.All(deck, card => Assert.NotEqual(Guid.Empty, card.Id));
    }

    [Fact]
    public void CreateStandardDeck_HasCorrectLightSideComposition()
    {
        var faces = FlipDeck.CreateStandardDeck(new Random(42))
            .Select(card => card.GetFace(FlipSide.Light))
            .ToArray();

        Assert.Equal(112, faces.Length);

        foreach (var color in GetLightColors())
        {
            Assert.Equal(18, faces.Count(face => face.Color == color && face.Type == FlipCardType.Number));
            for (var number = 1; number <= 9; number++)
            {
                Assert.Equal(2, faces.Count(face =>
                    face.Color == color &&
                    face.Type == FlipCardType.Number &&
                    face.Number == number));
            }

            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.DrawOne));
            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.Reverse));
            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.Skip));
            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.Flip));
        }

        Assert.Equal(4, faces.Count(face => face.Type == FlipCardType.Wild));
        Assert.Equal(4, faces.Count(face => face.Type == FlipCardType.WildDrawTwo));
        Assert.DoesNotContain(faces, face => face.Number == 0);
    }

    [Fact]
    public void CreateStandardDeck_HasCorrectDarkSideComposition()
    {
        var faces = FlipDeck.CreateStandardDeck(new Random(42))
            .Select(card => card.GetFace(FlipSide.Dark))
            .ToArray();

        Assert.Equal(112, faces.Length);

        foreach (var color in GetDarkColors())
        {
            Assert.Equal(18, faces.Count(face => face.Color == color && face.Type == FlipCardType.Number));
            for (var number = 1; number <= 9; number++)
            {
                Assert.Equal(2, faces.Count(face =>
                    face.Color == color &&
                    face.Type == FlipCardType.Number &&
                    face.Number == number));
            }

            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.DrawFive));
            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.Reverse));
            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.SkipEveryone));
            Assert.Equal(2, faces.Count(face => face.Color == color && face.Type == FlipCardType.Flip));
        }

        Assert.Equal(4, faces.Count(face => face.Type == FlipCardType.Wild));
        Assert.Equal(4, faces.Count(face => face.Type == FlipCardType.WildDrawColor));
        Assert.DoesNotContain(faces, face => face.Number == 0);
    }

    [Fact]
    public void CreateStandardDeck_PairsBothFacesOnSamePhysicalCard()
    {
        var deck = FlipDeck.CreateStandardDeck(new Random(123));

        Assert.All(deck, card =>
        {
            Assert.NotNull(card.LightSide);
            Assert.NotNull(card.DarkSide);
            Assert.Equal(GameVariant.Flip, card.Variant);
            Assert.False(IsWild(card.LightSide) && IsWild(card.DarkSide));
        });

        Assert.Equal(
            deck.Count,
            deck.Select(card => card.Id).Distinct().Count());
    }

    [Fact]
    public void FlipCard_GetFaceReturnsRequestedSideWithoutChangingIdentity()
    {
        var id = Guid.NewGuid();
        var light = new FlipCardFace(FlipCardColor.Blue, FlipCardType.Number, 7);
        var dark = new FlipCardFace(FlipCardColor.Pink, FlipCardType.DrawFive);
        var card = new FlipCard(id, light, dark);

        Assert.Same(light, card.GetFace(FlipSide.Light));
        Assert.Same(dark, card.GetFace(FlipSide.Dark));
        Assert.Equal(id, card.Id);
    }

    [Fact]
    public void FlipCardFace_RejectsNumberOutsideOneThroughNine()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FlipCardFace(FlipCardColor.Blue, FlipCardType.Number, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FlipCardFace(FlipCardColor.Blue, FlipCardType.Number, 10));
    }

    [Fact]
    public void FlipCardFace_RejectsNumberCardWithoutNumber()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FlipCardFace(FlipCardColor.Blue, FlipCardType.Number));
    }

    [Fact]
    public void FlipCardFace_RejectsColoredWildFace()
    {
        Assert.Throws<ArgumentException>(() =>
            new FlipCardFace(FlipCardColor.Blue, FlipCardType.Wild));
        Assert.Throws<ArgumentException>(() =>
            new FlipCardFace(FlipCardColor.Pink, FlipCardType.WildDrawColor));
    }

    [Fact]
    public void FlipCardFace_RejectsColorlessNonWildFace()
    {
        Assert.Throws<ArgumentException>(() =>
            new FlipCardFace(FlipCardColor.None, FlipCardType.Skip));
    }

    [Fact]
    public void FlipCardFace_RejectsNumberOnActionFace()
    {
        Assert.Throws<ArgumentException>(() =>
            new FlipCardFace(FlipCardColor.Red, FlipCardType.Reverse, 4));
    }

    [Fact]
    public void FlipCard_RejectsEmptyPhysicalIdentity()
    {
        Assert.Throws<ArgumentException>(() =>
            new FlipCard(
                Guid.Empty,
                new FlipCardFace(FlipCardColor.Blue, FlipCardType.Number, 1),
                new FlipCardFace(FlipCardColor.Pink, FlipCardType.Number, 1)));
    }

    [Fact]
    public void CreateShuffledDeck_PreservesEveryPhysicalCardAndBothFaceSets()
    {
        var standard = FlipDeck.CreateStandardDeck(new Random(42));
        var shuffled = FlipDeck.CreateShuffledDeck(new Random(42));

        Assert.Equal(FlipDeck.CardCount, shuffled.Count);
        Assert.Equal(
            standard.Select(CardKey).OrderBy(key => key).ToArray(),
            shuffled.Select(CardKey).OrderBy(key => key).ToArray());

        Assert.Equal(
            FlipDeck.CardCount,
            shuffled.Select(card => card.Id).Distinct().Count());
    }

    private static FlipCardColor[] GetLightColors() =>
    [
        FlipCardColor.Blue,
        FlipCardColor.Green,
        FlipCardColor.Red,
        FlipCardColor.Yellow
    ];

    private static FlipCardColor[] GetDarkColors() =>
    [
        FlipCardColor.Pink,
        FlipCardColor.Teal,
        FlipCardColor.Orange,
        FlipCardColor.Purple
    ];

    [Fact]
    public void FlipCard_RejectsFacesAssignedToTheWrongSide()
    {
        var light = new FlipCardFace(FlipCardColor.Blue, FlipCardType.DrawFive);
        var dark = new FlipCardFace(FlipCardColor.Pink, FlipCardType.DrawOne);

        Assert.Throws<ArgumentException>(() =>
            new FlipCard(Guid.NewGuid(), light, new FlipCardFace(FlipCardColor.Pink, FlipCardType.Number, 1)));
        Assert.Throws<ArgumentException>(() =>
            new FlipCard(Guid.NewGuid(), new FlipCardFace(FlipCardColor.Blue, FlipCardType.Number, 1), dark));
    }

    private static bool IsWild(FlipCardFace face) =>
        face.Type is FlipCardType.Wild
            or FlipCardType.WildDrawTwo
            or FlipCardType.WildDrawColor;

    [Fact]
    public void FlipCard_RejectsWildFacesOnBothSides()
    {
        Assert.Throws<ArgumentException>(() =>
            new FlipCard(
                Guid.NewGuid(),
                new FlipCardFace(FlipCardColor.None, FlipCardType.Wild),
                new FlipCardFace(FlipCardColor.None, FlipCardType.WildDrawColor)));
    }

    private static string CardKey(FlipCard card) =>
        $"{FaceKey(card.LightSide)}|{FaceKey(card.DarkSide)}";

    private static string FaceKey(FlipCardFace face) =>
        $"{(int)face.Color:D2}-{(int)face.Type:D2}-{face.Number?.ToString("D2") ?? "-"}";
}
