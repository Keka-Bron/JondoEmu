using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Mods;

internal static class PlayerPolicies
{
    internal static bool BlocksAutomaticEncounter(long characterId, AutomaticEncounter encounter)
        => ServerModHooks.All<IPlayerActivityPolicy>().Any(policy => policy.BlocksAutomaticEncounter(characterId, encounter));

    internal static Task<bool> BlocksActivityAsync(PlayerActivity activity)
        => BlocksActivityAsync(SessionContext.Current, activity);

    internal static async Task<bool> BlocksActivityAsync(GameSession session, PlayerActivity activity, bool notify = true)
    {
        Func<string, Task>? notice = notify ? text => session.SendAsync(Managers.InfoMessages.Notice(text)) : null;
        foreach (var policy in ServerModHooks.All<IPlayerActivityPolicy>())
            if (await policy.BlocksActivityAsync(session.CharacterId, activity, session.State.Language, notice))
                return true;
        return false;
    }

    internal static async Task<bool> BlocksDuelAsync(GameSession session, long otherId)
    {
        foreach (var policy in ServerModHooks.All<IPlayerActivityPolicy>())
            if (await policy.BlocksDuelAsync(session.CharacterId, otherId, session.State.Language,
                text => session.SendAsync(Managers.InfoMessages.Notice(text))))
                return true;
        return false;
    }

    internal static void AlignmentChanged(long characterId)
    {
        foreach (var hook in ServerModHooks.All<IPvpEvents>()) hook.AlignmentChanged(characterId);
    }

    internal static void CharacterDeleted(long characterId)
    {
        foreach (var hook in ServerModHooks.All<IPvpEvents>()) hook.CharacterDeleted(characterId);
    }

    internal static async Task AggressionEndedAsync(FightInstance fight, bool attackersWon)
    {
        var hooks = ServerModHooks.All<IPvpEvents>();
        if (hooks.Count == 0) return;
        var winners = People(attackersWon ? fight.Azul : fight.Rojo);
        var losers = People(attackersWon ? fight.Rojo : fight.Azul);
        foreach (var hook in hooks) await hook.AggressionEndedAsync(winners, losers);
    }

    private static PvpCombatant[] People(IEnumerable<Fighter> side)
        => side.Where(f => !f.IsMonster && !f.EsInvocado && f.Id > 0)
            .Select(f => new PvpCombatant(f.Id, f.Level)).ToArray();
}
