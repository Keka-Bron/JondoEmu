using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    private readonly ConcurrentQueue<(int Dialog, bool Open)> _dialogs = new();
    private readonly HashSet<int> _said = [];
    private readonly Dictionary<int, long> _retry = [];
    private long _nextGoal;
    private (Place Place, int Goals) _lastStep;
    private int _stuck;

    private async Task<TimeSpan?> ApproachAsync(BotGround ground, Place here, Place there, int reach)
    {
        if (ground.Towards(here, there, reach) is not { } path)
            return null;
        return await WalkAsync(path) + SimulatedPlayers.Some(all.Pace.Thinking);
    }

    private async Task<TimeSpan?> TalkAsync(BotGround ground, Place here, int kind, long action = 0)
    {
        if (all.Residents.Find(here.World, kind) is not { } npc)
            return null;
        Place at = here with { X = npc.Person.X, Y = npc.Person.Y };
        if (BotGround.Far(here, at) > 6)
            return await ApproachAsync(ground, here, at, 4);
        await SayAsync("NpcActionRequest", new WireWriter().Long(npc.Id).Long(action));
        return SimulatedPlayers.Some(all.Pace.Resting);
    }

    private async Task<TimeSpan?> AdventureAsync(BotGround ground)
    {
        if (_me.Changes || !_me.InWorld || all.Residents.IsPlaying(_me))
            return TimeSpan.FromSeconds(1);
        if (_dialogs.TryDequeue(out var line))
        {
            if (line.Open)
                _said.Clear();
            if (line.Dialog != 0 && _said.Count < 16 && all.Residents.Reply(_me, line.Dialog, _said) is > 0 and var answer)
            {
                _said.Add(answer);
                await PauseAsync(all.Pace.Thinking);
                await SayAsync("DialogReplyRequest", new WireWriter().Int(line.Dialog).Int(answer));
            }
            return SimulatedPlayers.Some(all.Pace.Thinking);
        }
        if (!IsTime(_nextGoal))
            return null;
        Place here = _me.Character!.Place;
        QuestLog journal = all.Quests.LogOf(_me.Character.Id);
        var step = (here, journal.Goals.Count);
        _stuck = _lastStep == step ? _stuck + 1 : 0;
        _lastStep = step;
        if (_stuck >= 4)
        {
            _stuck = 0;
            _nextGoal = In(TimeSpan.FromSeconds(20));
            return null;
        }

        bool Done(int goal) => journal.Goals.Contains(goal);
        // The island's doors and dialogue actions aren't recorded in the goal coordinates.
        switch (here.World)
        {
            case 1385 when journal.Started.ContainsKey(5161) || journal.Finished.ContainsKey(5161):
                return await ApproachAsync(ground, here, here with { X = 3, Y = -19 }, 3);
            // Hooly stands on a separate plateau. Only visit from the upper path.
            case 1385 when here.Altitude >= 17 && !Done(10612):
                return await TalkAsync(ground, here, 5461, 1243);
            case 1385 when !Done(10613):
                return await TalkAsync(ground, here, 5459, 1244);
            case 1385 when !journal.Finished.ContainsKey(5143):
                return await ThroughAsync(ground, here, 1388);
            case 1388 when !journal.Finished.ContainsKey(5143):
                return await TalkAsync(ground, here, 5460, journal.Started.ContainsKey(5143) ? 1389 : 1390);
            case 1388:
                return await ThroughAsync(ground, here, 1385);
            case 1385 when !Done(10615):
                return await TalkAsync(ground, here, 5467);
            case 1385 when Level >= 6:
                return await ThroughAsync(ground, here, 1387);
            case 1387:
                return await TalkAsync(ground, here, 5458, 1238);
            case 895 when !Done(11508):
                return await TalkAsync(ground, here, 3257);
            case 527 when journal.Started.ContainsKey(5568) && !Done(11510):
                return await TalkAsync(ground, here, 4688);
            case 895:
                return await ApproachAsync(ground, here, here with { X = 0, Y = here.Y == 1 ? -2 : 1 }, 0);
        }

        if (all.Quests.Book is { } book && all.Quests.QuestionsOf(_me) is { } questions)
            foreach (int id in journal.Started.Keys.Except(journal.Finished.Keys))
            {
                if (!book.Quests.TryGetValue(id, out Quest? quest) || quest.Kind == 0)
                    continue;
                foreach (QuestGoal goal in quest.Goals)
                {
                    if (Done(goal.Id) || !IsTime(_retry.GetValueOrDefault(goal.Id))
                        || !book.Content.Goals.TryGetValue(goal.Id, out var how) || !questions.Holds(goal.Before))
                        continue;
                    foreach (int kind in how.Talk)
                        if (await TalkAsync(ground, here, kind) is { } talk)
                            return talk;
                    if (how.Reach > 0)
                        foreach (var at in goal.Places.Where(place => place.World == here.World))
                            if (await ApproachAsync(ground, here, here with { X = at.X, Y = at.Y }, how.Reach) is { } walk)
                                return walk;
                    if (how.Kill.Count > 0 && ground.Prey(here, Level, Health, how.Kill) is { } group && ground.WayTo(group, here) is { } path)
                    {
                        _prey = group;
                        return await WalkAsync(path) + SimulatedPlayers.Some(all.Pace.Thinking);
                    }
                    _retry[goal.Id] = In(TimeSpan.FromMinutes(1));
                }
            }
        _nextGoal = In(TimeSpan.FromSeconds(30));
        return null;
    }
}
