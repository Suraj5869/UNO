namespace Uno.GameEngine;

public interface IUnoGameEngine
{
    void PlayCard(UnoGameState game, Guid playerId, UnoCard card, CardColor chosenColor = CardColor.None);
    bool RemovePlayer(UnoGameState game, Guid playerId);
    UnoCard DrawCard(UnoGameState game, Guid playerId);
    void PassAfterDraw(UnoGameState game, Guid playerId);
    void AcceptWildDrawFour(UnoGameState game, Guid playerId);
    WildDrawFourChallengeResult ChallengeWildDrawFour(UnoGameState game, Guid playerId);
    void CallUno(UnoGameState game, Guid playerId);
    void CatchUno(UnoGameState game, Guid catcherPlayerId, Guid targetPlayerId);
    void AcceptDrawPenalty(UnoGameState game, Guid playerId);
    bool AutoResolveTimedOutTurn(UnoGameState game, DateTimeOffset now);
}
