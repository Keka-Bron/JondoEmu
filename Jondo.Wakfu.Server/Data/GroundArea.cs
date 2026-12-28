namespace Jondo.Wakfu.Server.Data;

/// <summary>Something that stays on the ground of a fight and acts by itself: a glyph, a trap, a wall…</summary>
/// <param name="Kind">The client's word for it: GLYPH, TRAP, AURA, BARREL…</param>
public sealed record GroundArea(int Id, string Kind)
{
    /// <summary>Whether the effects that do not ask for areas find it all the same.</summary>
    public bool IsTarget { get; init; }

    public AreaShape Shape { get; init; }
    public IReadOnlyList<int> Size { get; init; } = [];

    /// <summary>How many times it acts before it goes; below zero there is no end.</summary>
    public int Times { get; init; }

    /// <summary>What makes it act on somebody, what undoes it, and what takes it away.</summary>
    public IReadOnlyList<int> SetOffBy { get; init; } = [];
    public IReadOnlyList<int> UndoneBy { get; init; } = [];
    public IReadOnlyList<int> EndedBy { get; init; } = [];

    /// <summary>What it does, in <see cref="TableId.StaticEffect"/>.</summary>
    public IReadOnlyList<int> Effects { get; init; } = [];

    /// <summary>Marks of the client.</summary>
    public IReadOnlyList<int> Properties { get; init; } = [];

    /// <summary>An aura around somebody belongs to it, unless its first number says that it is of whoever has put it (fcY and ffc of the client).</summary>
    public bool IsOfItsCaster => Values.Count > 0 && Values[0] == 1;

    public IReadOnlyList<float> Values { get; init; } = [];
    public IReadOnlyList<float> Delays { get; init; } = [];
    public int Most { get; init; }

    internal static GroundArea Read(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // script
        int shape = row.Int(), times = row.Int();
        int targets = row.Int();
        bool target = row.Bool();
        row.Bool();
        row.Bool();
        row.Bool();
        row.Bool();
        string kind = row.Text();
        int[] size = row.Ints(), setOff = row.Ints(), undone = row.Ints(), ended = row.Ints();
        float[] delays = row.Floats(), values = row.Floats();
        int[] properties = row.Ints(), effects = row.Ints();
        row.Text();                                      // pictures
        row.Text();
        row.Text();
        row.Text();
        int most = row.Int();
        row.Many(() => (row.Int(), row.Int(), row.Text()));
        return new GroundArea(id, kind.Trim())
        {
            IsTarget = target, Shape = (AreaShape)shape, Size = size, Times = times, SetOffBy = setOff, UndoneBy = undone, EndedBy = ended,
            Effects = effects, Properties = properties, Values = values, Delays = delays, Most = Math.Max(most, targets),
        };
    }
}
