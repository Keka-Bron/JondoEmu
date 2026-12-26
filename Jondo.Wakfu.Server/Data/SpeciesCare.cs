namespace Jondo.Wakfu.Server.Data;

/// <summary>What it costs a territory to look after a family of monsters or a kind of resources.</summary>
/// <param name="Protection">To have it protected.</param>
/// <param name="Return">To bring it back when it is gone, which gives seeds.</param>
public sealed record SpeciesCare(int Family, int Protection, int Return, int Seed, int Seeds)
{
    /// <summary>All of them, by who looks after each territory.</summary>
    public static IReadOnlyDictionary<int, (IReadOnlyList<SpeciesCare> Monsters, IReadOnlyList<SpeciesCare> Resources)> All(string clientFolder)
    {
        static SpeciesCare One(RowReader row) => new(row.Int(), row.Int(), row.Int(), row.Int(), row.Short());
        return GameTable.Open(clientFolder, TableId.SpeciesCare).Rows(row => (Id: row.Int(), Monsters: row.Many(() => One(row)), Resources: row.Many(() => One(row))), whole: true)
            .ToDictionary(each => each.Id, each => ((IReadOnlyList<SpeciesCare>)each.Monsters, (IReadOnlyList<SpeciesCare>)each.Resources));
    }
}
