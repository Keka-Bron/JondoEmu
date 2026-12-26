using System.Text.Json;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>How a fight has gone, for the goals that ask for more than winning it.</summary>
public readonly record struct FightFacts(int Rounds, TimeSpan Lasted, bool AllAlive);

/// <summary>How a goal is reached: any of what it has, and all of what it asks for.</summary>
public sealed record GoalContent
{
    /// <summary>Talking to one of these kinds of people is enough.</summary>
    public IReadOnlyList<int> Talk { get; init; } = [];

    /// <summary>Beating these kinds of monsters, so many of them all together.</summary>
    public IReadOnlyList<int> Kill { get; init; } = [];
    public int Times { get; init; } = 1;

    /// <summary>Being that near of one of its places, in cells; 0 is that going there does nothing.</summary>
    public int Reach { get; init; }

    /// <summary>Beating the boss of this dungeon; and, when it says so, before or after everybody with it.</summary>
    public int Dungeon { get; init; }
    public bool BossFirst { get; init; }
    public bool BossLast { get; init; }

    /// <summary>The least level of stasis, whether in the competition, and the highest level of the player; 0 is any.</summary>
    public int Stasis { get; init; }
    public bool Competitive { get; init; }
    public int AtLevel { get; init; }

    /// <summary>How the fight has to go: with so many of the boss's steles, in less than so many minutes or turns, and with nobody down.</summary>
    public int Steles { get; init; }
    public int Minutes { get; init; }
    public int Turns { get; init; }
    public bool AllAlive { get; init; }

    /// <summary>Taking one of these resources, or making one of these items, as many times as it says.</summary>
    public IReadOnlyList<int> Collect { get; init; } = [];
    public IReadOnlyList<int> Make { get; init; } = [];

    /// <summary>Using one of these things of the world.</summary>
    public IReadOnlyList<long> Use { get; init; } = [];

    /// <summary>Being out of the world it is in.</summary>
    public bool Leave { get; init; }

    /// <summary>Having finished this other quest.</summary>
    public int Quest { get; init; }

    /// <summary>Making one thing out of many of these, or doing one of these things for others to see.</summary>
    public IReadOnlyList<int> Merge { get; init; } = [];
    public IReadOnlyList<int> Emote { get; init; } = [];

    /// <summary>Having won one of these challenges of the territories.</summary>
    public IReadOnlyList<int> Challenge { get; init; } = [];

    /// <summary>Being of this level.</summary>
    public int Level { get; init; }

    /// <summary>Whether that level only counts with a fight won after it.</summary>
    public bool Win { get; init; }

    /// <summary>What has to be handed over, by its number and how many.</summary>
    public IReadOnlyDictionary<int, int> Items { get; init; } = new Dictionary<int, int>();
}

/// <summary>What the client does not say of its quests: what fulfils each goal, and which words give or end one.</summary>
/// <param name="Starts">The quest each reply gives.</param>
/// <param name="Ends">The goal each reply fulfils.</param>
public sealed record QuestContent(
    IReadOnlyDictionary<int, GoalContent> Goals, IReadOnlyDictionary<int, int> Starts, IReadOnlyDictionary<int, int> Ends)
{
    public static readonly QuestContent None = new(new Dictionary<int, GoalContent>(), new Dictionary<int, int>(), new Dictionary<int, int>());

    /// <summary>What the emulator ships; without it quests are only there to be seen.</summary>
    public static QuestContent Load(string contentFolder)
    {
        string file = Path.Combine(contentFolder, "quests.json");
        return File.Exists(file)
            ? JsonSerializer.Deserialize<QuestContent>(File.ReadAllText(file), JsonSerializerOptions.Web) ?? throw new InvalidDataException($"{file} is empty")
            : None;
    }
}
