namespace Jondo.Wakfu.Server.Data;

/// <summary>A state a fighter can be in, and what it does while it lasts.</summary>
public sealed record SpellState(int Id, int MaxLevel)
{
    /// <summary>In turns, by the level of the state.</summary>
    public PerLevel Turns { get; init; }

    public IReadOnlyList<int> Effects { get; init; } = [];

    /// <summary>The states that whoever is in this one cannot get.</summary>
    public IReadOnlyList<int> Immunities { get; init; } = [];

    internal static SpellState Read(RowReader row)
    {
        int id = row.Int();
        short maxLevel = row.Short();
        row.Ints();                                      // what ends it
        int[] turns = row.Ints();
        row.Ints();                                      // the same in half turns
        for (int flag = 0; flag < 4; flag++)
            row.Bool();
        row.Text();
        row.Text();
        for (int flag = 0; flag < 3; flag++)
            row.Bool();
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
            Turns = new PerLevel(turns.ElementAtOrDefault(0), turns.ElementAtOrDefault(1) / 1000f),
            Effects = effects,
            Immunities = immunities,
        };
    }
}
