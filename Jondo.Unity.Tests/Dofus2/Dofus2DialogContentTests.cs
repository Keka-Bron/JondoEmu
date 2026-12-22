using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// Every 2.07 dialog tree and NPC place in content/dofus2 against the 2.07 client's data: the NPC exists and talks,
/// each message and reply is one of that NPC's, the quests and objectives the replies name exist, and each place is
/// a cell one can stand on. Needs the 2.07 client; without it it checks nothing.
/// </summary>
public sealed class Dofus2DialogContentTests
{
    private static readonly string[] Conditions = ["quest.active", "quest.finished", "quest.canStart", "objective.done", "dungeon.keys", "map"];

    [Fact]
    public void Dialog_trees_use_the_npcs_own_messages_replies_and_quests()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        string common = Path.Combine(client, "data", "common");
        var npcs = D2oFile.Open(Path.Combine(common, "Npcs.d2o")).ReadAll().ToDictionary(n => Convert.ToInt32(n["id"]));
        var quests = D2oFile.Open(Path.Combine(common, "Quests.d2o")).ReadAll().ToDictionary(q => Convert.ToInt32(q["id"]));
        var steps = D2oFile.Open(Path.Combine(common, "QuestSteps.d2o")).ReadAll().ToDictionary(s => Convert.ToInt32(s["id"]));
        using var store = new MapStore(client);
        static HashSet<int> Firsts(object? list) =>
            ((list as IList)?.Cast<IList>() ?? []).Select(e => Convert.ToInt32(e[0])).ToHashSet();
        static List<int> Ints(object? list) => (list as IList)?.Cast<object>().Select(Convert.ToInt32).ToList() ?? [];
        bool ObjectiveOf(int quest, int objective) => quests.TryGetValue(quest, out var q) &&
            Ints(q["stepIds"]).Any(s => steps.TryGetValue(s, out var step) && Ints(step["objectiveIds"]).Contains(objective));

        var dungeons = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/dungeons.json"))).RootElement
            .GetProperty("dungeons").EnumerateArray().ToDictionary(d => d.GetProperty("id").GetInt32());
        var branches = dungeons.Values.Where(d => d.TryGetProperty("branches", out _))
            .SelectMany(d => d.GetProperty("branches").EnumerateArray()).Select(b => b.GetProperty("map").GetInt64()).ToHashSet();
        var files = Directory.GetFiles(Paths.ContentFile("dofus2/dialogs"), "*.json");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            string name = Path.GetFileName(file);
            var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
            int npcId = root.GetProperty("npc").GetInt32();
            Assert.True(npcs.TryGetValue(npcId, out var npc), $"{name}: NPC {npcId} is not in the 2.07 client");
            Assert.Contains(3, Ints(npc["actions"]));
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("why").GetString()), $"{name}: no why");
            var messages = Firsts(npc["dialogMessages"]);
            var replies = Firsts(npc["dialogReplies"]);

            void CheckCondition(JsonElement e)
            {
                if (!e.TryGetProperty("if", out var c)) return;
                foreach (var term in c.GetString()!.Split('&', StringSplitOptions.TrimEntries))
                {
                    var parts = term.TrimStart('!').Split(':');
                    Assert.Contains(parts[0], Conditions);
                    if (parts[0] == "map")
                    {
                        Assert.True(store.Contains(uint.Parse(parts[1])), $"{name}: unknown map in {term}");
                        continue;
                    }
                    if (parts[0] == "dungeon.keys")
                    {
                        Assert.True(dungeons.ContainsKey(int.Parse(parts[1])), $"{name}: unknown dungeon in {term}");
                        continue;
                    }
                    Assert.True(quests.ContainsKey(int.Parse(parts[1])), $"{name}: unknown quest in {term}");
                    if (parts[0] == "objective.done") Assert.True(ObjectiveOf(int.Parse(parts[1]), int.Parse(parts[2])), $"{name}: {term}");
                }
            }

            foreach (var start in root.GetProperty("start").EnumerateArray())
            {
                CheckCondition(start);
                Assert.Contains(start.GetProperty("message").GetInt32(), messages);
            }
            foreach (var message in root.GetProperty("messages").EnumerateObject())
            {
                Assert.Contains(int.Parse(message.Name), messages);
                foreach (var reply in message.Value.EnumerateArray())
                {
                    CheckCondition(reply);
                    Assert.Contains(reply.GetProperty("reply").GetInt32(), replies);
                    if (reply.TryGetProperty("next", out var next)) Assert.Contains(next.GetInt32(), messages);
                    foreach (var action in reply.TryGetProperty("do", out var d) ? d.EnumerateArray().ToList() : [])
                    {
                        var parts = action.GetString()!.Split(':');
                        switch (parts[0])
                        {
                            case "quest.start": Assert.True(quests.ContainsKey(int.Parse(parts[1])), $"{name}: {action}"); break;
                            case "quest.objective": Assert.True(ObjectiveOf(int.Parse(parts[1]), int.Parse(parts[2])), $"{name}: {action}"); break;
                            case "xp": Assert.True(int.Parse(parts[1]) > 0, $"{name}: {action}"); break;
                            case "balloon.astrub": break;
                            case "tutorial.quit": break;
                            case "dungeon.room": Assert.True(branches.Contains(long.Parse(parts[1])), $"{name}: {action}"); break;
                            case "dungeon.leave":
                            case "dungeon.enter": Assert.True(dungeons.ContainsKey(int.Parse(parts[1])), $"{name}: {action}"); break;
                            default: Assert.Fail($"{name}: unknown action {action}"); break;
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void Npc_places_are_cells_one_can_stand_on()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        using var store = new MapStore(client);
        var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/npcs.json"))).RootElement;
        foreach (var spawn in root.GetProperty("spawns").EnumerateArray())
        {
            long mapId = spawn.GetProperty("map").GetInt64();
            int cell = spawn.GetProperty("cell").GetInt32();
            var map = store.GetMap(mapId);
            Assert.NotNull(map);
            Assert.True(map!.Cells[cell].Mov, $"NPC {spawn.GetProperty("npc")} on {mapId} stands on a blocked cell {cell}");
            Assert.Contains(spawn.GetProperty("direction").GetInt32(), new[] { 1, 3 });
            Assert.False(string.IsNullOrWhiteSpace(spawn.GetProperty("why").GetString()));
        }
    }
}
