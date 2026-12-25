namespace Jondo.Wakfu.Server.Data;

/// <param name="Rate">How likely it is, of 1.</param>
public sealed record LootListEntry(int Item, double Rate, int Quantity);

/// <summary>A list of things that something of the world may give.</summary>
public sealed record LootList(int Id, IReadOnlyList<LootListEntry> Entries)
{
    public static IReadOnlyDictionary<int, LootList> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.LootList).Rows(Read, whole: true).ToDictionary(list => list.Id);

    private static LootList Read(RowReader row)
    {
        int id = row.Int();
        row.Short();
        return new LootList(id, row.Many(() =>
        {
            row.Int();
            var entry = new LootListEntry(row.Int(), row.Double(), row.Short());
            row.Short();                                 // the prospecting it asks for, and how often it may come
            row.Short();
            row.Short();
            row.Short();
            row.Bool();
            return entry;
        }));
    }
}
