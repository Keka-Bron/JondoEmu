using System.Globalization;
using System.Text.RegularExpressions;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Every quest of the client with what fulfils it, ready to look up from whatever happens.</summary>
public sealed class QuestBook
{
    /// <summary>The kamas that a quest that can be done again gives for each of the items it asks for, by the best of them, as if it asked for nothing else.</summary>
    internal IReadOnlyDictionary<int, double> PaysForItems()
    {
        Dictionary<int, double> best = [];
        foreach (Quest quest in Quests.Values.Where(quest => quest.Repeats))
            if (quest.Rewards.Where(reward => reward.Kind == QuestReward.Kamas).Sum(reward => (double)reward.Values.FirstOrDefault()) is > 0 and var kamas)
                foreach (var (item, quantity) in quest.Goals.SelectMany(goal => Content.Goals.GetValueOrDefault(goal.Id)?.Items ?? new Dictionary<int, int>()))
                    best[item] = Math.Max(best.GetValueOrDefault(item), kamas / Math.Max(1, quantity));
        return best;
    }

    public QuestBook(IReadOnlyDictionary<int, Quest> quests, IReadOnlyDictionary<string, int> variables, QuestContent content, IEnumerable<int>? givenByPeople = null)
    {
        // Bilbyza's two equivalent invitations require each other in 1.94.3.
        // Keep the level-gated welcome and support journals with the older variant.
        const string cycle = "&& IsAchievementActive(1510)";
        if (quests.TryGetValue(1512, out var invite) && quests.TryGetValue(1510, out var legacy)
            && invite.When.TrimEnd().EndsWith(cycle, StringComparison.Ordinal)
            && legacy.When.TrimEnd().EndsWith("&& IsAchievementActive(1512)", StringComparison.Ordinal))
        {
            quests = new Dictionary<int, Quest>(quests)
            {
                [1512] = invite with { When = invite.When.Replace(cycle, "&& !IsAchievementActive(1510) && !IsAchievementActive(1260)") },
                [1510] = legacy with { When = "GetRealLevel() >= 85 && " + legacy.When.Replace("&& IsAchievementActive(1512)", "&& !IsAchievementActive(1512) && !IsAchievementActive(1260)") }
            };
        }
        (Quests, Variables, Content) = (quests, variables, content);
        OfGoal = quests.Values.SelectMany(quest => quest.Goals.Select(goal => (goal.Id, quest))).DistinctBy(each => each.Id).ToDictionary(each => each.Id, each => each.quest);
        Goals = quests.Values.SelectMany(quest => quest.Goals).DistinctBy(goal => goal.Id).ToDictionary(goal => goal.Id);
        ByTalk = Look(goal => goal.Talk);
        ByKill = Look(goal => goal.Kill);
        ByUse = content.Goals.SelectMany(goal => goal.Value.Use.Select(element => (element, goal: goal.Key))).ToLookup(each => each.element, each => each.goal);
        ByItem = Look(goal => goal.Item);
        ByCollect = Look(goal => goal.Collect);
        ByGather = Look(goal => goal.Gather);
        ByPlant = Look(goal => goal.Plant);
        ByMake = Look(goal => goal.Make);
        ByChallenge = Look(goal => goal.Challenge);
        ByMerge = Look(goal => goal.Merge);
        ByGet = Look(goal => goal.Get);
        ByHold = Look(goal => goal.Hold.Keys);
        ByAct = Look(goal => goal.Act);
        ByEmote = Look(goal => goal.Emote);
        ByDungeon = Look(goal => goal.Dungeon != 0 ? [goal.Dungeon] : []);
        ByQuest = Look(goal => goal.Quest != 0 ? [goal.Quest] : [.. goal.AnyQuest, .. goal.AllQuests]);
        ByWorld = Goals.Values.Where(goal => content.Goals.GetValueOrDefault(goal.Id)?.Reach > 0)
            .SelectMany(goal => goal.Places.Where(place => content.Goals[goal.Id].World == 0 || content.Goals[goal.Id].World == place.World).Select(place => (place.World, goal.Id))).Distinct().ToLookup(each => each.World, each => each.Id);
        ByArriving = content.Goals.Where(goal => goal.Value.World != 0 && goal.Value.Reach == 0 && Goals.ContainsKey(goal.Key)).ToLookup(goal => goal.Value.World, goal => goal.Key);
        ByLeaving = [.. content.Goals.Where(goal => goal.Value.Leave && Goals.GetValueOrDefault(goal.Key)?.Places.Count > 0).Select(goal => goal.Key)];
        ByLevel = [.. content.Goals.Where(goal => goal.Value.Level > 0 && Goals.ContainsKey(goal.Key)).Select(goal => goal.Key)];
        ByCount = Goals.Values.SelectMany(goal => goal.Names.Select(name => (name, goal.Id))).ToLookup(each => each.name, each => each.Id);
        Counted = [.. Goals.Values.Where(goal => goal.Counts.Count > 0).Select(goal => goal.Id)];
        HashSet<int> given = [.. content.Starts.Values, .. givenByPeople ?? []];
        // The contracts are taken at their board, never by walking past what they ask for. Those with a condition come up in the middle of another.
        Quest[] contracts = [.. quests.Values.Where(quest => quest is { ContractRank: > 0, When: "" })];
        given.UnionWith(contracts.Select(quest => quest.Id));
        given.UnionWith(InPlaceOf.Values);               // nobody begins those any more
        foreach (var board in contracts.GroupBy(quest => quest.Category))
            foreach (Quest contract in board)
                _lower[contract.Id] = [.. board.Where(each => each.ContractRank < contract.ContractRank).Select(each => each.Id)];
        _before = content.Follows.Concat(Follows.Where(each => !content.Follows.ContainsKey(each.Key))).ToDictionary();
        After = quests.Values.Where(quest => !quest.StartsActive && !given.Contains(quest.Id))
            .SelectMany(quest => Named(quest.When).Select(before => (before, quest.Id)))
            .Concat(_before.Concat(ComesWith).Where(each => quests.ContainsKey(each.Key)).Select(each => (before: each.Value, Id: each.Key)))
            .Distinct().ToLookup(each => each.before, each => each.Id);
        Quest[] alone = [.. quests.Values.Where(quest => !quest.StartsActive && quest.Kind is Quest.Main or Quest.Secondary && !given.Contains(quest.Id))];
        Dictionary<int, int[]> owed = alone.Where(quest => !quest.Repeats && quest.Lasts == TimeSpan.Zero)
            .Select(quest => (quest.Id, From: (int[])[.. Asked(quest.When), .. _before.TryGetValue(quest.Id, out int before) ? [before] : (int[])[]])).Where(each => each.From.Length > 0)
            .ToDictionary(each => each.Id, each => each.From);
        Owed = [.. owed.Select(each => (quests[each.Key], each.Value, (int[])[.. AskedGoals(quests[each.Key].When)]))];
        AfterGoal = owed.SelectMany(each => AskedGoals(quests[each.Key].When).Select(goal => (goal, each.Key))).ToLookup(each => each.goal, each => each.Key);
        Around = alone.Where(quest => !owed.ContainsKey(quest.Id))
            .Select(quest => (Quest: quest, First: quest.Goals.FirstOrDefault(goal => goal.Places.Count > 0))).Where(each => each.First is not null)
            .Select(each => (each.Quest, each.First!.Places[0])).ToLookup(each => each.Item2.World);
    }

    /// <summary>
    /// The quests that nobody gives and that go on from others, with those and the goals of theirs that they ask for: they begin as soon as what they ask for holds, wherever one is. Who had already done the one
    /// before when this was not so gets them on coming in.
    /// </summary>
    public IReadOnlyList<(Quest Quest, int[] From, int[] Goals)> Owed { get; }

    /// <summary>Those of them that ask for a goal of another quest, by that goal.</summary>
    public ILookup<int, int> AfterGoal { get; }

    /// <summary>The quests that nobody gives and that go on from no other, by the world where they begin: they do when somebody comes to where their first goal is.</summary>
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
    public ILookup<int, int> ByItem { get; }
    public ILookup<int, int> ByCollect { get; }
    public ILookup<int, int> ByGather { get; }
    public ILookup<int, int> ByPlant { get; }
    public ILookup<int, int> ByMake { get; }
    public ILookup<int, int> ByChallenge { get; }
    public ILookup<int, int> ByMerge { get; }
    public ILookup<int, int> ByGet { get; }
    public ILookup<int, int> ByHold { get; }
    public ILookup<int, int> ByAct { get; }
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

    /// <summary>What comes after another without saying so in its condition: the tour of Astrub speaks of what is won at the end of the arrival there.</summary>
    internal static IReadOnlyDictionary<int, int> Follows { get; } = new Dictionary<int, int> { [5569] = 5568, [2711] = 2710, [2715] = 2714, [2771] = 2770, [2927] = 2771, [1617] = 1616, [1618] = 1617, [1631] = 1618, [1632] = 1631, [1620] = 1632, [1621] = 1620, [1622] = 1621, [1623] = 1622, [1677] = 1623, [1678] = 1677, [1679] = 1678,
        // Bilbiza has only a level condition in the client. The show follows the trials on the island.
        [1261] = 1260, [1262] = 1261, [1263] = 1262, [1264] = 1263, [1266] = 1264,
        [1267] = 1266, [1268] = 1267, [1269] = 1268, [1270] = 1269, [1271] = 1270, [1272] = 1271,
        // The Occult Cult of the spring feast: the client only gives the dates, and each of its stories begins where the one before ends.
        [1711] = 1710, [1712] = 1711, [1713] = 1712, [1727] = 1713, [1728] = 1727, [1714] = 1728,
        // The Snowbound Village: each of these begins with what the one before finds, by its own words, and the client only gives a level.
        [1187] = 1186, [1188] = 1187, [1208] = 1207, [1221] = 1220,
        // La Mädrague, where each asks for the one before; the client has no word of who gives them.
        [2913] = 2893, [2915] = 2913, [2916] = 2915, [2901] = 2916,
    };

    /// <summary>
    /// What comes with something that another gives: the quest of the mount only asks for the Petsmount Permit, from the end of that tour.
    /// The client keeps the permit for the whole account, so its other characters begin it by going to who has the mounts.
    /// </summary>
    internal static IReadOnlyDictionary<int, int> ComesWith { get; } = new Dictionary<int, int> { [5594] = 5569 };

    /// <summary>
    /// The quests that have taken the place of another, which the client keeps for whoever was at it: that of the mount with a permit, and the
    /// one without. Ours: whoever does the new one has done the old one too, without its rewards; all that comes after still asks for it.
    /// </summary>
    internal static IReadOnlyDictionary<int, int> InPlaceOf { get; } = new Dictionary<int, int> { [5594] = 2013 };

    /// <summary>What waits for another without coming by itself when that one ends: the path to the port, for the temple of Ogrest's Cult.</summary>
    internal static IReadOnlyDictionary<int, int> Waits { get; } = new Dictionary<int, int> { [1676] = 2170 };

    /// <summary>The contracts of the lower ranks of its board, for each of them. The client shows the rank and asks for nothing; the game wants them done first.</summary>
    private readonly Dictionary<int, int[]> _lower = [];

    internal IReadOnlyList<int> LowerRanks(int contract) => _lower.GetValueOrDefault(contract) ?? [];

    /// <summary>Whether whatever a quest goes on from is done.</summary>
    public bool Unlocked(int id, QuestLog log) =>
        (!_before.TryGetValue(id, out int before) && !Waits.TryGetValue(id, out before) || log.Finished.ContainsKey(before))
        && LowerRanks(id).All(log.Finished.ContainsKey);

    /// <summary>The quests that nobody gives and that ask for having finished another: they come by themselves after it.</summary>
    public ILookup<int, int> After { get; }

    private ILookup<int, int> Look(Func<GoalContent, IEnumerable<int>> of) =>
        Content.Goals.Where(goal => Goals.ContainsKey(goal.Key)).SelectMany(goal => of(goal.Value).Select(each => (each, goal.Key))).ToLookup(each => each.each, each => each.Key);

    /// <summary>The quests a condition asks to have been finished.</summary>
    private readonly Dictionary<int, int> _before;

    /// <summary>The quest that one goes on from without its condition saying so; 0 when there is none.</summary>
    internal int Before(int id) => _before.GetValueOrDefault(id);

    private static readonly Regex AskedQuest = new(@"(?<!\bnot\s+|!\s*)IsAchievementComplete\((\d+)", RegexOptions.Compiled);
    private static readonly Regex AskedGoal = new(@"(?<!\bnot\s+|!\s*)IsAchievementObjectiveComplete\((\d+)", RegexOptions.Compiled);

    private static IEnumerable<int> AskedGoals(string when) => AskedGoal.Matches(when).Select(found => int.Parse(found.Groups[1].ValueSpan, CultureInfo.InvariantCulture));

    /// <summary>The quests that a condition asks to have done, and those whose goals it asks for. One that is only to be under way does not bring another by itself.</summary>
    private IEnumerable<int> Asked(string when) =>
        AskedQuest.Matches(when).Select(found => int.Parse(found.Groups[1].ValueSpan, CultureInfo.InvariantCulture))
            .Concat(AskedGoals(when).Select(goal => OfGoal.GetValueOrDefault(goal)?.Id ?? 0)).Where(id => id != 0).Distinct();

    private static IEnumerable<int> Named(string when)
    {
        const string asked = "IsAchievementComplete(";
        for (int at = when.IndexOf(asked, StringComparison.Ordinal); at >= 0; at = when.IndexOf(asked, at + 1, StringComparison.Ordinal))
            if (int.TryParse(when.AsSpan(at + asked.Length, Math.Max(0, when.IndexOf(')', at) - at - asked.Length)), out int quest))
                yield return quest;
    }
}
