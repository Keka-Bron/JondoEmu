namespace Jondo.Wakfu.Server.Data;

/// <summary>What the monsters of some worlds leave besides their own, whichever they are.</summary>
/// <param name="Chance">That there is anything of it.</param>
/// <param name="Only">The worlds it is for; none is all of them but those in <paramref name="Except"/>.</param>
public sealed record WorldLoot(int Id, double Chance, int Fewest, int Most, IReadOnlyList<short> Only, IReadOnlyList<short> Except, LootList List)
{
    /// <summary>Whether it is there all the year, and not only at some feast.</summary>
    public bool Always { get; init; }

    public bool IsFor(long world, int level) => Always && level >= Fewest && level <= Most && (Only.Count == 0 ? !Except.Any(each => each == world) : Only.Any(each => each == world));

    public static IReadOnlyList<WorldLoot> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.WorldLootList).Rows(Read, whole: true)];

    private static WorldLoot Read(RowReader row)
    {
        int id = row.Int();
        double chance = row.Double();
        int fewest = row.Short(), most = row.Short();
        bool feast = row.Bool();
        int draws = Math.Max((short)1, row.Short());
        short[] only = row.Shorts(), except = row.Shorts();
        return new WorldLoot(id, chance, fewest, most, only, except, new LootList(id, draws, row.Many(() =>
        {
            int item = row.Int();
            double rate = row.Double();
            int each = Math.Max((short)1, row.Short());
            row.Short();                                 // the prospecting it asks for
            int least = Math.Max((short)1, row.Short()), best = Math.Max(least, row.Short());
            row.Short();                                 // and how often it may come
            row.Bool();
            return new LootListEntry(item, rate, each * least, each * best);
        }))) { Always = !feast };
    }
}
