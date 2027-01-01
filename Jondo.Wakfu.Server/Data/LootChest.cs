namespace Jondo.Wakfu.Server.Data;

/// <summary>A chest of the world: how often it opens, and what it asks for.</summary>
/// <param name="Rest">In seconds, until it can be opened again; below zero, never.</param>
/// <param name="Item">What it takes to open it; 0 is nothing.</param>
/// <param name="Lasts">How many seconds somebody is busy with it, with a gesture of its own, before it gives anything.</param>
public sealed record LootChest(int Id, int Rest, int Kamas, int Item, int Quantity, bool TakesIt, int Lasts, string When)
{
    public static IReadOnlyDictionary<int, LootChest> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.LootChest).Rows(Read, whole: true).ToDictionary(chest => chest.Id);

    private static LootChest Read(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // how one seems to open it
        int rest = row.Int(), kamas = row.Int(), item = row.Int(), quantity = row.Int();
        bool takes = row.Bool();
        row.Int();                                       // how many times it gives before it rests
        row.Bool();
        return new LootChest(id, rest, kamas, item, quantity, takes, row.Int(), row.Text());
    }
}
