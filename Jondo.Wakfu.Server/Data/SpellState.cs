namespace Jondo.Wakfu.Server.Data;

/// <summary>A state a fighter can be in, and what it does while it lasts.</summary>
public sealed record SpellState(int Id, int MaxLevel)
{
    /// <summary>In turns, by the level of the state; zero and below, for ever.</summary>
    public PerLevel Turns { get; init; }

    /// <summary>The seconds it lasts out of fights, by its level; zero and below, until something takes it away.</summary>
    public PerLevel Seconds { get; init; }
    public int SecondsAt(int level) => Seconds.Whole(level);

    /// <summary>Whether, where there are no turns, it does what it does and is gone at once.</summary>
    public bool IsInstant => this is { Turns: { Base: 0, Step: 0 }, Seconds: { Base: 0, Step: 0 } };

    public bool EndsWithTurn { get; init; }

    /// <summary>What takes it away, by the numbers of the triggers.</summary>
    public IReadOnlyList<int> EndedBy { get; init; } = [];

    /// <summary>Whether another of the same level or more takes its place.</summary>
    public bool Replaceable { get; init; }

    /// <summary>Whether one that adds up and is already at its most begins again with another.</summary>
    public bool RenewedAtMost { get; init; }

    /// <summary>Whether another of the same adds its level to it.</summary>
    public bool Cumulative { get; init; }

    /// <summary>Whether it is the turns of who put it that count, and not those of who has it.</summary>
    public bool CountsCasterTurns { get; init; }

    /// <summary>Whether it is among those that the client shows on whoever is in it.</summary>
    public bool IsSeen { get; init; }

    /// <summary>Whether the client keeps it on somebody who comes out of a fight; it forgets the others by itself (cxz of its states).</summary>
    public bool OutlivesFights { get; init; }

    /// <summary>
    /// Whether its seconds go by while nobody plays its holder too. The rest are of the time that is played, by the words of the game ("playing time"). The table marks
    /// one potion and the services; of three more only their items say it ("real time").
    /// </summary>
    public bool InRealTime { get; init; }

    /// <summary>What items 22146, 22490 and 22491 put: the used potions of experience and of loot, and the one of regeneration.</summary>
    private static readonly HashSet<int> SaidInRealTime = [4872, 6873, 4877];

    public IReadOnlyList<int> Effects { get; init; } = [];

    /// <summary>The states that whoever is in this one cannot get.</summary>
    public IReadOnlyList<int> Immunities { get; init; } = [];

    internal static SpellState Read(RowReader row)
    {
        int id = row.Int();
        short maxLevel = row.Short();
        int[] endedBy = row.Ints();
        int[] turns = row.Ints();
        int[] more = row.Ints();                         // what each level adds to the turns, and to the seconds
        bool endsWithTurn = row.Bool();
        row.Bool();
        bool replaceable = row.Bool(), outlives = row.Bool();
        row.Text();                                      // what the client draws on whoever is in it: it does so by itself
        row.Text();
        bool cumulative = row.Bool(), countsCasterTurns = row.Bool(), realTime = row.Bool();
        int[] effects = row.Ints(), immunities = row.Ints();
        row.Bool();
        row.Bool();
        row.Byte();
        row.Byte();
        bool renewed = row.Bool(), seen = row.Bool();
        row.Text();                                      // picture
        row.Bool();
        row.Short();
        return new SpellState(id, maxLevel)
        {
            EndedBy = endedBy,
            Turns = new PerLevel(turns.ElementAtOrDefault(0), more.ElementAtOrDefault(0)),
            Seconds = new PerLevel(turns.ElementAtOrDefault(1), more.ElementAtOrDefault(1)),
            EndsWithTurn = endsWithTurn,
            Replaceable = replaceable,
            OutlivesFights = outlives,
            InRealTime = realTime || SaidInRealTime.Contains(id),
            RenewedAtMost = renewed,
            IsSeen = seen,
            Cumulative = cumulative,
            CountsCasterTurns = countsCasterTurns,
            Effects = effects,
            Immunities = immunities,
        };
    }
}
