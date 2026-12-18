using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Uno.Api.Hubs;

namespace Uno.Api.Rooms;

/// <summary>
/// Sends lobby summaries and player-specific game state to connected clients.
/// </summary>
public sealed class RoomRealtimePublisher(
    RoomStore roomStore,
    IHubContext<UnoRoomHub> hubContext)
{
    private readonly ConcurrentDictionary<string, long> _eventSequences = new(StringComparer.OrdinalIgnoreCase);

    public GameActionEvent CaptureGameAction(string code, GameActionPayload action)
    {
        var sequence = _eventSequences.AddOrUpdate(code, 1, (_, current) => current + 1);
        var gameAction = new GameActionEvent(sequence, action.Action, action.PlayerId, action.Card, action.DrawCount, action.DrawTargetPlayerId, DateTimeOffset.UtcNow);
        return gameAction;
    }

    public Task PublishGameActionAsync(string code, GameActionEvent action) =>
        hubContext.Clients.Clients(roomStore.AuthorizedConnections(code)).SendAsync("GameAction", action);

    public Task PublishUnoCalledAsync(string code, Guid playerId) =>
        hubContext.Clients.Clients(roomStore.AuthorizedConnections(code)).SendAsync("UnoCalled", playerId);

    public static string RoomGroup(string code) => $"uno-room:{code.Trim().ToUpperInvariant()}";

    public static string PlayerGroup(string code, Guid playerId) =>
        $"{RoomGroup(code)}:player:{playerId:N}";

    public async Task PublishRoomAsync(string code)
    {
        var room = roomStore.ExecuteLocked(code, room => RoomResponse.From(room));
        await hubContext.Clients.Clients(roomStore.AuthorizedConnections(code))
            .SendAsync("RoomUpdated", room);
    }

    public async Task PublishGameStateAsync(string code)
    {
        var states = roomStore.ExecuteLocked(code, room =>
        {
            if (room.Game is null)
            {
                return Array.Empty<(Guid PlayerId, GameStateResponse State)>();
            }

            return room.Players
                .Select(player => (
                    PlayerId: player.Id,
                    State: GameStateResponse.From(room, player.Id)))
                .ToArray();
        });

        foreach (var (playerId, state) in states)
        {
            await hubContext.Clients.Clients(roomStore.AuthorizedConnections(code, playerId))
                .SendAsync("GameStateUpdated", state);
        }
    }
}

public sealed record GameActionPayload(string Action, Guid PlayerId, UnoCardResponse? Card, int DrawCount = 0, Guid? DrawTargetPlayerId = null);
public sealed record GameActionEvent(long EventSequence, string Action, Guid PlayerId, UnoCardResponse? Card, int DrawCount, Guid? DrawTargetPlayerId, DateTimeOffset OccurredAtUtc);
