namespace Jondo.Wakfu.Server.Data;

/// <summary>How many of a family the protector of a territory wants to live there.</summary>
public readonly record struct Wanted(int Family, int Fewest, int Most);

/// <summary>Who looks after a territory: where it is, and the monsters and the plants it wants in it.</summary>
/// <param name="Zone">The name of the territory, among the client's texts.</param>
public sealed record Protector(int Id, int Zone, int X, int Y, short Altitude)
{
    /// <summary>The nation that holds its territory; 0 when none does.</summary>
    public int Nation { get; init; }

    public IReadOnlyList<Wanted> Monsters { get; init; } = [];
    public IReadOnlyList<Wanted> Resources { get; init; } = [];

    public static IReadOnlyList<Protector> All(string clientFolder) =>
        [.. GameTable.Open(clientFolder, TableId.Protector).Rows(Read, whole: false)];

    private static Protector Read(RowReader row)
    {
        int id = row.Int();
        for (int skipped = 0; skipped < 5; skipped++)    // who it is, its territory and what it gives
            row.Int();
        int nation = row.Int();
        int zone = row.Int();
        row.Int();                                       // the money it begins with
        var protector = new Protector(id, zone, row.Int(), row.Int(), row.Short());
        row.Ints();
        row.Many(() => (row.Int(), row.Int(), row.Int(), row.Int()));
        Wanted One() => new(row.Int(), row.Short(), row.Short());
        return protector with { Nation = nation, Monsters = row.Many(One), Resources = row.Many(One) };
    }
}
