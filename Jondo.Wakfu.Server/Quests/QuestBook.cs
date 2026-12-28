using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Every quest of the client with what fulfils it, ready to look up from whatever happens.</summary>
public sealed class QuestBook
{
    public QuestBook(IReadOnlyDictionary<int, Quest> quests, IReadOnlyDictionary<string, int> variables, QuestContent content, IEnumerable<int>? givenByPeople = null)
    {
        (Quests, Variables, Content) = (quests, variables, content);
        OfGoal = quests.Values.SelectMany(quest => quest.Goals.Select(goal => (goal.Id, quest))).DistinctBy(each => each.Id).ToDictionary(each => each.Id, each => each.quest);
        Goals = quests.Values.SelectMany(quest => quest.Goals).DistinctBy(goal => goal.Id).ToDictionary(goal => goal.Id);
        ByTalk = Look(goal => goal.Talk);
        ByKill = Look(goal => goal.Kill);
        ByUse = content.Goals.SelectMany(goal => goal.Value.Use.Select(element => (element, goal: goal.Key))).ToLookup(each => each.element, each => each.goal);
        ByCollect = Look(goal => goal.Collect);
        ByGather = Look(goal => goal.Gather);
        ByPlant = Look(goal => goal.Plant);
        ByMake = Look(goal => goal.Make);
        ByChallenge = Look(goal => goal.Challenge);
        ByMerge = Look(goal => goal.Merge);
        ByEmote = Look(goal => goal.Emote);
        ByDungeon = Look(goal => goal.Dungeon != 0 ? [goal.Dungeon] : []);
        ByQuest = Look(goal => goal.Quest != 0 ? [goal.Quest] : goal.AnyQuest);
        ByWorld = Goals.Values.Where(goal => content.Goals.GetValueOrDefault(goal.Id)?.Reach > 0)
            .SelectMany(goal => goal.Places.Where(place => content.Goals[goal.Id].World == 0 || content.Goals[goal.Id].World == place.World).Select(place => (place.World, goal.Id))).Distinct().ToLookup(each => each.World, each => each.Id);
        ByArriving = content.Goals.Where(goal => goal.Value.World != 0 && goal.Value.Reach == 0 && Goals.ContainsKey(goal.Key)).ToLookup(goal => goal.Value.World, goal => goal.Key);
        ByLeaving = [.. content.Goals.Where(goal => goal.Value.Leave && Goals.GetValueOrDefault(goal.Key)?.Places.Count > 0).Select(goal => goal.Key)];
        ByLevel = [.. content.Goals.Where(goal => goal.Value.Level > 0 && Goals.ContainsKey(goal.Key)).Select(goal => goal.Key)];
        ByCount = Goals.Values.SelectMany(goal => goal.Names.Select(name => (name, goal.Id))).ToLookup(each => each.name, each => each.Id);
        Counted = [.. Goals.Values.Where(goal => goal.Counts.Count > 0).Select(goal => goal.Id)];
        HashSet<int> given = [.. content.Starts.Values, .. givenByPeople ?? []];
        // Ranked contracts are accepted at a board, never by entering an objective's area.
        var contracts = quests.Values.Where(q => q.ContractRank > 0).ToLookup(q => q.Category);
        foreach (var board in contracts)
            foreach (var contract in board)
            {
                given.Add(contract.Id);
                _requirements[contract.Id] = [.. board.Where(q => q.ContractRank < contract.ContractRank).Select(q => q.Id)];
            }
        After = quests.Values.Where(quest => !quest.StartsActive && !given.Contains(quest.Id))
            .SelectMany(quest => Named(quest.When).Select(before => (before, quest.Id)))
            .Concat(quests.ContainsKey(5569) ? [(before: 5568, Id: 5569)] : Array.Empty<(int before, int Id)>())
            .Distinct().ToLookup(each => each.before, each => each.Id);
        Around = quests.Values.Where(quest => !quest.StartsActive && quest.Kind is Quest.Main or Quest.Secondary && !given.Contains(quest.Id))
            .Select(quest => (Quest: quest, First: quest.Goals.FirstOrDefault(goal => goal.Places.Count > 0))).Where(each => each.First is not null)
            .Select(each => (each.Quest, each.First!.Places[0])).ToLookup(each => each.Item2.World);
    }

    /// <summary>The quests that nobody gives, by the world where they begin: they do when somebody comes to where their first goal is.</summary>
    public ILookup<long, (Quest Quest, (int X, int Y, int Altitude, long World) Place)> Around { get; }

    public IReadOnlyDictionary<int, Quest> Quests { get; }
    public IReadOnlyDictionary<string, int> Variables { get; }
    public QuestContent Content { get; }
    public IReadOnlyDictionary<int, QuestGoal> Goals { get; }
    public IReadOnlyDictionary<int, Quest> OfGoal { get; }

    /// <summary>The goals there may be news of when somebody is talked to, beaten, a quest is finished, a world is walked, a level reached.</summary>
    public ILookup<int, int> ByTalk { get; }
    public ILookup<int, int> ByKill { get; }
    public ILookup<int, int> ByDungeon { get; }
    public ILookup<long, int> ByUse { get; }
    public ILookup<int, int> ByCollect { get; }
    public ILookup<int, int> ByGather { get; }
    public ILookup<int, int> ByPlant { get; }
    public ILookup<int, int> ByMake { get; }
    public ILookup<int, int> ByChallenge { get; }
    public ILookup<int, int> ByMerge { get; }
    public ILookup<int, int> ByEmote { get; }
    public ILookup<int, int> ByQuest { get; }
    public ILookup<long, int> ByWorld { get; }
    public IReadOnlyList<int> ByLevel { get; }
    public ILookup<long, int> ByArriving { get; }
    public IReadOnlyList<int> ByLeaving { get; }

    /// <summary>The goals that look at each count.</summary>
    public ILookup<string, int> ByCount { get; }

    /// <summary>The goals that are a matter of variables.</summary>
    public IReadOnlyList<int> Counted { get; }

    // The port introduction and the tour have no prerequisite in the client's start field.
    private readonly Dictionary<int, int[]> _requirements = new() { [1676] = [2170], [5569] = [5568] };

    public bool Unlocked(int id, QuestLog log) =>
        !_requirements.TryGetValue(id, out var previous) || previous.All(log.Finished.ContainsKey);

    /// <summary>The quests that nobody gives and that ask for having finished another: they come by themselves after it.</summary>
    public ILookup<int, int> After { get; }

    private ILookup<int, int> Look(Func<GoalContent, IEnumerable<int>> of) =>
        Content.Goals.Where(goal => Goals.ContainsKey(goal.Key)).SelectMany(goal => of(goal.Value).Select(each => (each, goal.Key))).ToLookup(each => each.each, each => each.Key);

    /// <summary>The quests a condition asks to have been finished.</summary>
    private static IEnumerable<int> Named(string when)
    {
        const string asked = "IsAchievementComplete(";
        for (int at = when.IndexOf(asked, StringComparison.Ordinal); at >= 0; at = when.IndexOf(asked, at + 1, StringComparison.Ordinal))
            if (int.TryParse(when.AsSpan(at + asked.Length, Math.Max(0, when.IndexOf(')', at) - at - asked.Length)), out int quest))
                yield return quest;
    }
}
