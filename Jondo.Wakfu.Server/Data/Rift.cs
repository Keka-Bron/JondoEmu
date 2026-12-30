namespace Jondo.Wakfu.Server.Data;

/// <summary>A place where monsters come in waves, one after another.</summary>
/// <param name="Teleporter">The one that takes there.</param>
/// <param name="Monsters">Those who may come.</param>
public sealed record Rift(int Id, long World, int Level, int Teleporter, IReadOnlyList<int> Monsters)
{
    /// <summary>One of the hard ones, where the bosses come.</summary>
    public bool Ultimate { get; init; }

    /// <summary>
    /// The states of the client for what goes on in a rift: how far the waves have got, on who comes in them, which makes them stronger;
    /// what a party gets for each fighter it lacks and for a hard rift, which adds up; and what each wave adds to the experience and
    /// the loot, with one of its own for the hard ones.
    /// </summary>
    internal const int WaveState = 6807, PartyState = 6808;
    internal int LootState => Ultimate ? 6843 : 6820;

    public static IReadOnlyDictionary<int, Rift> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.InfiniteWaves).Rows(row =>
        {
            int id = row.Int();
            var rift = new Rift(id, row.Int(), row.Int(), row.Int(), row.Ints());
            const int ultimate = 6;
            return rift with { Ultimate = row.Many(() => (Outside: row.Long(), Kind: row.Short())).Any(each => each.Kind == ultimate) };
        }, whole: true).ToDictionary(rift => rift.Id);
}
