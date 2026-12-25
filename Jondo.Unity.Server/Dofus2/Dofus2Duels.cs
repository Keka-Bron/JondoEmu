using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Challenges between characters of the 2.x world: one asks another on its map, the other accepts or refuses (or
/// the first takes it back), and an accepted challenge is fought there and then, for no experience and no loot.
/// </summary>
internal static class Dofus2Duels
{
    private const string Tag = "duels";

    private sealed record Request(int Id, Dofus2Player Source, Dofus2Player Target);

    private static readonly object Gate = new();
    private static readonly Dictionary<int, Request> Pending = [];
    private static int _nextId;

    public static bool Handles(NetworkMessage message) =>
        message is GameRolePlayPlayerFightRequestMessage or GameRolePlayPlayerFightFriendlyAnswerMessage;

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        GameRolePlayPlayerFightRequestMessage ask => AskAsync(player, ask.TargetId, ask.Friendly),
        GameRolePlayPlayerFightFriendlyAnswerMessage answer => AnswerAsync(player, answer.FightId, answer.Accept),
        _ => Task.CompletedTask,
    };

    /// <summary>Whether the character has a challenge asked or waiting for its answer.</summary>
    public static bool Busy(Dofus2Player player)
    {
        lock (Gate) return Pending.Values.Any(r => r.Source == player || r.Target == player);
    }

    /// <summary>The client's reason (FighterRefusedReasonEnum) for no challenge or assault between the two, or that there is none.</summary>
    private static int WhyNot(Dofus2Player source, Dofus2Player? target)
    {
        static bool taken(Dofus2Player p) => p.Fight is not null || Busy(p) || Dofus2Trades.Busy(p);
        if (target is null) return FighterRefusedReasonEnum.WRONG_MAP;
        if (target == source) return FighterRefusedReasonEnum.FIGHT_MYSELF;
        if (Dofus2Souls.IsDead(source) || Dofus2Souls.IsDead(target)) return FighterRefusedReasonEnum.GHOST_REFUSED;
        if (taken(source)) return FighterRefusedReasonEnum.IM_OCCUPIED;
        return taken(target) ? FighterRefusedReasonEnum.OPPONENT_OCCUPIED : FighterRefusedReasonEnum.FIGHTER_ACCEPTED;
    }

    private static async Task AskAsync(Dofus2Player source, uint targetId, bool friendly)
    {
        var target = Dofus2World.OnMap(source.MapId, targetId);
        int reason = WhyNot(source, target);
        if (reason != FighterRefusedReasonEnum.FIGHTER_ACCEPTED || target is null)
        {
            await source.Connection.SendAsync(new ChallengeFightJoinRefusedMessage { PlayerId = (uint)source.ActorId, Reason = reason });
            return;
        }
        if (!friendly)
        {
            await Dofus2Alignment.AttackAsync(source, target);
            return;
        }
        Request request;
        lock (Gate)
        {
            request = new Request(++_nextId, source, target);
            Pending[request.Id] = request;
        }
        var asked = new GameRolePlayPlayerFightFriendlyRequestedMessage
        {
            FightId = (uint)request.Id, SourceId = (uint)source.ActorId, TargetId = (uint)target.ActorId,
        };
        await Task.WhenAll(source.Connection.SendAsync(asked), target.Connection.SendAsync(asked));
        Dofus2Log.Info(Tag, $"character {source.Character.Id} challenges character {target.Character.Id}");
    }

    /// <summary>The challenged accepts or refuses; the challenger can only take its challenge back.</summary>
    private static async Task AnswerAsync(Dofus2Player player, int id, bool accept)
    {
        Request? request;
        lock (Gate)
        {
            if (!Pending.TryGetValue(id, out request) || (request.Source != player && request.Target != player)) return;
            Pending.Remove(id);
        }
        bool fight = accept && request.Target == player && request.Source.Fight is null && request.Target.Fight is null
                     && request.Source.MapId == request.Target.MapId && request.Source.InWorld && request.Target.InWorld;
        await TellAsync(request, fight);
        if (fight) await Dofus2Fight.StartDuelAsync(request.Source, request.Target);
    }

    private static Task TellAsync(Request request, bool accepted)
    {
        var answered = new GameRolePlayPlayerFightFriendlyAnsweredMessage
        {
            FightId = request.Id, SourceId = (uint)request.Source.ActorId, TargetId = (uint)request.Target.ActorId, Accept = accepted,
        };
        return Task.WhenAll(request.Source.Connection.SendAsync(answered), request.Target.Connection.SendAsync(answered));
    }

    /// <summary>A character went away or left its map: its challenges lapse.</summary>
    public static async Task Forget(Dofus2Player player)
    {
        List<Request> lapsed;
        lock (Gate)
        {
            lapsed = Pending.Values.Where(r => r.Source == player || r.Target == player).ToList();
            foreach (var request in lapsed) Pending.Remove(request.Id);
        }
        foreach (var request in lapsed)
        {
            var cancelled = new GameRolePlayFightRequestCanceledMessage
            {
                FightId = request.Id, SourceId = (uint)request.Source.ActorId, TargetId = (int)request.Target.ActorId,
            };
            await Task.WhenAll(request.Source.Connection.SendAsync(cancelled), request.Target.Connection.SendAsync(cancelled));
        }
    }
}
