namespace Jondo.Wakfu.Server.Data;

/// <summary>Something to use that a building of a haven world has, from its first cell.</summary>
public readonly record struct HavenPart(int Model, int X, int Y, short Altitude);

/// <summary>What a building does for its haven world, by the client's own numbers.</summary>
public enum HavenBoon
{
    FasterBuilding = 4,
    MuchFasterBuilding = 5,
    FirstHouse = 6,
    SecondHouse = 7,
    ThirdHouse = 8,
    FirstManor = 9,
    SecondManor = 10,
    FewerKamas = 14,
    MuchFewerKamas = 15,
    FewerResources = 16,
    MuchFewerResources = 17,
}

/// <summary>A building of the haven worlds at one moment of its life: being built, or done.</summary>
/// <param name="Entry">What it is in the catalogue.</param>
/// <param name="Brings">How many workers it brings, and <paramref name="Keeps"/> how many it keeps busy.</param>
/// <param name="Look">Its shape with its own front.</param>
/// <param name="Decoration">Whether it is only there to be looked at: it is done at once, and fits in the empty cells of others.</param>
public sealed record HavenBuildingKind(int Id, int Entry, int Kamas, int Resources, int Brings, int Keeps, int Look, bool CanBeDestroyed, bool Decoration)
{
    public IReadOnlyList<HavenPart> Parts { get; init; } = [];

    /// <summary>The shape it has with each of the fronts that can be put on it, by their items.</summary>
    public IReadOnlyDictionary<int, int> Skins { get; init; } = new Dictionary<int, int>();
    public IReadOnlyList<HavenBoon> Boons { get; init; } = [];

    public int LookWith(int skin) => Skins.GetValueOrDefault(skin, Look);
}

/// <summary>What a building becomes.</summary>
/// <param name="Takes">How long it needs; null when the guild has to pay for it.</param>
public sealed record HavenEvolution(int From, int To, TimeSpan? Takes);

/// <summary>What the guild chooses from.</summary>
/// <param name="Type">What others ask for when they need it.</param>
/// <param name="CanBeBought">Whether it can be built anew; the others only come from another building.</param>
/// <param name="Most">How many there can be; none or less is as many as one likes.</param>
/// <param name="Needs">How many of which types have to be there, and done.</param>
public sealed record HavenCatalogEntry(int Id, int Type, bool CanBeBought, int Most, IReadOnlyList<(int Type, int Count)> Needs);

/// <summary>All that can be put in a haven world, as the client's tables have it.</summary>
public sealed class HavenCatalog
{
    /// <summary>A guild hall does for those of the levels below it, by the types of the client's own code.</summary>
    private const int FirstHall = 12, LastHall = 15;

    private readonly IReadOnlyDictionary<int, HavenBuildingKind> _kinds;
    private readonly IReadOnlyDictionary<int, HavenCatalogEntry> _entries;
    private readonly Dictionary<int, HavenEvolution> _evolutions;
    private readonly HashSet<int> _begun;

    public HavenCatalog(string clientFolder)
    {
        _entries = GameTable.Open(clientFolder, TableId.HavenCatalog).Rows(ReadEntry, whole: true).ToDictionary(entry => entry.Id);
        _kinds = GameTable.Open(clientFolder, TableId.HavenBuilding).Rows(ReadBuilding, whole: true)
            .Concat(GameTable.Open(clientFolder, TableId.HavenDecoration).Rows(ReadDecoration, whole: true))
            .Where(kind => _entries.ContainsKey(kind.Entry)).ToDictionary(kind => kind.Id);                  // the others have been given up, and most have not even a look
        _evolutions = GameTable.Open(clientFolder, TableId.HavenEvolution).Rows(ReadEvolution, whole: true).ToDictionary(each => each.From);
        _begun = [.. _evolutions.Values.Where(each => _kinds.ContainsKey(each.To) && _kinds.GetValueOrDefault(each.From)?.Entry == _kinds[each.To].Entry).Select(each => each.To)];
    }

    public IReadOnlyCollection<HavenBuildingKind> Kinds => [.. _kinds.Values];

    public HavenBuildingKind? Kind(int id) => _kinds.GetValueOrDefault(id);

    public HavenCatalogEntry EntryOf(HavenBuildingKind kind) => _entries[kind.Entry];

    /// <summary>What a building becomes next; null when it is the last.</summary>
    public HavenEvolution? Next(int kind) => _evolutions.GetValueOrDefault(kind);

    /// <summary>Whether it is how a thing of the catalogue begins.</summary>
    public bool IsBeginning(HavenBuildingKind kind) => !_begun.Contains(kind.Id);

    /// <summary>Whether it is as it has to be to count for others, and to be raised.</summary>
    public bool IsDone(HavenBuildingKind kind) => Next(kind.Id)?.Takes is null;

    /// <summary>The last thing it can become: all that end the same are counted together.</summary>
    public int EndOf(int kind)
    {
        while (Next(kind) is { } next)
            kind = next.To;
        return kind;
    }

    public bool DoesFor(HavenBuildingKind kind, int type) =>
        EntryOf(kind).Type is var own && (own == type || own is >= FirstHall and <= LastHall && type >= FirstHall && type <= own);

    private static HavenBuildingKind ReadBuilding(RowReader row)
    {
        int id = row.Int(), entry = row.Short(), kamas = row.Int(), resources = row.Int(), brings = row.Byte(), keeps = row.Byte(), look = row.Int();
        bool canBeDestroyed = row.Bool();
        HavenPart[] parts = row.Many(() =>
        {
            row.Int();
            return new HavenPart(row.Int(), row.Byte(), row.Byte(), row.Byte());
        });
        Dictionary<int, int> skins = row.Many(() => (Item: row.Int(), Look: row.Int())).ToDictionary(each => each.Item, each => each.Look);
        row.Ints();                                      // what it does for the members of the guild
        return new HavenBuildingKind(id, entry, kamas, resources, brings, keeps, look, canBeDestroyed, Decoration: false)
        {
            Parts = parts, Skins = skins, Boons = [.. row.Ints().Select(boon => (HavenBoon)boon)],
        };
    }

    private static HavenBuildingKind ReadDecoration(RowReader row)
    {
        int id = row.Int(), entry = row.Short(), kamas = row.Int(), resources = row.Int();
        return new HavenBuildingKind(id, entry, kamas, resources, 0, 0, row.Int(), CanBeDestroyed: true, Decoration: true);
    }

    private static HavenCatalogEntry ReadEntry(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // its order in the list of the client
        int type = row.Int();
        row.Int();                                       // and the page it is on
        bool canBeBought = row.Bool();
        int most = row.Short();
        row.Bool();
        row.Int();                                       // the sound of it
        return new HavenCatalogEntry(id, type, canBeBought, most, row.Many(() => (row.Int(), row.Int())));
    }

    private static HavenEvolution ReadEvolution(RowReader row)
    {
        row.Int();
        row.Short();
        int from = row.Int(), to = row.Int();
        long takes = row.Long();
        row.Byte();
        return new HavenEvolution(from, to, takes < 0 ? null : TimeSpan.FromMilliseconds(takes));
    }
}
