using Uno.GameEngine;

namespace Uno.Api.Rooms;

public enum BotDifficulty { Easy, Medium, Hard }

public sealed class BotTurnService(RoomStore rooms, RoomRealtimePublisher publisher, ILogger<BotTurnService> logger, RuntimeAdmission? admission = null) : BackgroundService
{
    private readonly Dictionary<string,(Guid Match,Guid Player,DateTimeOffset Deadline,DateTimeOffset Due)> _scheduled = new();
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(300));
        while(await timer.WaitForNextTickAsync(stoppingToken))
        {
            using var ticket = admission?.TryEnter();
            if (admission is not null && ticket is null) continue;
            foreach(var code in rooms.GetActiveRoomCodes())
            {
                try
                {
                    var action=rooms.ExecuteLocked(code,room=>Step(room));
                    if(action is null) continue;
                    await publisher.PublishGameActionAsync(code,action.Value.Action);
                    if (action.Value.Uno is { } uno) await publisher.PublishGameActionAsync(code,uno);
                    await publisher.PublishRoomAsync(code);
                    await publisher.PublishGameStateAsync(code);
                }
                catch(Exception ex) when(!stoppingToken.IsCancellationRequested)
                { logger.LogDebug(ex,"Bot turn deferred in {RoomCode}",code); }
            }
        }
    }

    private (GameActionEvent Action, GameActionEvent? Uno)? Step(UnoGameRoom room)
    {
        if(room.Game is not { Status:GameStatus.InProgress } game) { _scheduled.Remove(room.Code); return null; }
        var now=DateTimeOffset.UtcNow;
        if (game.PlayerAwaitingUnoCallId is {} target && game.UnoCallDeadlineUtc is {} deadline && now >= deadline)
        {
            var catcher = room.Players.FirstOrDefault(p => p.GamePlayerId != target && rooms.GetBot(p.Id) is not null);
            var targetSeat = room.Players.FirstOrDefault(p => p.GamePlayerId == target);
            if (catcher?.GamePlayerId is Guid catcherId && targetSeat is not null)
            {
                GameVariants.Resolve(game.Variant).CatchUno(game, catcherId, target);
                return (publisher.CaptureGameAction(room.Code,new("CardsDrawn",targetSeat.Id,null,2,targetSeat.Id)),null);
            }
        }
        var seat=room.Players.FirstOrDefault(p=>p.GamePlayerId==game.CurrentPlayer.Id);
        if(seat is null || rooms.GetBot(seat.Id) is not {} difficulty) { _scheduled.Remove(room.Code); return null; }
        if(!_scheduled.TryGetValue(room.Code,out var scheduled) || scheduled.Match!=game.MatchId || scheduled.Player!=seat.Id || scheduled.Deadline!=game.TurnDeadlineUtc)
        {
            _scheduled[room.Code]=(game.MatchId,seat.Id,game.TurnDeadlineUtc,now.AddMilliseconds(900));
            return null;
        }
        if(now<scheduled.Due || now>=game.TurnDeadlineUtc || (game.PlayerAwaitingUnoCallId!=game.CurrentPlayer.Id && game.UnoCallDeadlineUtc is {} grace && now<grace)) return null;
        _scheduled.Remove(room.Code);
        var engine=GameVariants.Resolve(game.Variant);
        var player=game.CurrentPlayer;
        var hand=player.Hand;
        var strategy=BotStrategies.Resolve(game.Variant);
        var legal=strategy.LegalCards(game);
        GameActionPayload payload;
        bool declaredUno = false;
        if(legal.Length>0)
        {
            var (card,color)=strategy.Choose(game,legal,difficulty);
            engine.PlayCard(game,player.Id,card,color);
            if(game.Status==GameStatus.InProgress && game.PlayerAwaitingUnoCallId==player.Id) { engine.CallUno(game,player.Id); declaredUno = true; }
            payload=new("CardPlayed",seat.Id,UnoCardResponse.From(card));
        }
        else if(game.PendingDrawAmount>0)
        {
            var before=hand.Count;
            if(game.IsWildDrawFourChallengePending) engine.AcceptWildDrawFour(game,player.Id);
            else engine.AcceptDrawPenalty(game,player.Id);
            payload=new("CardsDrawn",seat.Id,null,hand.Count-before,seat.Id);
        }
        else if(game.CanPassAfterDraw)
        {
            engine.PassAfterDraw(game,player.Id);
            payload=new("CardsDrawn",seat.Id,null,0,seat.Id);
        }
        else
        {
            engine.DrawCard(game,player.Id);
            payload=new("CardDrawn",seat.Id,null,1,seat.Id);
        }
        return (publisher.CaptureGameAction(room.Code,payload), declaredUno ? publisher.CaptureGameAction(room.Code,new("UnoCalled",seat.Id,null)) : null);
    }
}
