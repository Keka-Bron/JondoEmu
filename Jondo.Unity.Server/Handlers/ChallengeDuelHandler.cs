using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Offers and answers for friendly fights between two players on the same map.</summary>
public static class ChallengeDuelHandler
{
    public static async Task OfferAsync(GameSession session, PlayerFightRequest request)
    {
        using var actor = SessionContext.Push(session);
        long challengerId = session.CharacterId;
        long targetId = request.TargetId;
        if (targetId == 0 || challengerId == 0 || targetId == challengerId) return;
        if (await PlayerPolicies.BlocksDuelAsync(session, targetId)) return;
        if (!request.Friendly)
        {
            await ConquestHandler.AggressAsync(session, targetId);
            return;
        }

        var target = SessionRegistry.FindByCharacter(targetId);
        if (target == null || !target.IsInWorld || target.MapId != session.MapId) return;
        if (Duels.Busy(challengerId) || Duels.Busy(targetId)) return;

        var duel = Duels.Open(challengerId, targetId, session.MapId);
        var offer = new PlayerFightFriendlyRequestedEvent(challengerId, targetId, duel.Id);
        // The challenger also needs the offer to display the waiting dialog.
        await session.SendAsync(offer);
        await target.SendAsync(offer);
    }

    public static async Task AnswerAsync(GameSession session, PlayerFightFriendlyAnswerRequest request)
    {
        using var actor = SessionContext.Push(session);
        var duel = Duels.Take(request.FightId, session.CharacterId, request.Accept);
        if (duel == null) return;
        bool accepted = request.Accept && !await PlayerPolicies.BlocksDuelAsync(session, duel.ChallengerId);

        // Both outcomes dismiss the pending dialog by fight ID. Only acceptance starts a fight.
        var result = new PlayerFightFriendlyAnsweredEvent(duel.Id);
        await session.SendAsync(result);
        long otherId = session.CharacterId == duel.ChallengerId ? duel.TargetId : duel.ChallengerId;
        if (SessionRegistry.FindByCharacter(otherId) is { } recipient)
            await recipient.SendAsync(result);
        if (!accepted) return;

        // A participant can disconnect or change maps during delivery.
        var challenger = SessionRegistry.FindByCharacter(duel.ChallengerId);
        var target = SessionRegistry.FindByCharacter(duel.TargetId);
        if (challenger == null || target == null || !challenger.IsInWorld || !target.IsInWorld
            || challenger.MapId != target.MapId) return;
        await FightHandler.InitiateDuelAsync(challenger, target, challenger.MapId, duel.Id);
    }
}
