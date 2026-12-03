namespace Uno.GameEngine;

public interface IUnoGameEngine : IVariantEngine<UnoGameState, UnoCard>
{
    void PassAfterDraw(UnoGameState game, Guid playerId);
    void AcceptWildDrawFour(UnoGameState game, Guid playerId);
    WildDrawFourChallengeResult ChallengeWildDrawFour(UnoGameState game, Guid playerId);
    void CallUno(UnoGameState game, Guid playerId);
    void CatchUno(UnoGameState game, Guid catcherPlayerId, Guid targetPlayerId);
    void AcceptDrawPenalty(UnoGameState game, Guid playerId);
}
