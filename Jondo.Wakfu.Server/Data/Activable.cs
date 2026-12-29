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
    Bridge = 15,
}

/// <summary>One of the things that happen, if its condition holds.</summary>
public sealed record ActivableStep(ActivableEffect Effect, string When, IReadOnlyList<string> Parameters)
{
    /// <summary>The step key in the client table, also used to look up its generic element script.</summary>
    public int Id { get; init; }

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
    public static IReadOnlyDictionary<int, Activable> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Activable).Rows(row => new Activable(row.Int(), row.Many(() => ReadAction(row))), whole: true)
            .ToDictionary(activable => activable.Id);

    private static ActivableAction ReadAction(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // how it looks in the menu
        int item = row.Int(), quantity = row.Int();
        bool takes = row.Bool();
        int kamas = row.Int();
        row.Int();                                       // how long the client takes to do it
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
