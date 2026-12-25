namespace Jondo.Wakfu.Server.Data;

/// <summary>A state a fighter can be in, and what it does while it lasts.</summary>
public sealed record SpellState(int Id, int MaxLevel)
{
    /// <summary>In turns, by the level of the state; zero and below, for ever.</summary>
    public PerLevel Turns { get; init; }

    public bool EndsWithTurn { get; init; }

    /// <summary>What takes it away, by the numbers of the triggers.</summary>
    public IReadOnlyList<int> EndedBy { get; init; } = [];

    /// <summary>Whether another of the same level or more takes its place.</summary>
    public bool Replaceable { get; init; }

    /// <summary>Whether another of the same adds its level to it.</summary>
    public bool Cumulative { get; init; }

    /// <summary>Whether it is the turns of who put it that count, and not those of who has it.</summary>
    public bool CountsCasterTurns { get; init; }

    public IReadOnlyList<int> Effects { get; init; } = [];

    /// <summary>The states that whoever is in this one cannot get.</summary>
    public IReadOnlyList<int> Immunities { get; init; } = [];

    internal static SpellState Read(RowReader row)
    {
        int id = row.Int();
        short maxLevel = row.Short();
        int[] endedBy = row.Ints();
        int[] turns = row.Ints();
        row.Ints();                                      // the same in half turns
        bool endsWithTurn = row.Bool();
        row.Bool();
        row.Bool();
        bool replaceable = row.Bool();
        row.Text();
        row.Text();
        bool cumulative = row.Bool(), countsCasterTurns = row.Bool();
        row.Bool();                                      // in minutes, out of fights
        int[] effects = row.Ints(), immunities = row.Ints();
        row.Bool();
        row.Bool();
        row.Byte();
        row.Byte();
        row.Bool();
        row.Bool();
        row.Text();                                      // picture
        row.Bool();
        row.Short();
        return new SpellState(id, maxLevel)
        {
            EndedBy = endedBy,
            Turns = new PerLevel(turns.ElementAtOrDefault(0), turns.ElementAtOrDefault(1) / 1000f),
            EndsWithTurn = endsWithTurn,
            Replaceable = replaceable,
            Cumulative = cumulative,
            CountsCasterTurns = countsCasterTurns,
            Effects = effects,
            Immunities = immunities,
        };
    }
}
