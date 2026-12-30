using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Jondo.Wakfu.Server.Data;

/// <summary>What using something of the world may do, by the client's numbers.</summary>
public enum ActivableEffect
{
    /// <summary>The game's own script; the client says what for in its condition.</summary>
    Script = 1,
    State = 2,
    Teleport = 3,
    LootList = 4,
    Kamas = 5,
    Quest = 6,
    Emote = 7,
    Scenario = 10,

    /// <summary>A board with the contracts of a place, which are the quests of one category. Its client opens it by itself.</summary>
    Contracts = 11,
    Item = 12,
    Heal = 13,

    /// <summary>A map that the client opens by itself (bHd).</summary>
    MapOfTheWorld = 14,
    Bridge = 15,
}

/// <summary>One of the things that happen, if its condition holds.</summary>
public sealed record ActivableStep(ActivableEffect Effect, string When, IReadOnlyList<string> Parameters)
{
    /// <summary>The step key in the client table, also used to look up its generic element script.</summary>
    public int Id { get; init; }

    /// <summary>
    /// Who sees the script of the step. The client's own table of steps (fqf and fqg, "PLAY_SCRIPT") gives it one value, "broadcast around?":
    /// everybody near with it, and who uses the thing alone without it. The scripts agree: those for all move the character they are told of
    /// (userId), and those for one speak over the head of whoever plays (Context.getPlayer).
    /// </summary>
    public bool IsForAll => Effect == ActivableEffect.Script && Parameters is [var around, ..] && bool.TryParse(around, out bool all) && all;

    /// <summary>How long after the rest a journey begins, by the fourth value of its row (fqg, "delay (ms)"): the script beside it shows the jump meanwhile.</summary>
    public TimeSpan Delay => Effect == ActivableEffect.Teleport && Parameters.Count > DelayAt && int.TryParse(Parameters[DelayAt], out int thousandths) && thousandths > 0
        ? TimeSpan.FromMilliseconds(thousandths) : TimeSpan.Zero;

    private const int DelayAt = 3;

    /// <summary>The goals of quests it is there for: those its condition wants not to be done yet.</summary>
    public IEnumerable<int> Goals =>
        Regex.Matches(When, @"(?:!|not)\s*IsAchievementObjectiveComplete\((\d+)\)").Select(match => int.Parse(match.Groups[1].Value)).Distinct();

    /// <summary>The achievement that alone decides whether it happens, and whether that is once it is done or before; 0 is none.</summary>
    internal (int Achievement, bool Done) Asks => Regex.Match(When, @"^\s*(!|not)?\s*IsAchievementComplete\((\d+)\)\s*$") is { Success: true } match
        ? (int.Parse(match.Groups[2].Value), !match.Groups[1].Success) : default;
}

/// <param name="Weight">How likely it is among the others of its action.</param>
public sealed record ActivableGroup(string When, float Weight, IReadOnlyList<ActivableStep> Steps)
{
    /// <summary>
    /// The achievement of a treasure of the world, which is to find it; 0 for anything else. All there is to it are two scripts of the
    /// client: the chest opens for who has not got it, and for the rest it says that there is nothing left.
    /// </summary>
    public int Treasure => Steps is [{ Effect: ActivableEffect.Script } one, { Effect: ActivableEffect.Script } other]
        && one.Asks.Achievement == other.Asks.Achievement && one.Asks.Done != other.Asks.Done ? one.Asks.Achievement : 0;
}

/// <summary>One way of using something.</summary>
/// <param name="Item">What one has to have for it, and how many; 0 is nothing.</param>
public sealed record ActivableAction(int Id, int Item, int Quantity, bool TakesItem, int Kamas, IReadOnlyList<ActivableGroup> Groups);

/// <summary>Something of the world that does something when used: a lever, a chest, a grave to look at.</summary>
public sealed record Activable(int Id, IReadOnlyList<ActivableAction> Actions)
{
    /// <summary>Where the client keeps what it shows for its things, by step, and for its items, by use (clf.a).</summary>
    public const string OfThings = "genericIEActions/", OfItems = "ie_actions/";

    /// <summary>The steps that have a script in the client, which runs none of them until the server asks for it (clf.b, 12437). The rest are only for the game's own server.</summary>
    public static IReadOnlySet<int> Scripts(string clientFolder, string of = OfThings)
    {
        const string kind = ".lua";
        string file = Path.Combine(clientFolder, "contents", "scripts", "scripts.jar");
        if (!File.Exists(file))
            return new HashSet<int>();
        using ZipArchive archive = ZipFile.OpenRead(file);
        return archive.Entries.Select(entry => entry.FullName).Where(name => name.StartsWith(of, StringComparison.Ordinal) && name.EndsWith(kind, StringComparison.Ordinal))
            .Select(name => int.TryParse(name[of.Length..^kind.Length], out int step) ? step : 0).Where(step => step > 0).ToHashSet();
    }

    public static IReadOnlyDictionary<int, Activable> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Activable).Rows(row => new Activable(row.Int(), row.Many(() => ReadAction(row))), whole: true)
            .ToDictionary(activable => activable.Id);

    private static ActivableAction ReadAction(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // how it looks in the menu; the client would do by itself what has none, but there is none such
        int item = row.Int(), quantity = row.Int();
        bool takes = row.Bool();
        int kamas = row.Int();
        row.Int();                                       // how long it takes, in milliseconds; the client makes no use of it
        return new ActivableAction(id, item, quantity, takes, kamas, row.Many(() =>
        {
            row.Int();
            return new ActivableGroup(row.Text(), row.Float(), row.Many(() =>
            {
                int step = row.Int();
                return new ActivableStep((ActivableEffect)row.Int(), row.Text(), row.Many(row.Text)) { Id = step };
            }));
        }));
    }
}
