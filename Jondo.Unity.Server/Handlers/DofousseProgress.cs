using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Handlers;

/// <summary>DOFOUSSE IV. Each avatar's counters expire with its fight.
/// Only completed objectives are kept across rooms. Yoy follows both live routes documented at
/// https://www.dofuspourlesnoobs.com/saison-pourpre.html (five traps
/// plus a direct kill, or six traps within three rounds).</summary>
internal sealed class DofousseProgress
{
    private static readonly ConditionalWeakTable<FightInstance, Dictionary<long,DofousseProgress>> Runs = new();
    private static DofousseProgress For(FightInstance fight, Fighter player)
    {
        var entries = Runs.GetOrCreateValue(fight);
        if (!entries.TryGetValue(player.Id, out var value)) entries[player.Id] = value = new();
        return value;
    }

    private int contact, low, resonances;
    private readonly Queue<int> direct = new(), traps = new();

    internal bool End(int adjacent) => (contact += adjacent) >= 30;
    internal bool Start(int hp, int max)
    {
        low = hp > 0 && 10L * hp <= max ? low + 1 : 0;
        return low >= 5;
    }
    internal bool Aligned(int count) => (resonances += count) >= 15;
    internal bool Kill(int round, int spell)
    {
        if (spell == 32385) traps.Enqueue(round);
        else if (spell is 32368 or 32369 or 32536) direct.Enqueue(round);
        else return false;
        Bonuses(round);
        return traps.Count >= 5 && (direct.Count > 0 || traps.Count >= 6);
    }

    // Spell 32359, effects 2812 and 226. Expire on a damage read too:
    // a player can spend three rounds without landing another kill.
    internal (int Spells, int Traps) Bonuses(int round)
    {
        while (traps.TryPeek(out var t) && round - t >= 3) traps.Dequeue();
        while (direct.TryPeek(out var d) && round - d >= 3) direct.Dequeue();
        return (20 * traps.Count, 100 * direct.Count);
    }

    internal static (int Spells, int Traps) Yoy(FightInstance fight, Fighter player)
    {
        return player.IncarnatedMonster == 8350 && player.Buffs.TieneEstado(6949)
            ? For(fight, player).Bonuses(fight.RoundNumber) : default;
    }

    private static async Task Award(Fighter player, int objective)
    {
        if (SessionRegistry.PlayerOrCompanion(player.Id) is not { } session) return;
        using var context = SessionContext.Push(session);
        int mark = 99000000 + objective;
        if (!session.State.ElementsUsed.Add(mark)) return;
        DatabaseManager.RememberElement(session.CharacterId, mark);
        await Achievements.AfterMarkAsync(session, mark);
    }

    internal static Task Turn(FightInstance fight, Fighter player, bool start)
    {
        if (player.IncarnatedMonster != 8350 || !player.IsAlive) return Task.CompletedTask;
        if (start && player.Buffs.TieneEstado(6950) && For(fight, player).Start(player.CurrentHP, player.MaxHP))
            return Award(player, 18220);
        if (!start && player.Buffs.TieneEstado(6948) && For(fight, player).End(fight.Todos.Count(
            f => f.IsAlive && f.TeamId != player.TeamId && MapGeometry.Distance(player.CellId, f.CellId) == 1)))
            return Award(player, 18176);
        return Task.CompletedTask;
    }

    internal static Task Hit(FightInstance fight, Fighter source, Fighter target, int spell, int amount)
    {
        if (amount <= 0 || target.TeamId == source.TeamId || source.TeamId != 0) return Task.CompletedTask;
        var player = source.EsInvocado ? fight.Todos.FirstOrDefault(p => p.Id == source.Invocador) : source;
        if (player?.IncarnatedMonster != 8350) return Task.CompletedTask;
        if (player == source && !target.IsAlive && player.Buffs.TieneEstado(6949)
            && For(fight, player).Kill(fight.RoundNumber, spell)) return Award(player, 18219);
        if (spell is 32361 or 32548 || !player.Buffs.TieneEstado(6951)) return Task.CompletedTask;
        var (x, y) = MapGeometry.CellToPoint(target.CellId);
        int count = fight.Todos.Count(f =>
        {
            if (!f.IsAlive || f.TeamId != player.TeamId || f == source) return false;
            var (a, b) = MapGeometry.CellToPoint(f.CellId);
            return x == a || y == b;
        });
        return For(fight, player).Aligned(count) ? Award(player, 18221) : Task.CompletedTask;
    }
}
