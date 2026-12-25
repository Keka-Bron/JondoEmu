using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The fights of the alignment quests, against the monsters an NPC sets on the character or a group only it sees,
/// and what the wild monsters leave for a quest. Read from content/dofus2/align/spots.json.
/// </summary>
internal static class Dofus2AlignFights
{
    private const string Tag = "alignment quests";

    /// <summary>
    /// Won does its objective, takes and gives; Lost is an objective that losing does; Seen remembers the result for
    /// the talk that follows.
    /// </summary>
    internal sealed record Battle(string Name, IReadOnlyList<(int Monster, int Count)> Foes, (int Quest, int Objective)? Won,
        (int Quest, int Objective)? Lost, (int Quest, int Objective)? Seen, IReadOnlyList<(int Item, int Count)> Take,
        IReadOnlyList<(int Item, int Count)> Give);

    /// <summary>An item the monsters leave, Per each, until Need are held; Done also does the objective.</summary>
    internal sealed record Drop(int Quest, int Objective, IReadOnlyList<int> Monsters, int Item, int Need, int Per, bool Done);

    private static readonly Lazy<(IReadOnlyDictionary<string, Battle> Battles, IReadOnlyList<Drop> Drops)> _table = new(Read);

    public static IReadOnlyDictionary<string, Battle> Battles => _table.Value.Battles;
    public static IReadOnlyList<Drop> Drops => _table.Value.Drops;

    private sealed record Launch(Battle Battle, long Character);

    private static readonly ConditionalWeakTable<Dofus2MonsterGroup, Launch> _launches = [];
    private static readonly ConcurrentDictionary<(long Character, int Quest, int Objective), bool?> _results = new();

    private static (IReadOnlyDictionary<string, Battle>, IReadOnlyList<Drop>) Read()
    {
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/align/spots.json"))).RootElement;
            return (root.GetProperty("fights").EnumerateObject().Select(f => new Battle(f.Name, Dofus2AlignQuests.Pairs(f.Value, "foes"),
                    One(f.Value, "objective"), One(f.Value, "lost"), One(f.Value, "seen"),
                    Dofus2AlignQuests.Pairs(f.Value, "take"), Dofus2AlignQuests.Pairs(f.Value, "give"))).ToDictionary(b => b.Name),
                root.GetProperty("drops").EnumerateArray().Select(d => new Drop(Dofus2AlignQuests.Number(d, "quest"),
                    Dofus2AlignQuests.Number(d, "awaits"), Dofus2AlignQuests.Numbers(d, "monsters"), Dofus2AlignQuests.Number(d, "item"),
                    Dofus2AlignQuests.Number(d, "need"), Dofus2AlignQuests.Number(d, "per"), Dofus2AlignQuests.Flag(d, "done"))).ToList());
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the fights of the alignment quests could not be read: {ex.Message}");
            return (new Dictionary<string, Battle>(), []);
        }

        static (int, int)? One(JsonElement e, string name) =>
            Dofus2AlignQuests.Numbers(e, name) is [var quest, var objective] ? (quest, objective) : null;
    }

    // ----- what was seen and won ------------------------------------------------------------------------------

    public static void See(Dofus2Player player, int quest, int objective) =>
        _results.TryAdd((player.Character.Id, quest, objective), null);

    public static bool Seen(Dofus2Player player, int quest, int objective) =>
        _results.ContainsKey((player.Character.Id, quest, objective));

    /// <summary>Whether that quest's fight was fought, with that result the last time.</summary>
    public static bool Ended(Dofus2Player player, int quest, int objective, bool won) =>
        _results.GetValueOrDefault((player.Character.Id, quest, objective)) == won;

    // ----- fights ---------------------------------------------------------------------------------------------

    /// <summary>The foes of a battle, each in the highest grade the character's level reaches.</summary>
    public static Dofus2MonsterGroup? GroupFor(Dofus2Player player, string name, int cell)
    {
        if (!Battles.TryGetValue(name, out var battle)) return null;
        var foes = new List<(Dofus2MonsterKind Kind, int Grade)>();
        Dofus2MonsterGroup? group = null;
        foreach (var (monster, count) in battle.Foes)
        {
            if (Dofus2Monsters.Kind(monster) is not { Grades.Count: > 0 } kind) return null;
            int grade = ResourceProtectors.GradeFor(kind.Grades.Select(g => g.Level).ToList(), player.Level);
            if ((group ??= Dofus2Monsters.Ambush(player.MapId, cell, kind, grade)) is null) return null;
            for (int i = 0; i < count; i++) foes.Add((kind, kind.Grades[grade].Grade));
        }
        if (group is null) return null;
        group = new Dofus2MonsterGroup { Id = group.Id, MapId = group.MapId, CellId = cell, Monsters = foes, Ambush = true };
        _launches.Add(group, new Launch(battle, player.Character.Id));
        return group;
    }

    /// <summary>How a fight begins, apart so that the tests can settle theirs at once.</summary>
    internal static Func<Dofus2Player, Dofus2MonsterGroup, Task> Begin = Dofus2Fight.StartAsync;

    public static async Task StartAsync(Dofus2Player player, string name)
    {
        if (player.Fight is not null) return;
        if (GroupFor(player, name, player.CellId) is { } group) await Begin(player, group);
        else Dofus2Log.Warn(Tag, $"no fight {name} on {player.MapId}");
    }

    /// <summary>A fight is over and the character is back on its map: what it was worth to its quests.</summary>
    public static async Task OverAsync(Dofus2Player player, Dofus2MonsterGroup? group, IReadOnlyList<(int Monster, int Grade)> beaten, bool won)
    {
        if (group is not null && _launches.TryGetValue(group, out var launch)) await SettleAsync(player, launch, won);
        if (won) await GatherAsync(player, beaten);
        await Dofus2AlignSpots.CheckAsync(player);
    }

    private static async Task SettleAsync(Dofus2Player player, Launch launch, bool won)
    {
        var battle = launch.Battle;
        bool Awaits((int Quest, int Objective)? o) => o is { } x && Dofus2Quests.Awaits(player, x.Quest, x.Objective);
        // Whoever came to help and is at the same point is served too.
        if (launch.Character != player.Character.Id && !Awaits(battle.Won) && !Awaits(battle.Lost)) return;
        if (battle.Seen is { } seen) _results[(player.Character.Id, seen.Quest, seen.Objective)] = won;
        if (!won)
        {
            if (battle.Lost is { } lost) await Dofus2Quests.ValidateObjectiveAsync(player, lost.Quest, lost.Objective);
            return;
        }
        if (battle.Take.Any(t => !Holds(player, t.Item, t.Count))) return;
        if (battle.Won is { } done && Awaits(done)) await Dofus2Quests.ValidateObjectiveAsync(player, done.Quest, done.Objective, HandOverAsync);
        else await HandOverAsync();

        async Task HandOverAsync()
        {
            foreach (var (item, count) in battle.Take) await Dofus2Jobs.TakeAsync(player, item, count);
            foreach (var (item, count) in battle.Give) await Dofus2Npcs.RunAsync(player, $"item.give:{item}:{count}");
        }
    }

    /// <summary>What the fallen monsters leave for the quests under way.</summary>
    private static async Task GatherAsync(Dofus2Player player, IReadOnlyList<(int Monster, int Grade)> beaten)
    {
        foreach (var drop in Drops.Where(d => Dofus2Quests.Awaits(player, d.Quest, d.Objective)).ToList())
        {
            int fallen = beaten.Count(b => drop.Monsters.Contains(b.Monster));
            int found = Math.Min(fallen * drop.Per, drop.Need - Held(player, drop.Item));
            if (found > 0) await Dofus2Npcs.RunAsync(player, $"item.give:{drop.Item}:{found}");
            if (drop.Done && fallen > 0 && Holds(player, drop.Item, drop.Need))
                await Dofus2Quests.ValidateObjectiveAsync(player, drop.Quest, drop.Objective);
        }
    }

    internal static int Held(Dofus2Player player, int item) =>
        player.Inventory.Where(i => i.Gid == item && Dofus2Boosts.InHand(i)).Sum(i => i.Quantity);

    internal static bool Holds(Dofus2Player player, int item, int count) => Held(player, item) >= count;
}
