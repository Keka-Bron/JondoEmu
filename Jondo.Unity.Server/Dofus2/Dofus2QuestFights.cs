using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The fights a reply starts for a quest (content/dofus2/quests/fights.json), on the map the character stands on.</summary>
internal static class Dofus2QuestFights
{
    private static readonly ConditionalWeakTable<Dofus2Fight, Started> _which = new();

    /// <summary>A quest's fight, and who began it.</summary>
    private sealed record Started(string Key, long By);

    /// <summary>Whether the fight may be had now.</summary>
    public static bool May(Dofus2Player player, string key) =>
        Dofus2QuestContent.Fights.TryGetValue(key, out var fight) && Dofus2QuestContent.Holds(player, fight.Criterion);

    public static async Task StartAsync(Dofus2Player player, string key)
    {
        if (player.Fight is not null || !May(player, key)) return;
        var wanted = Dofus2QuestContent.Fights[key];
        await AttackAsync(player, Known(wanted.Monsters), key, Known(wanted.Allies), wanted.AlliesMustLive);
        if (player.Fight is { } fight) _which.AddOrUpdate(fight, new Started(key, player.Character.Id));

        List<(Dofus2MonsterKind Kind, int Grade)> Known(IEnumerable<(int Monster, int Grade)> those)
        {
            var known = new List<(Dofus2MonsterKind Kind, int Grade)>();
            foreach (var (id, grade) in those)
            {
                if (Dofus2Monsters.Kind(id) is not { } kind) continue;
                int its = wanted.ByLevel ? kind.Grades[ResourceProtectors.GradeFor(kind.Grades.Select(g => g.Level).ToList(), player.Level)].Grade : grade;
                known.Add((kind, its));
            }
            return known;
        }
    }

    /// <summary>The monsters that using an element brings out.</summary>
    public static async Task AmbushAsync(Dofus2Player player, IEnumerable<(int Monster, int Grade)> foes, string what)
    {
        if (player.Fight is not null) return;
        await AttackAsync(player, foes.Where(f => Dofus2Monsters.Kind(f.Monster) is not null).Select(f => (Dofus2Monsters.Kind(f.Monster)!, f.Grade)).ToList(), what);
    }

    private static async Task AttackAsync(Dofus2Player player, List<(Dofus2MonsterKind Kind, int Grade)> monsters, string what,
        List<(Dofus2MonsterKind Kind, int Grade)>? allies = null, bool alliesMustLive = false)
    {
        if (monsters.Count > 0 && Dofus2Monsters.Ambush(player.MapId, player.CellId, monsters, allies, alliesMustLive) is { } group) await Dofus2Fight.StartAsync(player, group);
        else Dofus2Log.Warn("quests", $"the fight {what} has no room on {player.MapId}");
    }

    /// <summary>
    /// What winning one leaves: its marks and what the beaten hand over. Whoever only lent a hand gets them if the
    /// quest is at that point for it too.
    /// </summary>
    public static async Task WonAsync(Dofus2Player player, Dofus2Fight fight, Func<Dofus2Player, int, int, Task> give)
    {
        if (!_which.TryGetValue(fight, out var started) || player.Character.Id != started.By && !May(player, started.Key)) return;
        var won = Dofus2QuestContent.Fights[started.Key];
        foreach (long mark in won.Marks) Dofus2QuestMemory.Remember(player, mark);
        foreach (var (item, count) in won.Give) await give(player, item, count);
    }
}
