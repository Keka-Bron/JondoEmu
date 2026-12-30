namespace Jondo.Wakfu.Server.Data;

/// <summary>Where a way to travel leaves its passengers. It has the number of the element it is in the world.</summary>
public sealed record Station(int Id, int X, int Y, int? World = null)
{
    /// <summary>The client's own condition: for a zaap, of whoever goes to it; for a drago, of whoever leaves from it.</summary>
    public string Criterion { get; init; } = "";

    public static IEnumerable<Station> Zaaps(string clientFolder) =>
        Zaap.All(clientFolder).Select(zaap => new Station(zaap.Id, zaap.X, zaap.Y, zaap.World) { Criterion = zaap.Criterion });

    /// <summary>These never leave their world, so the table does not say which one it is.</summary>
    public static IEnumerable<Station> Dragos(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Drago).Rows(ReadDrago);

    private static Station ReadDrago(RowReader row)
    {
        var drago = new Station(row.Int(), row.Int(), row.Int());
        row.Int();                              // how it looks and is marked on the map
        row.Int();
        return drago with { Criterion = row.Text() };
    }

    public static IEnumerable<Station> Boats(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Boat).Rows(row => new Station(row.Int(), row.Int(), row.Int(), row.Int()));
}

/// <summary>Two boats that sail to each other, either way.</summary>
/// <param name="Criterion">What it asks of whoever sails.</param>
/// <param name="Shown">What it asks to be told of at all.</param>
public sealed record BoatLink(int Id, int From, int To, string Criterion, string Shown)
{
    public static IEnumerable<BoatLink> All(string clientFolder) => GameTable.Open(clientFolder, TableId.BoatLink).Rows(row => new BoatLink(row.Int(), row.Int(), row.Int(), row.Text(), row.Text()));

    public bool Joins(long one, long other) => From == one && To == other || From == other && To == one;
}
