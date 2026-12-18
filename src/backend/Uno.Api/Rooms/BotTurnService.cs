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
                    if (action.Action == "UnoCalled") await publisher.PublishUnoCalledAsync(code, action.PlayerId);
                    else await publisher.PublishGameActionAsync(code,action);
                    await publisher.PublishRoomAsync(code);
                    await publisher.PublishGameStateAsync(code);
                }
                catch(Exception ex) when(!stoppingToken.IsCancellationRequested)
                { logger.LogDebug(ex,"Bot turn deferred in {RoomCode}",code); }
            }
        }
    }

    private GameActionEvent? Step(UnoGameRoom room)
    {
        if(room.Game is not { Status:GameStatus.InProgress } game) { _scheduled.Remove(room.Code); return null; }
        var now=DateTimeOffset.UtcNow;
        if (game.PlayerAwaitingUnoCallId is {} targetId && game.UnoCallDeadlineUtc is {} deadline)
        {
            var target=room.Players.First(p=>p.GamePlayerId==targetId);
            var engineForUno=GameVariants.Resolve(game.Variant);
            if (now < deadline)
            {
                if (rooms.GetBot(target.Id) is {} botDifficulty &&
                    BotUnoPolicy.ShouldDeclare(game.MatchId,targetId,deadline,botDifficulty) &&
                    now >= deadline.AddMilliseconds(-3000 + BotUnoPolicy.DelayMilliseconds(botDifficulty)))
                {
                    engineForUno.CallUno(game,targetId);
                    return publisher.CaptureGameAction(room.Code,new("UnoCalled",target.Id,null));
                }
                return null;
            }
            // Give human opponents a short opportunity to catch a missed call.
            if (now >= deadline.AddMilliseconds(700) && rooms.GetBot(target.Id) is null)
            {
                var catcher=room.Players.FirstOrDefault(p=>p.Id!=target.Id && rooms.GetBot(p.Id) is not null);
                if (catcher?.GamePlayerId is {} catcherId)
                {
                    var targetPlayer=game.Players.First(p=>p.Id==targetId);
                    var before=targetPlayer.Hand.Count;
                    engineForUno.CatchUno(game,catcherId,targetId);
                    return publisher.CaptureGameAction(room.Code,new("CardsDrawn",catcher.Id,null,targetPlayer.Hand.Count-before,target.Id));
                }
            }
            if (now < deadline.AddMilliseconds(1200)) return null;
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
        if(legal.Length>0)
        {
            var (card,color)=strategy.Choose(game,legal,difficulty);
            engine.PlayCard(game,player.Id,card,color);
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
        return publisher.CaptureGameAction(room.Code,payload);
    }
}

public static class BotUnoPolicy
{
    public static int DelayMilliseconds(BotDifficulty difficulty) => difficulty switch { BotDifficulty.Hard => 400, BotDifficulty.Medium => 1000, _ => 1800 };
    public static bool ShouldDeclare(Guid match, Guid player, DateTimeOffset deadline, BotDifficulty difficulty)
    {
        var chance = difficulty switch { BotDifficulty.Hard => 5, BotDifficulty.Medium => 15, _ => 30 };
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{match:N}:{player:N}:{deadline.UtcTicks}"));
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(hash) % 100 >= chance;
    }
}
