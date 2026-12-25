namespace Jondo.Wakfu.Server.Data;

/// <summary>A number that grows with the level: what it is at zero and what each level adds.</summary>
public readonly record struct PerLevel(float Base, float Step)
{
    internal static PerLevel Read(RowReader row) => new(row.Float(), row.Float());

    /// <summary>What the levels add counts as whole when it is a hair away from it, as in the client.</summary>
    public float At(int level)
    {
        float grown = Step * level, whole = MathF.Floor(grown + 0.5f);
        return Base + (Math.Abs(grown - whole) < 1e-5 ? whole : grown);
    }

    /// <summary>Rounded down: how costs, ranges and uses are counted.</summary>
    public int Whole(int level) => (int)MathF.Floor(Base + Step * level);

    /// <summary>To the nearest, halves up: how the damage of an effect is counted.</summary>
    public int Rounded(int level) => (int)MathF.Floor(At(level) + 0.5f);
}
