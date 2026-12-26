namespace Jondo.Wakfu.Server.Data;

/// <summary>A place where monsters come in waves, one after another.</summary>
/// <param name="Teleporter">The one that takes there.</param>
/// <param name="Monsters">Those who may come.</param>
public sealed record Rift(int Id, long World, int Level, int Teleporter, IReadOnlyList<int> Monsters)
{
    /// <summary>One of the hard ones, where the bosses come.</summary>
    public bool Ultimate { get; init; }

    public static IReadOnlyDictionary<int, Rift> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.InfiniteWaves).Rows(row =>
        {
            int id = row.Int();
            var rift = new Rift(id, row.Int(), row.Int(), row.Int(), row.Ints());
            const int ultimate = 6;
            return rift with { Ultimate = row.Many(() => (Outside: row.Long(), Kind: row.Short())).Any(each => each.Kind == ultimate) };
        }, whole: true).ToDictionary(rift => rift.Id);
}
