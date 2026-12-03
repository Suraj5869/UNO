using Xunit;
using System.Text.Json;

namespace Uno.GameEngine.Tests;

public class GameVariantTests
{
    [Fact]
    public void ClassicRoomAndCheckpointPreserveVariant()
    {
        var room = new UnoGameRoom("Alice");
        room.Join("Bob");
        var game = room.StartGame(room.CreatorPlayerId, new Random(42));
        Assert.Equal(GameVariant.Classic, game.Variant);
        Assert.IsType<UnoGameEngine>(GameVariants.Resolve(game.Variant));
        var checkpoint = JsonSerializer.Deserialize<UnoGameRoom.Checkpoint>(JsonSerializer.Serialize(room.ExportCheckpoint()))!;
        var restored = UnoGameRoom.RestoreCheckpoint(checkpoint);
        Assert.Equal(GameVariant.Classic, restored.Variant);
        Assert.Equal(game.MatchId, restored.Game!.MatchId);
    }

    [Theory]
    [InlineData(GameVariant.Flip)]
    [InlineData(GameVariant.NoMercy)]
    [InlineData((GameVariant)999)]
    public void UnreleasedVariantsFailClosed(GameVariant variant)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new UnoGameRoom("Alice", variant: variant));
        Assert.Throws<ArgumentOutOfRangeException>(() => GameVariants.Resolve(variant));
    }

    [Fact]
    public void LegacyCheckpointDefaultsToClassic()
    {
        var room = new UnoGameRoom("Alice");
        room.Join("Bob");
        room.StartGame(room.CreatorPlayerId);
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(room.ExportCheckpoint()))!;
        node.AsObject().Remove("Variant");
        node["Game"]!.AsObject().Remove("Variant");
        var restored = UnoGameRoom.RestoreCheckpoint(node.Deserialize<UnoGameRoom.Checkpoint>()!);
        Assert.Equal(GameVariant.Classic, restored.Game!.Variant);
    }
}
