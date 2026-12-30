namespace Jondo.Wakfu.Server.Data;

/// <summary>A zaap: the cell and the world where it stands.</summary>
public sealed record Zaap(int Id, int X, int Y, int World)
{
    /// <summary>What the client asks of whoever wants to come to it.</summary>
    public string Criterion { get; init; } = "";

    public static IReadOnlyList<Zaap> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.Zaap).Rows(Read)];

    private static Zaap Read(RowReader row)
    {
        var zaap = new Zaap(row.Int(), row.Int(), row.Int(), row.Int());
        row.Int();                              // how it looks and is marked on the map
        row.Int();
        row.Byte();
        row.Bool();                             // known from the start
        return zaap with { Criterion = row.Text() };
    }
}
