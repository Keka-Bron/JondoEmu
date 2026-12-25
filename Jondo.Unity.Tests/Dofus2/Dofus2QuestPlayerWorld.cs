using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What the player of the quests knows: the content, and what the world has to fight, gather and buy.</summary>
internal sealed partial class Dofus2QuestPlayer
{
    // ----- the content ----------------------------------------------------------------------------------------

    /// <summary>Whether the client is there; its data is open then.</summary>
    public static bool Ready()
    {
        if (Dofus2Maps.FindClient() is null) return false;
        Learn();
        return true;
    }

    public static void Learn()
    {
        if (_lines.Count > 0) return;
        string client = Dofus2Maps.FindClient()!;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        Dofus2Dungeons.Open();
        Dofus2Items.Open(client);
        Dofus2Interactives.Open(client);
        Dofus2JobData.Open(client);
        Dofus2Quests.Open(client);
        Dofus2Npcs.Open(client);
        Dofus2Shops.Open();
        Dofus2EstateData.Open(client);
        var lines = new List<Line>();
        foreach (var folder in new[] { "dofus2/quests/dialogs", "dofus2/dialogs" })
            foreach (var file in Directory.GetFiles(Paths.ContentFile(folder), "*.json"))
            {
                var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                int npc = root.GetProperty("npc").GetInt32();
                foreach (var start in root.GetProperty("start").EnumerateArray())
                    lines.Add(LineOf(npc, start.GetProperty("message").GetInt32(), 0, start));
                foreach (var message in root.GetProperty("messages").EnumerateObject())
                    foreach (var reply in message.Value.EnumerateArray())
                        lines.Add(LineOf(npc, int.Parse(message.Name), reply.GetProperty("reply").GetInt32(), reply));
            }
        _places = Dofus2Npcs.Peopled.SelectMany(m => Dofus2Npcs.On(m).Select(n => (n.NpcId, Map: m))).Distinct().ToLookup(p => p.NpcId, p => p.Map);
        _given = lines.SelectMany(l => l.Do).Where(a => a.StartsWith("item.give:")).Select(a => int.Parse(a.Split(':')[1]))
            .Concat(Dofus2QuestContent.Closers.SelectMany(c => c.Give.Select(g => g.Item).Concat(c.OneOf)))
            .Concat(Dofus2QuestContent.Fights.Values.SelectMany(f => f.Give).Select(g => g.Item))
            .Concat(Dofus2Quests.RewardItems).ToHashSet();
        _droppedBy = Enumerable.Range(1, 5000).Where(m => Dofus2Monsters.Kind(m) is not null).SelectMany(m => DatabaseManager.GetMonsterDrops(m, 0).Select(d => (ItemId: d.ObjectId, Monster: m)))
            .GroupBy(d => d.ItemId).ToDictionary(g => g.Key, g => g.Select(d => d.Monster).ToHashSet());
        _streets = Dofus2Maps.InSubAreas([.. Enumerable.Range(0, 1000)]).Where(Dofus2Monsters.Wild).GroupBy(Dofus2Interactives.AreaOf)
            .ToDictionary(g => g.Key, g => g.Min());
        _linesOf = lines.ToLookup(l => l.Npc);
        _lines = lines;
    }

    private static Line LineOf(int npc, int message, int reply, JsonElement e)
    {
        var actions = e.TryGetProperty("do", out var list) ? list.EnumerateArray().Select(a => a.GetString()!).ToList() : [];
        string criterion = Dofus2QuestContent.Text(e, "criterion");
        var quests = QuestsIn(criterion);
        foreach (var parts in actions.Select(a => a.Split(':')))
            if (parts[0] is "quest.begin" or "quest.start" or "quest.objective" or "quest.hand") quests.UnionWith(parts[1].Split(',').Select(int.Parse));
            else if (parts[0] == "quest.fight" && Dofus2QuestContent.Fights.TryGetValue(parts[1], out var fight)) quests.UnionWith(QuestsIn(fight.Criterion));
        return new Line(npc, message, reply, actions, criterion, quests, e.TryGetProperty("next", out var next) ? next.GetInt32() : 0,
            e.TryGetProperty("offer", out _));
    }

    private static HashSet<int> QuestsIn(string criterion) => Term.Matches(criterion).Select(t => (Op: t.Groups[1].Value, Key: int.Parse(t.Groups[3].Value)))
        .Select(t => t.Op switch
        {
            "Qa" or "Qf" or "Xc" => t.Key,
            "Qo" or "Xd" => Dofus2Quests.QuestOfObjective(t.Key),
            "Xs" => Dofus2Quests.QuestOfStep(t.Key),
            _ => 0,
        }).Where(q => q > 0).ToHashSet();

    // ----- what the world has ---------------------------------------------------------------------------------

    private static bool Meets(int monster, IReadOnlySet<long> maps) => maps.Count == 0
        ? Dofus2Monsters.HauntOf(monster) is not null || Dofus2Dungeons.All.Any(d => d.Rooms.Concat(d.Branches).Any(r => r.Monsters.Any(m => m.Kind.Id == monster)))
        : maps.Any(map => Dofus2Monsters.Lives(monster, map) || (Dofus2Dungeons.RoomOf(map)?.Monsters.Any(m => m.Kind.Id == monster) ?? false));

    private bool Lurks(int monster, IReadOnlySet<long> maps) => Dofus2QuestContent.Lurks.Any(l => l.Monsters.Any(m => m.Monster == monster)
        && (maps.Count == 0 || maps.Contains(l.Map)) && Dofus2Quests.Awaits(Player, Dofus2Quests.QuestOfObjective(l.Objective), l.Objective)
        && Dofus2Monsters.RoomFor(l.Map) >= 0);

    /// <summary>The criterion of a drop no quest is needed for: a job's level, an area.</summary>
    private static readonly System.Text.RegularExpressions.Regex Everyones = new(@"^(&?(PJ>\d+,\d+|Po=\d+))*$");

    /// <summary>Whether the 2.07 server hands the item out somewhere, whatever the character's quests.</summary>
    internal static bool Obtainable(int item) => Obtainable(item, []);

    private static bool Obtainable(int item, HashSet<int> asked)
    {
        if (_obtainable.TryGetValue(item, out bool known)) return known;
        if (!asked.Add(item)) return false;
        bool can = Dofus2JobData.Skills.Values.Any(s => s.IsGathering && s.Gathers == item)
            || Dofus2Shops.SellsAnywhere(item, TestShop)
            || _droppedBy.GetValueOrDefault(item, []).Any(m => Meets(m, new HashSet<long>()))
            || Dofus2QuestContent.Loots.Any(l => l.Item == item && Everyones.IsMatch(l.Criterion)
                && (l.Resource > 0 ? Obtainable(l.Resource, asked) : l.Monsters.Any(m => Meets(m, new HashSet<long>()))))
            || Dofus2JobData.RecipesOf(item).Any(r => r.Ingredients.Keys.All(i => Obtainable(i, asked)));
        asked.Remove(item);
        if (can || asked.Count == 0) _obtainable[item] = can;
        return can;
    }

    private bool ObtainableNow(int item) => Obtainable(item) || _given.Contains(item) || Dofus2QuestContent.Loots.Any(l => l.Item == item
        && Stands(l.Criterion) && Dofus2QuestContent.Holds(Player, l.Criterion)
        && (l.Resource > 0 ? Obtainable(l.Resource) : l.Monsters.Any(m => Meets(m, new HashSet<long>()) || Lurks(m, new HashSet<long>()))));

    /// <summary>
    /// Whether something gives the item at some point of the game: also what a dialog gives, a drop of another moment of
    /// a quest, a box's content, a wild mount caught with the net and the spell someone teaches, and what is made of those.
    /// </summary>
    private bool Sourced(int item, HashSet<int> asked)
    {
        if (Obtainable(item) || _given.Contains(item)) return true;
        if (!asked.Add(item)) return false;
        var anywhere = new HashSet<long>();
        bool can = Dofus2QuestContent.Loots.Any(l => l.Item == item && (l.Resource > 0 ? Sourced(l.Resource, asked) : l.Monsters.Any(m => Meets(m, anywhere)
                || Dofus2QuestContent.Lurks.Any(k => k.Monsters.Any(x => x.Monster == m)) || Dofus2QuestContent.Closers.Any(c => c.Fight.Any(x => x.Monster == m)) || Dofus2QuestContent.Fights.Values.Any(f => f.Monsters.Any(x => x.Monster == m)))))
            || Dofus2JobData.RecipesOf(item).Any(r => r.Ingredients.Keys.All(i => Sourced(i, asked)))
            || _given.Any(box => LootBoxes.BoxOf(box) is { } opened && opened.Group.Items.Any(i => i.ItemId == item))
            || _lines.Any(l => l.Do.Contains($"spell.learn:{Taming}")) && Sourced(Dofus2Captures.Net, asked)
                && Enumerable.Range(1, 5000).Any(m => Dofus2Captures.WildOf([(m, 1)])?.WildCertificate == item && Meets(m, anywhere));
        asked.Remove(item);
        return can;
    }

    private const int Taming = 414;

    /// <summary>Goes to the area where a resource counts, for one that only does there.</summary>
    private bool Stands(string criterion)
    {
        if (System.Text.RegularExpressions.Regex.Match(criterion, @"\bPo=(\d+)") is not { Success: true } area) return true;
        Player.MapId = _streets.GetValueOrDefault(int.Parse(area.Groups[1].Value));
        return Player.MapId > 0;
    }
}
