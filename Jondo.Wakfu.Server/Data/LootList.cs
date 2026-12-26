namespace Jondo.Wakfu.Server.Data;

/// <param name="Item">Its number; or that of another list to draw from.</param>
/// <param name="Rate">How likely it is among those of its list; what is below 0 always comes.</param>
/// <param name="Fewest">How many of it come, from this many to <paramref name="Most"/>.</param>
public sealed record LootListEntry(int Item, double Rate, int Fewest, int Most)
{
    /// <summary>The list it stands for, which is drawn from as many times.</summary>
    public LootList? List { get; init; }

    public bool Always => Rate < 0;
}

/// <summary>A list of things that something of the world may give, one each time it is drawn from.</summary>
public sealed record LootList(int Id, int Times, IReadOnlyList<LootListEntry> Entries)
{
    public static IReadOnlyDictionary<int, LootList> All(string clientFolder)
    {
        Dictionary<int, (LootList List, HashSet<int> Lists)> read = GameTable.Open(clientFolder, TableId.LootList).Rows(Read, whole: true).ToDictionary(each => each.List.Id);
        Dictionary<int, LootList> all = [];
        foreach (int id in read.Keys)
            Open(id);
        return all;

        LootList? Open(int id)
        {
            if (all.TryGetValue(id, out LootList? known) || !read.TryGetValue(id, out var found))
                return known;
            all[id] = found.List;                        // so that a list inside itself ends somewhere
            return all[id] = found.Lists.Count == 0 ? found.List : found.List with
            {
                Entries = [.. found.List.Entries.Select((entry, at) => found.Lists.Contains(at) ? entry with { List = Open(entry.Item) } : entry)],
            };
        }
    }

    public IReadOnlyList<(int Item, int Quantity)> Draw(Random luck)
    {
        List<(int, int)> drawn = [];
        LootListEntry[] likely = [.. Entries.Where(entry => !entry.Always)];
        double all = Math.Max(1, likely.Sum(entry => entry.Rate));
        for (int time = 0; time < Times; time++)
        {
            double left = luck.NextDouble() * all;
            foreach (LootListEntry entry in Entries.Where(entry => entry.Always))
                drawn.AddRange(Take(entry, luck));
            if (likely.FirstOrDefault(entry => (left -= entry.Rate) < 0) is { Item: not 0 } drew)
                drawn.AddRange(Take(drew, luck));
        }

        return drawn;
    }

    /// <summary>What comes of an entry: so many of its item, or what its list gives, so many times.</summary>
    public static IEnumerable<(int Item, int Quantity)> Take(LootListEntry entry, Random luck)
    {
        int count = luck.Next(entry.Fewest, entry.Most + 1);
        return entry.List is { } list ? Enumerable.Range(0, count).SelectMany(_ => list.Draw(luck)).ToList() : entry.Item == 0 ? [] : [(entry.Item, count)];
    }

    private static (LootList List, HashSet<int> Lists) Read(RowReader row)
    {
        HashSet<int> lists = [];
        int at = 0;
        return (new LootList(row.Int(), Math.Max((short)1, row.Short()), row.Many(() => ReadEntry(row, lists, at++))), lists);
    }

    private static LootListEntry ReadEntry(RowReader row, HashSet<int> lists, int at)
    {
        row.Int();
        int item = row.Int();
        double rate = row.Double();
        int each = Math.Max((short)1, row.Short()), fewest = Math.Max((short)1, row.Short()), most = Math.Max(fewest, row.Short());
        row.Short();                                     // the prospecting it asks for, and how often it may come
        row.Short();
        if (row.Bool())
            lists.Add(at);
        return new LootListEntry(item, rate, each * fewest, each * most);
    }
}
