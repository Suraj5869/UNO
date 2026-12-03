namespace Uno.GameEngine;

// Shared read-only contracts. Variant engines own their mutable state and
// card representation; Classic retains its existing serialized shape.
public interface IVariantCard
{
    GameVariant Variant { get; }
}

public interface IVariantGameState
{
    GameVariant Variant { get; }
    Guid MatchId { get; }
    GameStatus Status { get; }
}

public interface IVariantEngine<TState, TCard>
    where TState : IVariantGameState
    where TCard : IVariantCard
{
    void PlayCard(TState game, Guid playerId, TCard card, CardColor chosenColor = CardColor.None);
    TCard DrawCard(TState game, Guid playerId);
    bool RemovePlayer(TState game, Guid playerId);
    bool AutoResolveTimedOutTurn(TState game, DateTimeOffset now);
}
