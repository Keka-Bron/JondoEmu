namespace Jondo.Wakfu.Server.Data;

/// <param name="Rate">How likely it is, of 1, among those of its list.</param>
/// <param name="Fewest">How many of it come, from this many to <paramref name="Most"/>.</param>
public sealed record LootListEntry(int Item, double Rate, int Fewest, int Most);

/// <summary>A list of things that something of the world may give, one each time it is drawn from.</summary>
public sealed record LootList(int Id, int Times, IReadOnlyList<LootListEntry> Entries)
{
    public static IReadOnlyDictionary<int, LootList> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.LootList).Rows(Read, whole: true).ToDictionary(list => list.Id);

    public IReadOnlyList<(int Item, int Quantity)> Draw(Random luck)
    {
        List<(int, int)> drawn = [];
        double all = Math.Max(1, Entries.Sum(entry => entry.Rate));
        for (int time = 0; time < Times; time++)
        {
            double left = luck.NextDouble() * all;
            if (Entries.FirstOrDefault(entry => (left -= entry.Rate) < 0) is { Item: not 0 } entry)
                drawn.Add((entry.Item, luck.Next(entry.Fewest, entry.Most + 1)));
        }

        return drawn;
    }

    private static LootList Read(RowReader row) => new(row.Int(), Math.Max((short)1, row.Short()), row.Many(() =>
    {
        row.Int();
        int item = row.Int();
        double rate = row.Double();
        int each = Math.Max((short)1, row.Short()), fewest = Math.Max((short)1, row.Short()), most = Math.Max(fewest, row.Short());
        row.Short();                                     // the prospecting it asks for, and how often it may come
        row.Short();
        row.Bool();
        return new LootListEntry(item, rate, each * fewest, each * most);
    }));
}
