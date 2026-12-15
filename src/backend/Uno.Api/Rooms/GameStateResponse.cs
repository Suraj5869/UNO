using Uno.GameEngine;

namespace Uno.Api.Rooms;

/// <summary>
/// Client-safe game state. Only the requesting player's hand is included;
/// opponents receive their card counts but never their card contents.
/// </summary>
public sealed record GameStateResponse(
    string RoomCode,
    UnoRoomStatus RoomStatus,
    GameStatus GameStatus,
    UnoRuleSet RuleSet,
    Guid ViewerPlayerId,
    Guid CurrentPlayerId,
    CardColor ActiveColor,
    UnoCardResponse TopDiscard,
    int DrawPileCount,
    int DiscardPileCount,
    int TurnDirection,
    int PendingDrawAmount,
    CardType? PendingDrawType,
    bool IsWildDrawFourChallengePending,
    bool CanPassAfterDraw,
    UnoCardResponse? JustDrawnCard,
    DateTimeOffset TurnDeadlineUtc,
    Guid? PlayerAwaitingUnoCallId,
    IReadOnlyList<GamePlayerResponse> Players)
{
    private static readonly byte[] RevisionKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    public string ActionRevision { get; init; } = "";
    public static string Revision(UnoGameRoom room) =>
        Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(RevisionKey,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(room.ExportCheckpoint())));
    public static void RequireRevision(UnoGameRoom room, string revision)
    {
        if (string.IsNullOrEmpty(revision) || !string.Equals(Revision(room), revision, StringComparison.Ordinal))
            throw new InvalidOperationException("Game state changed. Refresh and retry.");
    }
    public GameVariant Variant { get; init; }
    public Guid MatchId { get; init; }
    public long SnapshotSequence { get; init; }
    public DateTimeOffset ServerTimeUtc { get; init; }
    public DateTimeOffset? UnoCallDeadlineUtc { get; init; }

    public static GameStateResponse From(UnoGameRoom room, Guid viewerPlayerId)
    {
        var game = room.Game
            ?? throw new InvalidOperationException("The room has not started a game.");

        var viewer = room.Players.FirstOrDefault(player => player.Id == viewerPlayerId)
            ?? throw new UnauthorizedAccessException("The player is not a member of this room.");

        var currentRoomPlayer = room.Players.FirstOrDefault(
            player => player.GamePlayerId == game.CurrentPlayer.Id);

        var awaitingUnoRoomPlayerId = room.Players.FirstOrDefault(
            player => player.GamePlayerId == game.PlayerAwaitingUnoCallId)?.Id;
        var justDrawnCard = game.CurrentPlayer.Id == viewer.GamePlayerId &&
            game.JustDrawnCardForCurrentPlayer is { } drawnCard
                ? UnoCardResponse.From(drawnCard)
                : null;

        return new GameStateResponse(
            room.Code,
            room.Status,
            game.Status,
            game.RuleSet,
            viewer.Id,
            currentRoomPlayer?.Id ?? Guid.Empty,
            game.ActiveColor,
            UnoCardResponse.From(game.TopDiscard),
            game.DrawPile.Count,
            game.DiscardPile.Count,
            game.TurnDirection,
            game.PendingDrawAmount,
            game.PendingDrawType,
            game.IsWildDrawFourChallengePending,
            game.CanPassAfterDraw,
            justDrawnCard,
            game.TurnDeadlineUtc,
            awaitingUnoRoomPlayerId,
            room.Players.Select(roomPlayer =>
            {
                var gamePlayer = game.Players.First(player => player.Id == roomPlayer.GamePlayerId);
                var isViewer = roomPlayer.Id == viewer.Id;
                return new GamePlayerResponse(
                    roomPlayer.Id,
                    roomPlayer.DisplayName,
                    gamePlayer.Hand.Count,
                    isViewer
                        ? gamePlayer.Hand.Select(UnoCardResponse.From).ToArray()
                        : null);
            }).ToArray()) { ServerTimeUtc = DateTimeOffset.UtcNow, UnoCallDeadlineUtc = game.UnoCallDeadlineUtc, SnapshotSequence = SnapshotOrder.Next(), MatchId = game.MatchId, Variant = game.Variant, ActionRevision = Revision(room) };
    }
}

public sealed record GamePlayerResponse(
    Guid PlayerId,
    string DisplayName,
    int CardCount,
    IReadOnlyList<UnoCardResponse>? Hand);

public sealed record UnoCardResponse(CardColor Color, CardType Type, int? Number)
{
    public static UnoCardResponse From(UnoCard card) =>
        new(card.Color, card.Type, card.Number);
}
