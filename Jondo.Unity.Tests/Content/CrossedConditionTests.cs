using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// A row that wants «from step 8767 on» is easily written «Qo&gt;8766», and when 8767 is the first
    /// step of its quest, 8766 belongs to another one: whoever has not done that other quest never
    /// meets the condition. The same at the far end, where «Qo&lt;8975» hides the NPC from whoever has
    /// already done the quest that comes next in the numbering. Neither shows to a character who has
    /// done everything, or nothing.
    /// </summary>
    public sealed class CrossedConditionTests
    {
        private static readonly Regex Bound = new(@"Qo([<>])(\d+)");
        private static readonly Regex Named = new(@"Q[af][=!](\d+)");

        [Fact]
        public void No_condition_stops_at_a_step_of_another_quest()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            using var book = JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
            var owner = new Dictionary<int, int>();
            var starts = new Dictionary<int, string>();
            var steps = book.RootElement.GetProperty("steps");
            foreach (var quest in book.RootElement.GetProperty("quests").EnumerateObject())
            {
                int id = int.Parse(quest.Name);
                starts[id] = quest.Value.TryGetProperty("criterion", out var criterion) ? criterion.GetString() ?? "" : "";
                foreach (var step in quest.Value.GetProperty("steps").EnumerateArray())
                {
                    string key = step.ValueKind == JsonValueKind.Object ? step.GetProperty("id").ToString() : step.ToString();
                    if (!steps.TryGetProperty(key, out var one)) continue;
                    foreach (var objective in one.GetProperty("objectives").EnumerateArray())
                        owner[objective.ValueKind == JsonValueKind.Object ? objective.GetProperty("id").GetInt32() : objective.GetInt32()] = id;
                }
            }

            var wrong = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in new[] { "npcs/dialogues.json", "npcs/spawns.json", "npcs/official.json", "fights/npc_fights.json", "quests/objectives.json" })
            {
                using var rows = JsonDocument.Parse(File.ReadAllText(Path.Combine(Paths.ContentDir, path)));
                Look(rows.RootElement, path, 0);
            }
            Assert.True(wrong.Count == 0, "conditions that stop at a step of another quest, or of none:\n" + string.Join("\n", wrong));

            void Look(JsonElement node, string where, int quest)
            {
                if (node.ValueKind == JsonValueKind.Array) { foreach (var one in node.EnumerateArray()) Look(one, where, quest); return; }
                if (node.ValueKind != JsonValueKind.Object) return;
                if (node.TryGetProperty("quest", out var about) && about.ValueKind == JsonValueKind.Number) quest = about.GetInt32();
                foreach (string name in new[] { "npc", "map", "message", "reply", "objective" })
                    if (node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number) where += $" {name} {value}";
                foreach (var one in node.EnumerateObject())
                {
                    if (one.Name != "criterion" || one.Value.ValueKind != JsonValueKind.String) { Look(one.Value, where, quest); continue; }
                    string text = one.Value.GetString()!;
                    var named = Named.Matches(text).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
                    if (quest != 0) named.Add(quest);
                    foreach (Match bound in Bound.Matches(text))
                    {
                        int step = int.Parse(bound.Groups[2].Value);
                        int its = owner.GetValueOrDefault(step);
                        if (its != 0 && named.Contains(its)) continue;
                        // A row about quests this world has not got (the Source's, client 3.8, on the 3.6
                        // base) is checked by the world that has them, where its steps have an owner.
                        if (its == 0 && named.Count > 0 && named.All(q => !starts.ContainsKey(q))) continue;
                        // Right beside a step of the quest the row is about, so that one was meant.
                        int meant = new[] { step - 1, step + 1 }.Select(id => owner.GetValueOrDefault(id)).FirstOrDefault(q => q != 0 && named.Contains(q));
                        if (its != 0 && (meant == 0 || Needs(meant, its, new()) || Needs(its, meant, new()))) continue;
                        if (Named.IsMatch(text) && named.All(q => text.Contains("Qa!" + q) && text.Contains("Qf!" + q))) continue;   // «this one done, that one not begun»
                        wrong.Add($"{where}: {text} ({bound.Value} is of {(its == 0 ? "no quest" : "quest " + its)})");
                    }
                }
            }

            bool Needs(int quest, int other, HashSet<int> seen)
                => seen.Add(quest) && Regex.Matches(starts.GetValueOrDefault(quest, ""), @"(Q[fao])[=>](\d+)")
                    .Select(m => m.Groups[1].Value == "Qo" ? owner.GetValueOrDefault(int.Parse(m.Groups[2].Value)) : int.Parse(m.Groups[2].Value))
                    .Any(before => before == other || (before != 0 && Needs(before, other, seen)));
        }
    }
}
