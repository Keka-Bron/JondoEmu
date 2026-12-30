namespace Jondo.Wakfu.Server.Data;

/// <summary>Something of the world that wants to be given things, and what it wants of each.</summary>
public sealed record Offering(int Id, int Kamas, IReadOnlyDictionary<int, int> Wants)
{
    public static IReadOnlyDictionary<int, Offering> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Offering).Rows(Read, whole: true).ToDictionary(offering => offering.Id);

    private static Offering Read(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // what the client calls doing it, and how it looks
        row.Short();                                     // how much there is room for
        row.Bool();
        int kamas = row.Int();
        var wants = row.Many(() =>
        {
            row.Int();
            return (Item: row.Int(), Quantity: row.Int());
        });
        row.Many(() => (row.Int(), row.Int(), row.Texts(), row.Text()));
        return new Offering(id, kamas, wants.GroupBy(each => each.Item).ToDictionary(same => same.Key, same => same.Sum(each => each.Quantity)));
    }
}
