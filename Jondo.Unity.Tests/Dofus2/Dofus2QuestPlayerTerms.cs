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
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What a criterion asks for, brought about one term at a time.</summary>
internal sealed partial class Dofus2QuestPlayer
{
    public async Task<bool> PrepareAsync(int quest)
    {
        Player.Progress.Kamas = 100_000_000;
        Player.Character.Level = 200;
        string criterion = Dofus2QuestContent.StartOf(quest);
        foreach (var way in Ways(criterion))
        {
            Player.Character.Level = 200;
            foreach (var term in way) await MeetAsync(term);
            if (Dofus2Quests.CanStart(Player, quest)) return true;
        }
        Trouble = $"its condition {criterion} cannot be met";
        return false;
    }

    /// <summary>The alternatives of a condition, each as the terms that must hold together.</summary>
    private static List<List<Match>> Ways(string criterion)
    {
        int at = 0;
        List<List<Match>> Any()
        {
            var ways = All();
            while (at < criterion.Length && criterion[at] == '|') { at++; ways = [.. ways, .. All()]; }
            return ways;
        }
        List<List<Match>> All()
        {
            var ways = One();
            while (at < criterion.Length && criterion[at] == '&')
            {
                at++;
                var more = One();
                ways = ways.SelectMany(w => more.Select(m => w.Concat(m).ToList())).Take(64).ToList();
            }
            return ways;
        }
        List<List<Match>> One()
        {
            if (criterion[at] == '(')
            {
                at++;
                var inside = Any();
                at++;
                return inside;
            }
            var term = Term.Match(criterion, at);
            if (!term.Success || term.Index != at) throw new FormatException($"{criterion} at {at}");
            at = term.Index + term.Length;
            while (at < criterion.Length && criterion[at] is not ('&' or '|' or ')')) at++;
            return [[term]];
        }
        return criterion.Length == 0 ? [[]] : Any();
    }

    internal async Task MeetAsync(string criterion)
    {
        if (Dofus2QuestContent.Holds(Player, criterion)) return;
        foreach (var term in Ways(criterion)[0]) await MeetAsync(term);
    }

    private async Task MeetAsync(Match term)
    {
        int key = int.Parse(term.Groups[3].Value), more = term.Groups[4].Success ? int.Parse(term.Groups[4].Value) : 0;
        switch (term.Groups[1].Value + term.Groups[2].Value)
        {
            case "PL>": Player.Character.Level = Math.Max(Player.Level, key + 1); break;
            case "PL<": Player.Character.Level = Math.Min(Player.Level, key - 1); break;
            case "Pm=": Player.MapId = key; break;
            case "PZ=": break;
            case "PG=": Player.Character.Breed = key; break;
            case "Xf>": Dofus2Social.Friends.Add(Player.Connection.AccountId, long.MaxValue, Contacts.Contact); break;
            case "Qf=": await DoneAsync(key); break;
            case "Qo=": await WaitForAsync(key); break;
            case "Qa=": await BeginAsync(key); break;
            case "Xd=": await PassAsync(key); break;
            case "POE":
                if (Player.Inventory.All(i => i.Gid != key)) await Dofus2Inventory.GiveAsync(Player, key, 1);
                Player.Inventory.First(i => i.Gid == key).Position = Enumerable.Range(0, 60).First(slot => Player.Inventory.All(i => i.Position != slot));
                break;
            case "PO=": await Dofus2Inventory.GiveAsync(Player, key, Math.Max(1, more)); break;
            case "PO>": await Dofus2Inventory.GiveAsync(Player, key, more + 1); break;
            case "Ps=": Dofus2Alignment.Oaths.Set(Player.Character.Id, key + Alignments.Neutral, 0); break;
            case "Pa>":
                // The city's own quests give it; they have their own tests.
                foreach (int quest in Alignments.Index().Levels.Keys.Where(q => Alignments.Index().SideOf(q) == Dofus2Alignment.SideOf(Player)))
                    Dofus2Quests.Finish(Player.Character.Id, quest);
                break;
            case "PJ>":
                if (Dofus2Jobs.LevelOf(Player, key) == 0) await Dofus2Jobs.LearnAsync(Player, key);
                await Dofus2Jobs.GainAsync(Player, key, Dofus2JobData.FloorOf(Math.Min(more + 1, Dofus2JobData.MaxLevel)));
                break;
        }
    }

    /// <summary>A quest done, and those it asked for before it.</summary>
    private async Task DoneAsync(int quest)
    {
        if (Dofus2Quests.IsFinished(Player, quest)) return;
        if (!Dofus2QuestContent.Quests.Contains(quest) && !_lines.Any(l => Begins(l, quest))) Unready.Add(quest);
        Dofus2Quests.Finish(Player.Character.Id, quest);
        if (Ways(Dofus2QuestContent.StartOf(quest)).FirstOrDefault() is not { } way) return;
        foreach (var term in way.Where(t => t.Groups[1].Value + t.Groups[2].Value == "Qf=")) await MeetAsync(term);
    }

    private async Task BeginAsync(int quest)
    {
        await DoneAsync(quest);
        await Dofus2Quests.StartAsync(Player, quest, again: true);
    }

    private async Task WaitForAsync(int objective)
    {
        int quest = Dofus2Quests.QuestOfObjective(objective);
        await BeginAsync(quest);
        foreach (var (step, objectives) in Dofus2Quests.StepsOf(quest))
        {
            if (objectives.Contains(objective)) return;
            await Dofus2Quests.CompleteThroughAsync(Player, quest, step);
        }
    }

    /// <summary>An objective done, and those before it.</summary>
    private async Task PassAsync(int objective)
    {
        int quest = Dofus2Quests.QuestOfObjective(objective);
        if (quest == 0 || Dofus2Quests.Behind(Player, objective)) return;
        if (!Dofus2Quests.Awaits(Player, quest, objective)) await WaitForAsync(objective);
        await Dofus2Quests.ValidateObjectiveAsync(Player, quest, objective);
    }

    /// <summary>The other quests, and the objectives of them, that a line or a closer of this one asks for.</summary>
    private async Task<bool> OthersAsync(int quest)
    {
        bool moved = false;
        var asked = _lines.Where(l => l.Do.Any(a => a.StartsWith($"quest.objective:{quest}:"))).Select(l => l.Criterion)
            .Concat(Dofus2QuestContent.Closers.Where(c => c.Quest == quest && Dofus2Quests.Awaits(Player, quest, c.Objective)).Select(c => c.Criterion));
        foreach (string criterion in asked.Where(c => c.Length > 0 && !Dofus2QuestContent.Holds(Player, c)).ToList())
            foreach (var term in Ways(criterion)[0])
                switch (term.Groups[1].Value + term.Groups[2].Value)
                {
                    case "POE":
                    case "Qf=" when int.Parse(term.Groups[3].Value) != quest:
                    case "Qo=" or "Xd=" when Dofus2Quests.QuestOfObjective(int.Parse(term.Groups[3].Value)) != quest:
                        if (Dofus2QuestContent.Holds(Player, term.Value)) break;
                        await MeetAsync(term);
                        moved |= Dofus2QuestContent.Holds(Player, term.Value);
                        break;
                }
        return moved;
    }
}
