namespace Jondo.Wakfu.Server.Data;

/// <summary>A zaap: the cell and the world where it stands.</summary>
public sealed record Zaap(int Id, int X, int Y, int World)
{
    public static IReadOnlyList<Zaap> All(string clientFolder) =>
        [.. GameTable.Open(clientFolder, TableId.Zaap).Rows(row => new Zaap(row.Int(), row.Int(), row.Int(), row.Int()))];
}
