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
    /// <summary>The conditions of the alignment quests: how many numbers each takes, and whether they are a quest and its objective.</summary>
    private static readonly string[] Alignment = ["align.next", "align.awaits", "align.hour", "align.sex", "align.seen", "align.won",
        "align.lost", "align.worn", "align.souls", "align.late", "align.rank", "align.order", "align.mayLeaveOrder"];

    private static readonly string[] Conditions = ["quest.active", "quest.finished", "quest.canStart", "objective.done", "dungeon.keys", "map",
        "align.side", "align.mayChange", "align.clean", "align.minority", "align.step", .. Alignment, "level", "kamas", "reply.last",
        "item", "spells.raised", "job.knows", "job.canLearn", "job.full", "job.canForget", "trial.done", "trial.within", "dopeul.rested", "dopeul.beaten", "stats.raised",
        "marriage.married", "marriage.may", "marriage.spouse"];

    [Fact]
    public void Dialog_trees_use_the_npcs_own_messages_replies_and_quests()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        string common = Path.Combine(client, "data", "common");
        var npcs = D2oFile.Open(Path.Combine(common, "Npcs.d2o")).ReadAll().ToDictionary(n => Convert.ToInt32(n["id"]));
        var quests = D2oFile.Open(Path.Combine(common, "Quests.d2o")).ReadAll().ToDictionary(q => Convert.ToInt32(q["id"]));
        var steps = D2oFile.Open(Path.Combine(common, "QuestSteps.d2o")).ReadAll().ToDictionary(s => Convert.ToInt32(s["id"]));
        HashSet<int> Ids(string file) => D2oFile.Open(Path.Combine(common, file)).ReadAll().Select(o => Convert.ToInt32(o["id"])).ToHashSet();
        var jobs = Ids("Jobs.d2o");
        var items = Ids("Items.d2o");
        var monsters = Ids("Monsters.d2o");
        void CheckJobs(string[] parts, string where)
        {
            bool counts = parts[0].StartsWith("item");
            Assert.True((counts ? items : jobs).Contains(int.Parse(parts[1])), where);
            Assert.Equal(counts || parts[0] is "trial.within" or "trial.fight" ? 3 : 2, parts.Length);
            if (parts[0] == "trial.fight") Assert.Contains(int.Parse(parts[2]), monsters);
            else if (parts.Length > 2) Assert.True(int.Parse(parts[2]) > 0, where);
        }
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
                    if (Alignment.Contains(parts[0]))
                    {
                        var args = parts.Skip(1).Select(int.Parse).ToList();
                        bool right = (parts[0], args) switch
                        {
                            ("align.order" or "align.mayLeaveOrder", []) => true,
                            ("align.next", [var quest]) => Dofus2AlignQuests.All.ContainsKey(quest),
                            ("align.awaits" or "align.seen" or "align.won" or "align.lost", [var quest, var objective]) => ObjectiveOf(quest, objective),
                            ("align.late", [var quest, > 0]) => quests.ContainsKey(quest),
                            ("align.hour", [>= 0 and < 24, >= 0 and <= 24]) => true,
                            ("align.sex", [0 or 1]) => true,
                            ("align.rank", [> 0 and < 35]) => true,
                            ("align.worn", [var item]) => items.Contains(item),
                            ("align.souls", [var monster, > 0]) => monsters.Contains(monster),
                            _ => false,
                        };
                        Assert.True(right, $"{name}: {term}");
                        continue;
                    }
                    if (parts[0].StartsWith("align.") || parts[0] is "level" or "kamas")
                    {
                        CheckNumber(parts, name, term);
                        continue;
                    }
                    if (parts[0].StartsWith("marriage."))
                    {
                        if (parts[0] == "marriage.spouse") Assert.True(parts[1] is "0" or "1", $"{name}: {term}");
                        else Assert.Single(parts);
                        continue;
                    }
                    if (parts[0] is "item" or "spells.raised")
                    {
                        if (parts[0] == "item") Assert.True(int.Parse(parts[1]) > 0 && int.Parse(parts[2]) > 0, $"{name}: {term}");
                        continue;
                    }
                    if (parts[0] == "item" || parts[0].StartsWith("job.") || parts[0].StartsWith("trial."))
                    {
                        CheckJobs(parts, $"{name}: {term}");
                        continue;
                    }
                    if (parts[0] == "stats.raised")
                    {
                        CheckNumber(parts, name, term);
                        continue;
                    }
                    if (parts[0].StartsWith("dopeul."))
                    {
                        if (parts[0] is "dopeul.rested" or "dopeul.beaten") Assert.Contains(int.Parse(parts[1]), monsters);
                        else Assert.Single(parts);
                        continue;
                    }
                    // The reply a condition looks back at is one of the same conversation's.
                    if (parts[0] == "reply.last")
                    {
                        Assert.Contains($"\"reply\": {parts[1]},", File.ReadAllText(file));
                        continue;
                    }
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
                            case "align.side" or "stats.reset": CheckNumber(parts, name, action.GetString()!); break;
                            case "align.leaveOrder": Assert.Single(parts); break;
                            case "align.fight": Assert.True(Dofus2AlignFights.Battles.ContainsKey(parts[1]), $"{name}: {action}"); break;
                            case "align.souls": Assert.Contains(int.Parse(parts[1]), monsters); break;
                            case "kamas": Assert.True(int.Parse(parts[1]) != 0, $"{name}: {action}"); break;
                            case "job.learn" or "job.forget" or "item.give" or "trial.start" or "trial.fight":
                                CheckJobs(parts, $"{name}: {action}");
                                break;
                            case "item.take":
                                CheckJobs(parts, $"{name}: {action}");
                                // Unless the same reply hands one over: that one only takes the place of what was left.
                                if (!reply.GetProperty("do").EnumerateArray().Any(d => d.GetString() == $"item.give:{parts[1]}:{parts[2]}"))
                                    Assert.Contains($"item:{parts[1]}:{parts[2]}", reply.GetProperty("if").GetString()!.Split('&'));
                                break;
                            case "dopeul.circuit" or "dopeul.trial": Assert.Single(parts); break;
                            case "dopeul.spend": Assert.Contains(int.Parse(parts[1]), monsters); break;
                            case "map.go": Assert.True(store.Contains(uint.Parse(parts[1])), $"{name}: {action}"); break;
                            case "dopeul.fight":
                                Assert.True(quests.ContainsKey(int.Parse(parts[1])), $"{name}: {action}");
                                Assert.Contains(int.Parse(parts[2]), monsters);
                                break;
                            case "spell.forget": break;
                            case "balloon.astrub": break;
                            case "tutorial.quit": break;
                            case "bank.open" or "marriage.ask" or "marriage.yes" or "marriage.no" or "marriage.divorce": Assert.Single(parts); break;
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

    private static void CheckNumber(string[] parts, string name, string term)
    {
        int most = parts[0] switch { "align.side" or "align.minority" => 2, "align.step" => 9, "level" => 200, _ => int.MaxValue };
        int least = parts[0] is "align.minority" or "level" or "kamas" ? 1 : 0;
        if (parts[0] is "align.mayChange" or "align.clean") Assert.Single(parts);
        else Assert.InRange(int.Parse(parts[1]), least, most);
    }

    /// <summary>Whoever is asked for kamas has them: a reply that takes them asks for as many.</summary>
    [Fact]
    public void A_reply_that_takes_kamas_asks_for_them()
    {
        foreach (var file in Directory.GetFiles(Paths.ContentFile("dofus2/dialogs"), "*.json"))
        foreach (var message in JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("messages").EnumerateObject())
        foreach (var reply in message.Value.EnumerateArray())
        {
            if (!reply.TryGetProperty("do", out var d)) continue;
            foreach (var taken in d.EnumerateArray().Select(a => a.GetString()!).Where(a => a.StartsWith("kamas:-")))
                Assert.Contains("kamas:" + taken["kamas:-".Length..], reply.GetProperty("if").GetString()!.Split('&'));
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
