using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// Guards against an edit for one quest dropping what another quest stands on. «Inspection Round» lost
    /// its fight when another quest's work rewrote the guard's conversation: the fight row was still in
    /// npc_fights.json, but no line of the new tree offered its reply, so the guard only talked.
    /// <list type="bullet">
    /// <item>Every fight a dialogue reply starts is offered by some reachable line of that NPC's tree.</item>
    /// <item>Every quest a dialogue line serves is still offered by some reachable line of that NPC.</item>
    /// <item>An NPC's conversation for one map does not hide what its general one does for a quest there.</item>
    /// <item>Every content row a played quest was played with (played_quest_rows.json) is still there.</item>
    /// </list>
    /// </summary>
    public class PlayedQuestContentTests
    {
        /// <summary>Fight rows no tree offers today, each with why it is left as it is.</summary>
        private static readonly Dictionary<(int Npc, int Reply), string> UnofferedFights = new()
        {
            [(2911, 25004)] = "an official reply of another message of the NPC; the quest's fight starts from 25002",
            [(2911, 25007)] = "an official reply of another message of the NPC; the quest's fight starts from 25002",
            [(2441, 21672)] = "the NPC's tree starts the defence of agent Oterces from 21671; review when that quest is replayed",
        };

        private static readonly string[] QuestKeys = { "quest", "startsQuest", "beforeQuest", "afterQuest" };
        private static readonly string[] ObjectiveKeys = { "objective", "afterObjective", "beforeObjective", "completes" };

        private sealed class Block
        {
            public int Npc;
            public int Map;
            public JsonElement Root;
            public readonly Dictionary<int, JsonElement> Lines = new();
        }

        private static JsonDocument Read(string relative)
        {
            var path = Path.Combine(Paths.ContentDir, relative);
            Assert.True(File.Exists(path), path + " is missing");
            return JsonDocument.Parse(File.ReadAllText(path));
        }

        private static int Int(JsonElement e, string key, int otherwise = 0)
            => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : otherwise;

        private static int? IntOrNull(JsonElement e, string key)
            => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

        private static IEnumerable<JsonElement> Array(JsonElement e, string key)
            => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();

        private static List<Block> Blocks(JsonDocument dialogues)
        {
            var blocks = new List<Block>();
            foreach (var b in Array(dialogues.RootElement, "dialogues"))
            {
                var block = new Block { Npc = Int(b, "npc"), Map = Int(b, "map"), Root = b };
                foreach (var line in Array(b, "lines"))
                    if (IntOrNull(line, "message") is int m) block.Lines[m] = line;
                blocks.Add(block);
            }
            return blocks;
        }

        private static IEnumerable<int> Starts(Block b)
        {
            if (IntOrNull(b.Root, "opening") is int o) yield return o;
            if (IntOrNull(b.Root, "sulkLine") is int s) yield return s;
            foreach (var entry in Array(b.Root, "openings"))
            {
                if (IntOrNull(entry, "message") is int m) yield return m;
                foreach (var line in Array(entry, "oneOf")) yield return line.GetInt32();
            }
        }

        /// <summary>
        /// Every (block, line) a conversation can show: from each opening, along next / otherwise / refused,
        /// and across thenNpc + thenLine to another NPC of the same map (or of no map).
        /// </summary>
        private static HashSet<(int Block, int Line)> Reachable(List<Block> blocks)
        {
            var byNpc = blocks.Select((b, i) => (b, i)).ToLookup(x => x.b.Npc, x => x.i);
            var seen = new HashSet<(int, int)>();
            var todo = new Stack<(int, int)>();
            void Add(int i, int line)
            {
                if (blocks[i].Lines.ContainsKey(line) && seen.Add((i, line))) todo.Push((i, line));
            }
            for (var i = 0; i < blocks.Count; i++)
                foreach (var m in Starts(blocks[i])) Add(i, m);
            while (todo.Count > 0)
            {
                var (i, m) = todo.Pop();
                foreach (var c in Array(blocks[i].Lines[m], "choices"))
                {
                    foreach (var key in new[] { "next", "otherwise", "refused" })
                        if (IntOrNull(c, key) is int n) Add(i, n);
                    if (IntOrNull(c, "thenNpc") is not int other) continue;
                    var thenLine = IntOrNull(c, "thenLine");
                    foreach (var j in byNpc[other])
                    {
                        var from = blocks[i].Map;
                        var to = blocks[j].Map;
                        if (to != 0 && from != 0 && to != from) continue;
                        if (thenLine is int l) Add(j, l);
                        else foreach (var s in Starts(blocks[j])) Add(j, s);
                    }
                }
            }
            return seen;
        }

        private static HashSet<string> QuestTokens(JsonElement choice)
        {
            var tokens = new HashSet<string>();
            foreach (var key in QuestKeys)
                if (IntOrNull(choice, key) is int q) tokens.Add("quest " + q);
            // A reply that draws one of several quests serves each of them (Darwin Chester's hunts).
            // And one that hands over several at once (Rosal's four dragons).
            foreach (var q in Array(choice, "startsQuestOneOf").Concat(Array(choice, "alsoStartsQuests")))
                if (q.ValueKind == JsonValueKind.Number && q.TryGetInt32(out var drawn)) tokens.Add("quest " + drawn);
            foreach (var key in ObjectiveKeys)
                if (IntOrNull(choice, key) is int o) tokens.Add("objective " + o);
            return tokens;
        }

        [Fact]
        public void Every_dialogue_fight_is_offered_by_a_reachable_line()
        {
            using var dialogues = Read(Path.Combine("npcs", "dialogues.json"));
            using var fights = Read(Path.Combine("fights", "npc_fights.json"));
            var blocks = Blocks(dialogues);
            var reachable = Reachable(blocks);
            var withTree = blocks.Select(b => b.Npc).ToHashSet();

            var missing = new List<string>();
            foreach (var row in Array(fights.RootElement, "fights"))
            {
                var npc = Int(row, "npc");
                if (IntOrNull(row, "reply") is not int reply || !withTree.Contains(npc)) continue;
                if (UnofferedFights.ContainsKey((npc, reply))) continue;
                var map = Int(row, "map");
                var offered = reachable.Any(r =>
                {
                    var b = blocks[r.Block];
                    if (b.Npc != npc || (map != 0 && b.Map != 0 && b.Map != map)) return false;
                    return r.Line == reply || Array(b.Lines[r.Line], "choices").Any(c => Int(c, "reply") == reply);
                });
                if (!offered) missing.Add($"npc {npc} map {map} reply {reply}");
            }
            Assert.True(missing.Count == 0,
                "These npc_fights.json rows start from a reply no reachable dialogue line offers, so the NPC only "
                + "talks; give the reply back to the NPC's tree:\n" + string.Join("\n", missing));
        }

        [Fact]
        public void Every_quest_line_is_still_offered_by_its_npc()
        {
            using var dialogues = Read(Path.Combine("npcs", "dialogues.json"));
            var blocks = Blocks(dialogues);
            var reachable = Reachable(blocks);

            var offered = new Dictionary<int, HashSet<string>>();
            foreach (var (i, m) in reachable)
            {
                if (!offered.TryGetValue(blocks[i].Npc, out var set)) offered[blocks[i].Npc] = set = new();
                foreach (var c in Array(blocks[i].Lines[m], "choices")) set.UnionWith(QuestTokens(c));
            }

            var lost = new List<string>();
            for (var i = 0; i < blocks.Count; i++)
                foreach (var (m, line) in blocks[i].Lines)
                {
                    if (reachable.Contains((i, m))) continue;
                    var tokens = Array(line, "choices").SelectMany(QuestTokens).ToHashSet();
                    offered.TryGetValue(blocks[i].Npc, out var set);
                    tokens.ExceptWith(set ?? new HashSet<string>());
                    if (tokens.Count > 0)
                        lost.Add($"npc {blocks[i].Npc} map {blocks[i].Map} line {m}: {string.Join(", ", tokens.OrderBy(t => t))}");
                }
            Assert.True(lost.Count == 0,
                "These dialogue lines serve a quest that no reachable line of the NPC offers any more (an opening "
                + "was replaced without the quest's way in); add an opening gated on the quest:\n" + string.Join("\n", lost));
        }

        /// <summary>
        /// A conversation written for a map replaces the NPC's general one there, whole. Zeurg, Djaul and
        /// Tylezia each had a quest's reply in the general one and a later quest's conversation on the very
        /// map where the first is done, so they no longer offered it. The rule above does not see it: the
        /// line is reachable, only never on that map.
        /// </summary>
        [Fact]
        public void No_conversation_of_a_map_hides_the_general_one_s_quest_replies_there()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            using var quests = JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
            using var dialogues = Read(Path.Combine("npcs", "dialogues.json"));
            var blocks = Blocks(dialogues);
            var onMap = blocks.Where(b => b.Map != 0).ToLookup(b => (b.Npc, b.Map));

            static JsonElement? Entry(JsonElement root, string table, int id)
                => root.GetProperty(table).TryGetProperty(id.ToString(), out var e) ? e : null;
            static IEnumerable<JsonElement> Choices(Block b) => b.Lines.Values.SelectMany(l => Array(l, "choices"));

            var hidden = new SortedSet<string>();
            foreach (var general in blocks.Where(b => b.Map == 0))
                foreach (var choice in Choices(general))
                {
                    var reply = Int(choice, "reply");
                    if (IntOrNull(choice, "completes") is int objective
                        && Entry(quests.RootElement, "objectives", objective) is JsonElement o)
                        foreach (var own in onMap[(general.Npc, Int(o, "map"))])
                            if (!Choices(own).Any(c => Int(c, "reply") == reply))
                                hidden.Add($"npc {own.Npc} map {own.Map}: reply {reply}, objective {objective}");

                    if (IntOrNull(choice, "startsQuest") is int quest
                        && Entry(quests.RootElement, "quests", quest) is JsonElement q)
                        foreach (var giver in Array(q, "givers").Where(g => g[0].GetInt32() == general.Npc))
                            foreach (var own in onMap[(general.Npc, giver[1].GetInt32())])
                                if (!Choices(own).Any(c => IntOrNull(c, "startsQuest") == quest))
                                    hidden.Add($"npc {own.Npc} map {own.Map}: reply {reply}, start of quest {quest}");
                }
            Assert.True(hidden.Count == 0,
                "These replies are in the NPC's general conversation, but the NPC has another one on the map where the "
                + "quest needs them, and that one is all it says there; join the two:\n" + string.Join("\n", hidden));
        }

        [Fact]
        public void Every_row_a_played_quest_stands_on_is_still_there()
        {
            var lockPath = Path.Combine(AppContext.BaseDirectory, "Content", "played_quest_rows.json");
            Assert.True(File.Exists(lockPath), lockPath + " is missing (it is copied from Jondo.Unity.Tests/Content)");
            using var lockDoc = JsonDocument.Parse(File.ReadAllText(lockPath));

            var docs = new Dictionary<string, JsonDocument>();
            JsonDocument? Doc(string file)
            {
                if (docs.TryGetValue(file, out var d)) return d;
                var path = Path.Combine(Paths.ContentDir, file.Replace('/', Path.DirectorySeparatorChar));
                return docs[file] = File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path)) : null;
            }

            try
            {
                var dialogueUnits = new HashSet<string>();
                var projections = new Dictionary<string, HashSet<string>>();
                string Value(JsonElement v) => v.ValueKind == JsonValueKind.String ? "s" + v.GetString() : "n" + v.GetRawText();
                string Project(JsonElement row, string[] keys)
                {
                    var parts = new List<string>();
                    foreach (var k in keys)
                    {
                        if (!row.TryGetProperty(k, out var v) || (v.ValueKind != JsonValueKind.Number && v.ValueKind != JsonValueKind.String))
                            return "";
                        parts.Add(k + "=" + Value(v));
                    }
                    return string.Join("|", parts);
                }

                var lost = new List<string>();
                foreach (var quest in lockDoc.RootElement.GetProperty("quests").EnumerateObject())
                    foreach (var row in quest.Value.EnumerateArray())
                    {
                        var file = row.GetProperty("file").GetString()!;
                        var doc = Doc(file);
                        if (doc == null) { lost.Add($"quest {quest.Name}: {file} is gone"); continue; }
                        bool present;
                        if (file == "npcs/dialogues.json")
                        {
                            if (dialogueUnits.Count == 0)
                                foreach (var b in Blocks(doc))
                                {
                                    foreach (var o in Array(b.Root, "openings"))
                                        dialogueUnits.Add($"{b.Npc}|{b.Map}|o{Int(o, "message")}");
                                    foreach (var (m, line) in b.Lines)
                                        foreach (var c in Array(line, "choices"))
                                            dialogueUnits.Add($"{b.Npc}|{b.Map}|l{m}|r{Int(c, "reply")}");
                                }
                            var head = $"{Int(row, "npc")}|{Int(row, "map")}|";
                            present = IntOrNull(row, "opening") is int opening
                                ? dialogueUnits.Contains(head + "o" + opening)
                                : dialogueUnits.Contains(head + $"l{Int(row, "line")}|r{Int(row, "reply")}");
                        }
                        else
                        {
                            var list = row.GetProperty("_list").GetString()!;
                            var keys = row.EnumerateObject().Select(p => p.Name).Where(n => n != "file" && n != "_list")
                                .OrderBy(n => n, StringComparer.Ordinal).ToArray();
                            var id = file + "#" + list + "#" + string.Join(",", keys);
                            if (!projections.TryGetValue(id, out var set))
                            {
                                projections[id] = set = new HashSet<string>();
                                if (doc.RootElement.TryGetProperty(list, out var rows) && rows.ValueKind == JsonValueKind.Array)
                                    foreach (var r in rows.EnumerateArray())
                                        if (r.ValueKind == JsonValueKind.Object) set.Add(Project(r, keys));
                            }
                            present = set.Contains(Project(row, keys));
                        }
                        if (!present) lost.Add($"quest {quest.Name}: {row.GetRawText()}");
                    }
                Assert.True(lost.Count == 0,
                    "Content rows a played quest was played with are gone. Put them back; if the quest was replayed "
                    + "in the client without them, regenerate the lock with `python JondoPlayRoot/kit/quest_rows.py lock`:\n"
                    + string.Join("\n", lost.Take(40)) + (lost.Count > 40 ? $"\n... and {lost.Count - 40} more" : ""));
            }
            finally
            {
                foreach (var d in docs.Values) d?.Dispose();
            }
        }
    }
}
