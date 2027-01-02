using System.Text.Json;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>How a fight has gone, for the goals that ask for more than winning it.</summary>
public readonly record struct FightFacts(int Rounds, TimeSpan Lasted, bool AllAlive)
{
    /// <summary>The territory where those beaten live; 0 is none.</summary>
    internal int Territory { get; init; }

    /// <summary>For the quests of the guilds: the level each character has played it at, those of the beaten and that of the boss, or 0.</summary>
    internal IReadOnlyDictionary<long, int>? Levels { get; init; }
    internal IReadOnlyList<int>? Beaten { get; init; }
    internal int Boss { get; init; }

    /// <summary>Who had been brought to it by a stone.</summary>
    internal IReadOnlyList<World.Guest>? Guests { get; init; }

    internal int? GuildKillsOf(long character) => Levels is null ? null
        : Levels.TryGetValue(character, out int level) ? (Beaten ?? []).Count(each => Within(level, each, 35)) : 0;

    internal bool? GuildDungeonOf(long character) => Levels is null ? null : Levels.TryGetValue(character, out int level) && Within(level, Boss, Social.Guild.BossReach);

    internal static bool Within(int level, int target, int gap) => target > 0 && Math.Abs((long)level - target) <= gap;
}

/// <summary>How a goal is reached: any of what it has, and all of what it asks for.</summary>
public sealed record GoalContent
{
    /// <summary>Talking to one of these kinds of people is enough.</summary>
    public IReadOnlyList<int> Talk { get; init; } = [];

    /// <summary>For representatives sharing a kind, only count a visit at the client's objective marker.</summary>
    public bool TalkAtMarker { get; init; }

    /// <summary>Beating these kinds of monsters, so many of them all together.</summary>
    public IReadOnlyList<int> Kill { get; init; } = [];

    /// <summary>And only those that live in one of these territories, when there is any.</summary>
    public IReadOnlyList<int> KillTerritories { get; init; } = [];
    public int Times { get; init; } = 1;

    /// <summary>Being that near of one of its places, in cells; 0 is that going there does nothing.</summary>
    public int Reach { get; init; }

    /// <summary>Beating the boss of this dungeon; and, when it says so, before or after everybody with it.</summary>
    public int Dungeon { get; init; }
    internal const int AnyDungeon = -1;
    public bool BossFirst { get; init; }
    public bool BossLast { get; init; }

    /// <summary>The least level of stasis, whether in the competition, and the highest level of the player; 0 is any.</summary>
    public int Stasis { get; init; }
    public bool Competitive { get; init; }
    public int AtLevel { get; init; }

    /// <summary>How the fight has to go: with so many of the boss's steles, in less than so many minutes or turns, and with nobody down.</summary>
    public int Steles { get; init; }

    /// <summary>And with one of these brought to it by the stone of intervention of the dungeon.</summary>
    public IReadOnlyList<int> Guest { get; init; } = [];
    public int Minutes { get; init; }
    public int Turns { get; init; }
    public bool AllAlive { get; init; }

    /// <summary>Taking one of these resources, or making one of these items, as many times as it says.</summary>
    public IReadOnlyList<int> Collect { get; init; } = [];
    public IReadOnlyList<int> Make { get; init; } = [];

    /// <summary>Getting one of these things, by the number of what is done, of a resource or of a monster; or putting one of these in the ground.</summary>
    public IReadOnlyList<int> Gather { get; init; } = [];
    public IReadOnlyList<int> Plant { get; init; } = [];

    /// <summary>Using one of these things of the world.</summary>
    public IReadOnlyList<long> Use { get; init; } = [];

    /// <summary>Having done one of these actions of the client with something of the world: for what can be used in more than one way.</summary>
    public IReadOnlyList<int> Act { get; init; } = [];

    /// <summary>Using one of these items of the bags, as reading a book is.</summary>
    public IReadOnlyList<int> Item { get; init; } = [];

    /// <summary>Whether it counts although its own condition says never: the client leaves so what only a talk or a thing looked at marks, for other conditions to ask about.</summary>
    public bool Always { get; init; }

    /// <summary>A prior objective required for this character when the client delegates ordering to a scenario.</summary>
    public int RequiresGoal { get; init; }

    /// <summary>Being in this world, wherever.</summary>
    public long World { get; init; }

    /// <summary>Being out of the world it is in.</summary>
    public bool Leave { get; init; }

    /// <summary>Having finished this other quest.</summary>
    public int Quest { get; init; }

    /// <summary>Having finished any of these.</summary>
    public IReadOnlyList<int> AnyQuest { get; init; } = [];

    /// <summary>Or having ended all of these, in whatever order.</summary>
    public IReadOnlyList<int> AllQuests { get; init; } = [];

    /// <summary>Getting one of these items, wherever it comes from.</summary>
    public IReadOnlyList<int> Get { get; init; } = [];

    /// <summary>Having so many of this at once, by its number and how many; they stay with whoever has them.</summary>
    public IReadOnlyDictionary<int, int> Hold { get; init; } = new Dictionary<int, int>();

    /// <summary>Making one thing out of many of these, or doing one of these things for others to see.</summary>
    public IReadOnlyList<int> Merge { get; init; } = [];
    public IReadOnlyList<int> Emote { get; init; } = [];

    /// <summary>Having won one of these challenges of the territories.</summary>
    public IReadOnlyList<int> Challenge { get; init; } = [];

    /// <summary>Being of this level.</summary>
    public int Level { get; init; }

    /// <summary>Whether that level only counts with a fight won after it.</summary>
    public bool Win { get; init; }

    /// <summary>Each hero must exchange their own item even after the leader has paid.</summary>
    public bool IndividualHandIn { get; init; }

    /// <summary>What has to be handed over, by its number and how many.</summary>
    public IReadOnlyDictionary<int, int> Items { get; init; } = new Dictionary<int, int>();
}

/// <summary>What adds one to a count of the client's quests: any of these.</summary>
public sealed record CounterContent
{
    /// <summary>Beating one of these monsters, using or making one of these items, taking or planting one of these resources, finishing one of these quests or one of these categories of them.</summary>
    public IReadOnlyList<int> Kill { get; init; } = [];
    public IReadOnlyList<int> Item { get; init; } = [];
    public IReadOnlyList<int> Make { get; init; } = [];
    public IReadOnlyList<int> Collect { get; init; } = [];
    public IReadOnlyList<int> Chest { get; init; } = [];
    public IReadOnlyList<int> Plant { get; init; } = [];
    public IReadOnlyList<int> Quest { get; init; } = [];
    public IReadOnlyList<int> Category { get; init; } = [];

    /// <summary>Whatever monster, thing made, challenge of a territory or boss of a dungeon; or only bosses at their own level.</summary>
    public bool AnyKill { get; init; }

    /// <summary>With that, the lowest and the highest level of those that count; any when it says nothing.</summary>
    public IReadOnlyList<int> Levels { get; init; } = [];
    public bool AnyMade { get; init; }
    public bool AnyChallenge { get; init; }
    public bool AnyBoss { get; init; }
    public bool LevelledBoss { get; init; }
}

/// <summary>What the client does not say of its quests: what fulfils each goal, and which words give or end one.</summary>
/// <param name="Starts">The quest each reply gives.</param>
/// <param name="Ends">The goal each reply fulfils.</param>
public sealed record QuestContent(
    IReadOnlyDictionary<int, GoalContent> Goals, IReadOnlyDictionary<int, int> Starts, IReadOnlyDictionary<int, int> Ends)
{
    /// <summary>Materials for a shared hand-in, granted once to the character accepting the quest.</summary>
    public IReadOnlyDictionary<int, Dictionary<int, int>> Supplies { get; init; } = new Dictionary<int, Dictionary<int, int>>();

    /// <summary>
    /// The quests that nobody gives and whose own words call somebody from afar: they come to whoever may have them, wherever it is. Mostly those of an event, for as long
    /// as their condition says that it lasts.
    /// </summary>
    public IReadOnlyList<int> Calls { get; init; } = [];

    /// <summary>
    /// The quest that each of these goes on from, for those whose own condition is only a level: the client tells it with a number in their names or with their words.
    /// They come by themselves when that one ends, and not by walking past the place of their first goal.
    /// </summary>
    public IReadOnlyDictionary<int, int> Follows { get; init; } = new Dictionary<int, int>();

    /// <summary>What moves each count that no goal of ours moves by itself.</summary>
    public IReadOnlyDictionary<string, CounterContent> Counters { get; init; } = new Dictionary<string, CounterContent>();

    /// <summary>The scene of the client that tells what has happened with each goal: its number and that of the moment.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> Scenes { get; init; } = new Dictionary<int, IReadOnlyList<int>>();

    /// <summary>What has to hold for whoever may get an item of a monster, for those of which the client only says that it is not for everybody.</summary>
    public IReadOnlyDictionary<int, int> DropLimits { get; init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<int, string> Drops { get; init; } = new Dictionary<int, string>();

    public static readonly QuestContent None = new(new Dictionary<int, GoalContent>(), new Dictionary<int, int>(), new Dictionary<int, int>());

    /// <summary>What the emulator ships; without it quests are only there to be seen.</summary>
    public static QuestContent Load(string contentFolder)
    {
        string file = Path.Combine(contentFolder, "quests.json");
        if (!File.Exists(file))
            return None;
        QuestContent all = Read(file);
        foreach (QuestContent story in World.NpcContent.Stories(contentFolder).Select(Read))
            all = all with
            {
                Goals = Over(all.Goals, story.Goals), Starts = Over(all.Starts, story.Starts), Ends = Over(all.Ends, story.Ends), Counters = Over(all.Counters, story.Counters),
                Supplies = Over(all.Supplies, story.Supplies),
                Scenes = Over(all.Scenes, story.Scenes), Drops = Over(all.Drops, story.Drops),
                DropLimits = Over(all.DropLimits, story.DropLimits), Calls = [.. all.Calls, .. story.Calls], Follows = Over(all.Follows, story.Follows),
            };
        return all;

        static QuestContent Read(string file) =>
            JsonSerializer.Deserialize<QuestContent>(File.ReadAllText(file), JsonSerializerOptions.Web) ?? throw new InvalidDataException($"{file} is empty");

        // what a story says goes before what was worked out for everything
        static IReadOnlyDictionary<TKey, TValue> Over<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> all, IReadOnlyDictionary<TKey, TValue>? story) where TKey : notnull =>
            story is null ? all : story.Concat(all.Where(each => !story.ContainsKey(each.Key))).ToDictionary();
    }
}
