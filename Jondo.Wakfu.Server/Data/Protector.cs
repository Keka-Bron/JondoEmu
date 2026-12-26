namespace Jondo.Wakfu.Server.Data;

/// <summary>How many of a family the protector of a territory wants to live there.</summary>
public readonly record struct Wanted(int Family, int Fewest, int Most);

/// <summary>Who looks after a territory: where it is, and the monsters and the plants it wants in it.</summary>
/// <param name="Zone">The name of the territory, among the client's texts.</param>
public sealed record Protector(int Id, int Zone, int X, int Y, short Altitude)
{
    /// <summary>The nation that holds its territory; 0 when none does.</summary>
    public int Nation { get; set; }

    /// <summary>The list of the challenges that come up in it, and that of its archmonsters.</summary>
    public int Challenges { get; init; }
    public int Rares { get; init; }

    /// <summary>The list of the changes of weather it sells.</summary>
    public int Climates { get; init; }

    /// <summary>The money it begins with.</summary>
    public int Kamas { get; init; }

    public IReadOnlyList<Wanted> Monsters { get; init; } = [];
    public IReadOnlyList<Wanted> Resources { get; init; } = [];

    public static IReadOnlyList<Protector> All(string clientFolder) =>
        [.. GameTable.Open(clientFolder, TableId.Protector).Rows(Read, whole: false)];

    private static Protector Read(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // who it is
        int challenges = row.Int();
        row.Int();
        int rares = row.Int(), climates = row.Int();
        int nation = row.Int();
        int zone = row.Int();
        int kamas = row.Int();
        var protector = new Protector(id, zone, row.Int(), row.Int(), row.Short());
        row.Ints();
        row.Many(() => (row.Int(), row.Int(), row.Int(), row.Int()));
        Wanted One() => new(row.Int(), row.Short(), row.Short());
        return protector with { Nation = nation, Kamas = kamas, Climates = climates, Challenges = challenges, Rares = rares, Monsters = row.Many(One), Resources = row.Many(One) };
    }
}
