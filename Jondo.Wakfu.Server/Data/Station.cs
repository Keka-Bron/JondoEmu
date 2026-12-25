namespace Jondo.Wakfu.Server.Data;

/// <summary>Where a way to travel leaves its passengers. It has the number of the element it is in the world.</summary>
public sealed record Station(int Id, int X, int Y, int? World = null)
{
    public static IEnumerable<Station> Zaaps(string clientFolder) =>
        Zaap.All(clientFolder).Select(zaap => new Station(zaap.Id, zaap.X, zaap.Y, zaap.World));

    /// <summary>These never leave their world, so the table does not say which one it is.</summary>
    public static IEnumerable<Station> Dragos(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Drago).Rows(row => new Station(row.Int(), row.Int(), row.Int()));

    public static IEnumerable<Station> Boats(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Boat).Rows(row => new Station(row.Int(), row.Int(), row.Int(), row.Int()));
}
