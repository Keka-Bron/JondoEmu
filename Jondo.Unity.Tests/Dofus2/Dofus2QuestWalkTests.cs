using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Every place a quest sends one to can be reached on foot from the zaaps. Without the client it checks nothing.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2QuestWalkTests
{
    /// <summary>Places no passage of our data leads to yet, by map; each is written in the report with its quests.</summary>
    private static readonly HashSet<long> Known =
    [
        56623104, 56625152, // stages of the Sanguine's crossing: the server lands at the next one
        81003522, // the tutorial's second platform, where Dofus2Tutorial takes a new character
    ];

    [Fact]
    public async Task Every_quest_place_is_reached_on_foot()
    {
        if (Dofus2Maps.FindClient() is null) return;
        using (await MsgsSeat.ComeAsync()) Dofus2QuestPlayer.Learn();
        var walk = new Dofus2WalkGraph();
        Assert.True(walk.Maps > 3000, $"only {walk.Maps} maps are reached");

        var stands = Dofus2Npcs.Peopled.SelectMany(m => Dofus2Npcs.On(m).Select(n => (n.NpcId, Map: m, n.Cell))).ToLookup(n => n.NpcId);
        var lost = new SortedDictionary<long, (SortedSet<int> Quests, SortedSet<string> Whats)>();
        void Miss(long map, int quest, string what)
        {
            if (!lost.TryGetValue(map, out var row)) lost[map] = row = ([], []);
            row.Quests.Add(quest);
            row.Whats.Add(what);
        }
        foreach (var way in Dofus2QuestContent.Closers.Where(c => !c.Only))
        {
            // One of the places is enough, unless all of them are asked for.
            var spots = stands[way.Npc].Select(s => (s.Map, Seen: walk.Has(s.Map, s.Cell), What: $"npc {way.Npc}"))
                .Concat(way.Elements.Select(e => (e.Map, Seen: walk.HasElement(e.Map, e.Element), What: $"element {e.Element}")))
                .Concat(way.Npc > 0 ? [] : way.Maps.Select(m => (Map: m, Seen: walk.Has(m), What: "map"))).ToList();
            if (spots.Count == 0 || (way.All ? spots.All(s => s.Seen) : spots.Any(s => s.Seen))) continue;
            foreach (var spot in spots.Where(s => !s.Seen)) Miss(spot.Map, way.Quest, spot.What + (walk.Has(spot.Map) ? " (cut off)" : ""));
        }
        foreach (var lurk in Dofus2QuestContent.Lurks.Where(l => !walk.Has(l.Map)))
            Miss(lurk.Map, Dofus2QuestContent.Closers.FirstOrDefault(c => c.Objective == lurk.Objective)?.Quest ?? 0, "lurk");

        // Whoever stands for a quest is somewhere one gets to, even when another place is enough.
        foreach (var spawn in Dofus2QuestContent.Read("npcs.json").GetProperty("spawns").EnumerateArray())
            if (spawn.GetProperty("map").GetInt64() is var map && !walk.Has(map, spawn.GetProperty("cell").GetInt32()))
                Miss(map, 0, $"stands {spawn.GetProperty("npc").GetInt32()}" + (walk.Has(map) ? " (cut off)" : ""));

        if (Environment.GetEnvironmentVariable("JONDO_WALK_REPORT") is { Length: > 0 } report)
        {
            File.WriteAllLines(report + ".maps", walk.Lines());
            File.WriteAllLines(report, lost.Select(l =>
                $"{l.Key}\t{Dofus2Interactives.PositionOf(l.Key)}\tsub {Dofus2Maps.SubAreaOf(l.Key)}\tquests {string.Join(',', l.Value.Quests)}\t{string.Join("; ", l.Value.Whats)}").Prepend($"maps reached {walk.Maps}"));
        }
        var news = lost.Where(l => !Known.Contains(l.Key)).ToList();
        Assert.True(news.Count == 0, $"{news.Count} places out of reach: {string.Join(" | ", news.Take(8).Select(l => $"{l.Key} for {string.Join(',', l.Value.Quests)}"))}");
    }
}
