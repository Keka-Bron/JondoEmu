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

    /// <summary>How the client takes every number of an effect: rounded down, or up when it gets less with the level.</summary>
    public int Rounded(int level) => (int)(Step >= 0 ? MathF.Floor(At(level)) : MathF.Ceiling(At(level)));
}
