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

/// <summary>The conversations: which replies lead to a line, and which to try first.</summary>
internal sealed partial class Dofus2QuestPlayer
{
    /// <summary>The NPCs whose lines speak of the quest, until one moves it.</summary>
    private async Task<bool> TalkAsync(int quest)
    {
        foreach (int npc in _lines.Where(l => l.Quests.Contains(quest)).Select(l => l.Npc).Distinct())
            foreach (long map in _places[npc])
            {
                Player.MapId = map;
                if (Dofus2Npcs.OnScreen(Player).FirstOrDefault(n => n.NpcId == npc) is not { } there) continue;
                string before = State(quest);
                if (await ExploreAsync(there, quest, () => State(quest) != before))
                {
                    _trail.Add("moved");
                    return true;
                }
            }
        return false;
    }

    /// <summary>Tries the NPC's replies, those that speak of the quest first, talking to it again until none is left to try.</summary>
    private async Task<bool> ExploreAsync(Dofus2Npcs.Npc npc, int quest, Func<bool> moved)
    {
        var tried = new HashSet<(int Message, int Reply)>();
        long map = Player.MapId;
        string started = Progress(quest);
        for (int talk = 0; talk < 40; talk++)
        {
            Player.MapId = map;
            int before = tried.Count;
            await Dofus2Npcs.ActAsync(Player, npc.ActorId, 3);
            for (int depth = 0; depth < 40 && Player.Dialog != 0; depth++)
            {
                var asked = (await seat.HeardAsync()).OfType<NpcDialogQuestionMessage>().LastOrDefault();
                if (asked is null || Progress(quest) != started) break;
                int message = (int)asked.MessageIdValue;
                var lines = asked.VisibleReplies.Select(r => (Reply: (int)r, Line: _linesOf[npc.NpcId].FirstOrDefault(l => l.Reply == (int)r && l.Message == message && Dofus2QuestContent.Holds(Player, l.Criterion))
                        ?? _linesOf[npc.NpcId].FirstOrDefault(l => l.Reply == (int)r)))
                    .Where(r => r.Line is null || r.Line.Next != 0 || !r.Line.Do.Any(a => a.StartsWith("quest.begin") && !a.Split(':')[1].Split(',').Contains(quest.ToString()))).ToList();
                if (lines.Count == 0) break;
                var (reply, line) = lines.OrderBy(r => Rank(npc.NpcId, message, r.Reply, r.Line, quest, tried)).First();
                tried.Add((message, reply));
                await Dofus2Npcs.ReplyAsync(Player, reply);
                _trail.Add($"{npc.NpcId}:{message}:{reply}");
                if (line?.Do.FirstOrDefault(a => a.StartsWith("quest.fight:")) is { } fights) await FightAsync(fights.Split(':')[1]);
            }
            await LeaveAsync();
            if (moved()) return true;
            if (tried.Count == before) return false;
        }
        return false;
    }

    /// <summary>The replies of the quest come first, then the way to them, then those not tried yet and the way to them.</summary>
    private int Rank(int npc, int message, int reply, Line? line, int quest, HashSet<(int Message, int Reply)> tried)
    {
        bool isNew = !tried.Contains((message, reply));
        if (isNew && line is not null && line.Quests.Contains(quest)) return line.Do.Any(a => a.StartsWith("quest.fight:")) ? -1 : 0;
        var ahead = new List<Line>();
        var seen = new HashSet<int> { message };
        var open = new Queue<int>([line?.Next ?? 0]);
        while (open.TryDequeue(out int next))
            if (next != 0 && seen.Add(next))
                foreach (var after in _linesOf[npc].Where(l => l.Reply != 0 && l.Message == next && Dofus2QuestContent.Holds(Player, l.Criterion)))
                {
                    ahead.Add(after);
                    open.Enqueue(after.Next);
                }
        bool Untried(Line l) => !tried.Contains((l.Message, l.Reply));
        return ahead.Any(l => Untried(l) && l.Quests.Contains(quest)) ? 1 : isNew ? 2 : ahead.Any(Untried) ? 3 : 4;
    }

    private static bool Begins(Line line, int quest) =>
        line.Do.Any(a => a.Split(':') is ["quest.begin" or "quest.start", var ids] && ids.Split(',').Contains(quest.ToString()));

    /// <summary>The replies that lead from an opening of the NPC to that one, itself included.</summary>
    private static List<Line> PathTo(Line end) => PathTo(end, false) ?? PathTo(end, true) ?? [end];

    /// <summary>First without going through the talk of another quest under way.</summary>
    private static List<Line>? PathTo(Line end, bool busy)
    {
        bool Free(Line l) => busy || !Regex.IsMatch(l.Criterion, "Qo=|Xs=|Qa=");
        var from = new Dictionary<Line, Line?> { [end] = null };
        var open = new Queue<Line>([end]);
        Line? first = null;
        while (open.TryDequeue(out var line))
        {
            if (_linesOf[end.Npc].Any(l => l.Reply == 0 && l.Message == line.Message && (l.Offer || l.Criterion.Length == 0 || l.Criterion.StartsWith("Xc="))))
            {
                first = line;
                break;
            }
            foreach (var before in _linesOf[end.Npc].Where(l => l.Reply != 0 && l.Next == line.Message && Free(l) && !from.ContainsKey(l)).ToList())
            {
                from[before] = line;
                open.Enqueue(before);
            }
        }
        if (first is null) return null;
        var path = new List<Line>();
        for (var line = first; line is not null; line = from[line]) path.Add(line);
        return path;
    }

    private async Task<int> GreetedAsync(Dofus2Npcs.Npc giver)
    {
        await Dofus2Npcs.ActAsync(Player, giver.ActorId, 3);
        int says = Player.DialogMessage;
        await LeaveAsync();
        return says;
    }
}
