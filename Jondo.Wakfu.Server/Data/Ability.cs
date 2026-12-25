namespace Jondo.Wakfu.Server.Data;

/// <summary>A characteristic to put points in: health, mastery, dodge…</summary>
/// <param name="Max">How many points it takes; 0 is as many as there are.</param>
/// <param name="Effects">What it does, by the points in it.</param>
public sealed record Ability(int Id, int Category, int Max, IReadOnlyList<int> Effects)
{
    internal static Ability Read(RowReader row)
    {
        int id = row.Int(), category = row.Int(), max = row.Int();
        row.Int();                                       // its picture
        return new Ability(id, category, max, row.Ints());
    }
}

/// <summary>A kind of characteristics, with points of its own.</summary>
/// <param name="Levels">The levels that give a point, one each.</param>
public sealed record AbilityCategory(int Id, IReadOnlyList<int> Levels, IReadOnlyList<int> Abilities)
{
    public int PointsAt(int level) => Levels.Count(each => each <= level);

    internal static AbilityCategory Read(RowReader row) => new(row.Int(), row.Ints(), row.Ints());
}
