using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jondo.Dofus2.Data;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Everything content/dofus2/quests names against the 2.07 client's data. Without the client it checks nothing.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2QuestContentTests
{
    private static readonly Regex Condition = new(@"^[()]*(?<op>[A-Z][A-Za-z])(?<cmp>[=!<>E])(?<key>-?\d+)(,-?\d+)*[()]*$");

    private readonly List<string> _wrong = [];
    private readonly Dictionary<string, HashSet<int>> _known = [];

    private static JsonElement Json(string file) => JsonDocument.Parse(File.ReadAllText(file)).RootElement;

    private static List<int> Ints(object? list) => (list as IList)?.Cast<object>().Select(Convert.ToInt32).ToList() ?? [];

    private static HashSet<int> Firsts(object? list) => ((list as IList)?.Cast<IList>() ?? []).Select(e => Convert.ToInt32(e[0])).ToHashSet();

    private static IEnumerable<JsonElement> List(JsonElement e, string name) => e.TryGetProperty(name, out var list) ? list.EnumerateArray() : [];

    private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetInt32() : 0;

    private void Check(string kind, int id, string where)
    {
        if (!_known[kind].Contains(id)) _wrong.Add($"{where}: {kind} {id}");
    }

    private void CheckMap(long map, string where)
    {
        if (!Dofus2Maps.Exists(map)) _wrong.Add($"{where}: map {map}");
    }

    private void CheckCriterion(JsonElement e, string where)
    {
        if (!e.TryGetProperty("criterion", out var criterion) || criterion.GetString() is not { Length: > 0 } text) return;
        if (text.Count(c => c == '(') != text.Count(c => c == ')')) _wrong.Add($"{where}: brackets of {text}");
        foreach (var term in text.Split('&', '|'))
        {
            if (Condition.Match(term) is not { Success: true } match) { _wrong.Add($"{where}: condition {term}"); continue; }
            int key = int.Parse(match.Groups["key"].Value);
            switch (match.Groups["op"].Value)
            {
                case "Qa" or "Qf" or "Xc": Check("quest", key, where); break;
                case "Qo" or "Xd": Check("objective", key, where); break;
                case "Xs": Check("step", key, where); break;
                case "PO": Check("item", key, where); break;
                case "Pm": CheckMap(key, where); break;
            }
        }
    }

    private void CheckAction(string action, string where)
    {
        var parts = action.Split(':');
        int Arg(int i) => int.Parse(parts[i]);
        void OfQuest()
        {
            Check("quest", Arg(1), where);
            if (Dofus2Quests.QuestOfObjective(Arg(2)) != Arg(1)) _wrong.Add($"{where}: {action} is of another quest");
        }
        switch (parts[0])
        {
            case "quest.begin": foreach (var quest in parts[1].Split(',')) Check("quest", int.Parse(quest), where); break;
            case "quest.objective" or "quest.hand": OfQuest(); break;
            case "quest.drop":
                Check("quest", Arg(1), where);
                foreach (var lent in parts.Skip(2).SelectMany(p => p.Split(','))) Check("item", int.Parse(lent), where);
                break;
            case "quest.fight": if (!Dofus2QuestContent.Fights.ContainsKey(parts[1])) _wrong.Add($"{where}: {action}"); break;
            case "item.take" or "item.give": Check("item", Arg(1), where); break;
            case "map.go": CheckMap(long.Parse(parts[1]), where); break;
            case "spell.learn": Check("spell", Arg(1), where); break;
            case "kamas" or "mark": Arg(1); break;
            default: _wrong.Add($"{where}: unknown action {action}"); break;
        }
    }

    [Fact]
    public void The_quests_name_only_what_the_client_has()
    {
        if (Dofus2Maps.FindClient() is not { } client || !Dofus2QuestPlayer.Ready()) return;
        List<Dictionary<string, object?>> All(string file) => D2oFile.Open(Path.Combine(client, "data", "common", file)).ReadAll()
            .Select(o => o.ToDictionary(p => p.Key, p => (object?)p.Value)).ToList();
        HashSet<int> Ids(string file) => All(file).Select(o => Convert.ToInt32(o["id"])).ToHashSet();
        var npcs = All("Npcs.d2o").ToDictionary(n => Convert.ToInt32(n["id"]));
        _known["quest"] = Ids("Quests.d2o");
        _known["step"] = Ids("QuestSteps.d2o");
        _known["objective"] = Ids("QuestObjectives.d2o");
        _known["item"] = Ids("Items.d2o");
        _known["monster"] = Ids("Monsters.d2o");
        _known["spell"] = Ids("Spells.d2o");
        _known["npc"] = [.. npcs.Keys];

        string folder = Paths.ContentFile("dofus2/quests");
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "dialogs"), "*.json"))
        {
            string name = Path.GetFileName(file);
            var root = Json(file);
            if (!npcs.TryGetValue(root.GetProperty("npc").GetInt32(), out var npc)) { _wrong.Add($"{name}: no such NPC"); continue; }
            if (string.IsNullOrWhiteSpace(root.GetProperty("why").GetString())) _wrong.Add($"{name}: no why");
            var messages = Firsts(npc["dialogMessages"]);
            var replies = Firsts(npc["dialogReplies"]);
            foreach (var opening in root.GetProperty("start").EnumerateArray())
            {
                CheckCriterion(opening, name);
                if (!messages.Contains(Int(opening, "message"))) _wrong.Add($"{name}: opening {Int(opening, "message")}");
            }
            foreach (var message in root.GetProperty("messages").EnumerateObject())
            {
                if (!messages.Contains(int.Parse(message.Name))) _wrong.Add($"{name}: message {message.Name}");
                foreach (var reply in message.Value.EnumerateArray())
                {
                    string where = $"{name} {message.Name}/{Int(reply, "reply")}";
                    if (!replies.Contains(Int(reply, "reply"))) _wrong.Add($"{where}: no such reply");
                    if (Int(reply, "next") is > 0 and var next && !messages.Contains(next)) _wrong.Add($"{where}: next {next}");
                    CheckCriterion(reply, where);
                    foreach (var action in List(reply, "do")) CheckAction(action.GetString()!, where);
                }
            }
        }

        var objectives = Json(Path.Combine(folder, "objectives.json"));
        foreach (var closer in objectives.GetProperty("closers").EnumerateArray())
        {
            string where = $"closer {Int(closer, "objective")}";
            if (Int(closer, "objective") == 0) { if (Int(closer, "starts") != Int(closer, "quest")) _wrong.Add($"{where}: neither starts nor closes"); }
            else if (Dofus2Quests.QuestOfObjective(Int(closer, "objective")) != Int(closer, "quest")) _wrong.Add($"{where}: of another quest");
            if (Int(closer, "item") is > 0 and var used) Check("item", used, where);
            foreach (int quest in List(closer, "quests").Select(q => q.GetInt32()).Append(Int(closer, "starts")).Where(q => q > 0 && Dofus2Quests.StepsOf(q).Count() == 0))
                _wrong.Add($"{where}: quest {quest}");
            foreach (var foe in List(closer, "fight")) Check("monster", foe[0].GetInt32(), where);
            CheckCriterion(closer, where);
            if (Int(closer, "npc") is > 0 and var npc) Check("npc", npc, where);
            foreach (var pair in List(closer, "need").Concat(List(closer, "take")).Concat(List(closer, "give"))) Check("item", pair[0].GetInt32(), where);
            foreach (var monster in List(closer, "monsters")) Check("monster", monster.GetInt32(), where);
            if (closer.TryGetProperty("souls", out var soul)) Check("monster", soul[0].GetInt32(), where);
            foreach (var map in List(closer, "maps")) CheckMap(map.GetInt64(), where);
            foreach (var element in List(closer, "elements")) CheckMap(element[0].GetInt64(), where);
        }
        foreach (var loot in objectives.GetProperty("loot").EnumerateArray())
        {
            string where = $"loot {Int(loot, "item")}";
            Check("item", Int(loot, "item"), where);
            CheckCriterion(loot, where);
            foreach (var monster in List(loot, "monsters")) Check("monster", monster.GetInt32(), where);
        }
        foreach (var fight in Json(Path.Combine(folder, "fights.json")).GetProperty("fights").EnumerateObject())
        {
            CheckCriterion(fight.Value, $"fight {fight.Name}");
            foreach (var monster in List(fight.Value, "monsters")) Check("monster", monster[0].GetInt32(), $"fight {fight.Name}");
            foreach (var ally in List(fight.Value, "allies")) Check("monster", ally[0].GetInt32(), $"fight {fight.Name}");
            foreach (var given in List(fight.Value, "give")) Check("item", given[0].GetInt32(), $"fight {fight.Name}");
        }
        foreach (var spawn in Json(Path.Combine(folder, "npcs.json")).GetProperty("spawns").EnumerateArray())
        {
            string where = $"place of {Int(spawn, "npc")}";
            Check("npc", Int(spawn, "npc"), where);
            CheckMap(spawn.GetProperty("map").GetInt64(), where);
            CheckCriterion(spawn, where);
            if (!Dofus2Maps.IsWalkable(spawn.GetProperty("map").GetInt64(), Int(spawn, "cell"))) _wrong.Add($"{where}: cell {Int(spawn, "cell")}");
        }
        Assert.True(_wrong.Count == 0, $"{_wrong.Count} wrong: {string.Join(" | ", _wrong.Take(12))}");
    }
}
