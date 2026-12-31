namespace Jondo.Wakfu.Server.Data;

/// <summary>Where one way out of a teleporter leads, and what the client says it asks for.</summary>
public sealed record TeleporterExit(int Id, int X, int Y, int Altitude, int World, sbyte Direction)
{
    /// <summary>The client's own condition, in its script; empty lets anybody through.</summary>
    public string Criterion { get; init; } = "";

    /// <summary>The client leaves it out of its menu while the condition does not hold, instead of showing it in grey.</summary>
    public bool IsLeftOut { get; init; }

    /// <summary>How long the client itself waits before it asks to go through, in milliseconds.</summary>
    public short Delay { get; init; }

    /// <summary>What whoever goes that way needs, and whether it is taken from them; and what it costs.</summary>
    public int Item { get; init; }
    public short Quantity { get; init; }
    public bool TakesItem { get; init; }
    public short Kamas { get; init; }
}

/// <summary>A stair, a door, a boat: something that takes whoever uses it to one of its exits.</summary>
public sealed record Teleporter(int Id, IReadOnlyList<TeleporterExit> Exits)
{
    public static IReadOnlyDictionary<int, Teleporter> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Teleporter).Rows(Read, whole: true).ToDictionary(teleporter => teleporter.Id);

    private static Teleporter Read(RowReader row)
    {
        int id = row.Int();
        var exits = new TeleporterExit[row.Int()];
        for (int at = 0; at < exits.Length; at++)
            exits[at] = ReadExit(row);
        return new Teleporter(id, exits);
    }

    private static TeleporterExit ReadExit(RowReader row)
    {
        var exit = new TeleporterExit(row.Int(), row.Int(), row.Int(), row.Int(), row.Int(), row.Byte()) { Criterion = row.Text() };
        row.Int();                              // how it looks in the menu
        row.Int();                              // the particles of leaving
        exit = exit with { Delay = row.Short(), Item = row.Int(), Quantity = row.Short(), Kamas = row.Short(), TakesItem = row.Bool() };
        exit = exit with { IsLeftOut = row.Bool() };
        row.Bool();
        row.Int();
        row.Text();                             // the loading screen
        row.Int();
        row.Int();
        row.Int();
        return exit;
    }
}
