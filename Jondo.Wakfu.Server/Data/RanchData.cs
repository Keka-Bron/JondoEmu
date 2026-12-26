namespace Jondo.Wakfu.Server.Data;

/// <summary>An island of a ranch: the squares of 18 by 18 cells of its world that it takes.</summary>
/// <param name="Paddocks">How many paddocks fit in it.</param>
public sealed record RanchSector(int Id, IReadOnlySet<(int X, int Y)> Squares, int Paddocks)
{
    public bool Has(int x, int y) => Squares.Contains(((int)Math.Floor(x / (double)World.MapBlock.Side), (int)Math.Floor(y / (double)World.MapBlock.Side)));

    public IEnumerable<(int X, int Y)> Cells => Squares.SelectMany(square => Enumerable.Range(0, World.MapBlock.Side * World.MapBlock.Side)
        .Select(cell => (square.X * World.MapBlock.Side + cell % World.MapBlock.Side, square.Y * World.MapBlock.Side + cell / World.MapBlock.Side)));
}

/// <summary>A bridge that can be built between two islands.</summary>
public sealed record RanchBridgeKind(int Id, int Look, int X, int Y);

/// <summary>One of the ranches that an account may have (the client's RANCH_BIOME table).</summary>
/// <param name="X">Where one comes into it.</param>
/// <param name="Needs">What it asks of whoever goes in: its key.</param>
public sealed record RanchKind(int Id, long World, int X, int Y, IReadOnlyList<RanchSector> Sectors, IReadOnlyList<RanchBridgeKind> Bridges, string Needs)
{
    /// <summary>Its place among the others in the menu of a door.</summary>
    public int Order { get; init; }

    private const int Built = 1;

    public static IReadOnlyDictionary<int, RanchKind> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.RanchBiome).Rows(Read, whole: true).ToDictionary(ranch => ranch.Id);

    private static RanchKind Read(RowReader row)
    {
        int id = row.Int();
        long world = row.Long();
        int x = row.Int(), y = row.Int();
        RanchSector[] sectors = row.Many(() =>
        {
            int sector = row.Int();
            HashSet<(int, int)> squares = [.. row.Many(() => (row.Int(), row.Int()))];
            return new RanchSector(sector, squares, row.Int());
        });
        RanchBridgeKind[] bridges = row.Many(() =>
        {
            int bridge = row.Int();
            int look = row.Many(() => (State: row.Byte(), Look: row.Int())).FirstOrDefault(each => each.State == Built).Look;
            int column = row.Int(), line = row.Int();
            row.Byte();
            row.Many(() => (row.Int(), row.Int()));
            return new RanchBridgeKind(bridge, look, column, line);
        });
        string needs = row.Bool() ? row.Text() : "";
        string open = row.Bool() ? row.Text() : "";
        return new RanchKind(id, world, x, y, sectors, bridges, needs.Length > 0 ? needs : open) { Order = row.Int() };
    }
}

/// <summary>Something that can be put in a building: food or water.</summary>
/// <param name="Slot">Its number among what the building takes.</param>
/// <param name="Order">What sort it is of, and how good: see <see cref="Diet"/> and <see cref="Quality"/>.</param>
public sealed record RanchSupply(int Slot, int Item, int Most, int Order)
{
    /// <summary>The traits of the creatures that eat each of the six sorts of food, in the order of the feeders.</summary>
    private static readonly int[] Diets = [4, 3, 5, 7, 6, 8];

    public int Diet => Diets[(Order - 1) % Diets.Length];

    /// <summary>0 for the common food, 1 for the superior and 2 for the premium.</summary>
    public int Quality => (Order - 1) / Diets.Length;
}

/// <summary>What a building does for the creatures of its paddock.</summary>
public sealed record RanchEffect(int Trait, int Value, string When);

/// <summary>Something to use that a look of a building has, from the cell it is put on.</summary>
public readonly record struct RanchPart(int Model, int X, int Y, int Altitude);

/// <summary>One of the looks of a building: the shape it has in each of the ways it can be turned, or joined to others.</summary>
public sealed record RanchBuildingVersion(int Id, IReadOnlyDictionary<int, int> Turned, IReadOnlyDictionary<int, int> Joined, IReadOnlyList<RanchEffect> Effects)
{
    /// <summary>What there is to use in it, for each way of being turned or joined.</summary>
    public required IReadOnlyDictionary<(bool Joined, int Value), IReadOnlyList<RanchPart>> Parts { get; init; }

    /// <summary>The way it looks among others of its sort: of those it has with a side for each of them, the one with the fewest.</summary>
    public int JointFor(int others) => Joined.Keys.Where(key => (~key & others) == 0).OrderBy(key => int.PopCount(key)).ThenBy(key => key).FirstOrDefault();

    public int? ShapeOf(bool joined, int value) => (joined ? Joined : Turned).TryGetValue(value, out int shape) ? shape : null;
}

/// <summary>A building of the ranches (the client's RANCH_BUILDING table).</summary>
/// <param name="Fence">The sort of fence it is, if it is one.</param>
/// <param name="Only">The ranches it can be in; none for all of them.</param>
public sealed record RanchBuilding(int Id, int Category, IReadOnlyList<RanchBuildingVersion> Versions, IReadOnlyList<RanchSupply> Supplies, int First, int? Fence, IReadOnlyList<int> Only)
{
    /// <summary>The categories of the client that matter to the creatures.</summary>
    public const int Kennel = 1, Feeder = 33, Trough = 34;

    public static IReadOnlyDictionary<int, RanchBuilding> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.RanchBuilding).Rows(Read, whole: true).ToDictionary(building => building.Id);

    /// <summary>The look it has when it holds something: that of the order of what it holds.</summary>
    /// <param name="slot">What it holds; below 0 for nothing.</param>
    public RanchBuildingVersion VersionFor(int slot = -1) =>
        (Supplies.FirstOrDefault(supply => supply.Slot == slot) is { } held ? Versions.FirstOrDefault(version => version.Id == held.Order) : null) ?? Versions.First(version => version.Id == First);

    private static RanchBuilding Read(RowReader row)
    {
        int id = row.Int(), category = row.Int();
        RanchBuildingVersion[] versions = row.Many(() =>
        {
            Dictionary<(bool, int), IReadOnlyList<RanchPart>> parts = [];
            return new RanchBuildingVersion(row.Int(), Shapes(row, joined: false, parts), Shapes(row, joined: true, parts), row.Many(() =>
            {
                row.Int();
                int trait = row.Int();
                row.Int();
                return new RanchEffect(trait, row.Short(), row.Text());
            })) { Parts = parts };
        });
        RanchSupply[] supplies = row.Many(() => new RanchSupply(row.Int(), row.Int(), row.Int(), row.Int()));
        int first = row.Bool() ? row.Int() : versions[0].Id;
        int? fence = row.Bool() ? row.Int() : null;
        row.Many(() =>
        {
            row.Int();
            row.Int();
            row.Texts();
            row.Text();
            row.Int();
            row.Int();
            row.Byte();
            row.Int();
            return row.Byte();
        });
        int[] only = row.Ints();
        if (row.Bool())
            row.Int();
        return new RanchBuilding(id, category, versions, supplies, first, fence, only);
    }

    private static Dictionary<int, int> Shapes(RowReader row, bool joined, Dictionary<(bool, int), IReadOnlyList<RanchPart>> parts) => row.Many(() =>
    {
        int turn = row.Int(), shape = row.Int();
        parts[(joined, turn)] = row.Many(() =>
        {
            var part = new RanchPart(row.Int(), row.Byte(), row.Byte(), row.Byte());
            foreach (Action skip in new Action[] { () => row.Short(), () => row.Byte(), () => row.Byte(), () => row.Int(), () => row.Short(), () => row.Byte(), () => row.Byte() })
                if (row.Bool())
                    skip();
            row.Byte();
            return part;
        });
        return (turn, shape);
    }).ToDictionary(each => each.turn, each => each.shape);
}

/// <summary>Something that a player does with a creature.</summary>
/// <param name="Label">What the client calls it, by the number of its label.</param>
/// <param name="Item">What it takes, if anything.</param>
public sealed record RanchCare(int Id, int Label, int Milliseconds, int Item, int Quantity);

/// <summary>Something that a creature does on its own.</summary>
/// <param name="Sort">0 nothing, 1 walks, 3 with a player, 4 eats, 5 drinks, 6 plays with another, 7 fights, 8 with a building, 9 alone, 10 sleeps.</param>
public sealed record RanchBehaviour(int Id, int Sort);

/// <summary>A creature that can be bred (the client's RANCH_MONSTER table).</summary>
/// <param name="Cycle">How long it takes to give something, in seconds.</param>
/// <param name="LootList">What it may give.</param>
/// <param name="Traits">What it eats and how it is outside.</param>
public sealed record RanchCreature(int Id, int Breed, int Cycle, int LootList, int Family, IReadOnlyList<RanchCare> Cares, IReadOnlyList<RanchBehaviour> Behaviours, IReadOnlyList<int> Traits)
{
    public static IReadOnlyDictionary<int, RanchCreature> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.RanchMonster).Rows(Read, whole: true).ToDictionary(creature => creature.Id);

    private static RanchCreature Read(RowReader row) => new(row.Int(), row.Int(), row.Int(), row.Int(), row.Int(),
        row.Many(() =>
        {
            int id = row.Int();
            row.Int();
            int label = row.Int();
            row.Text();
            int time = row.Int();
            row.Byte();
            int item = row.Int(), quantity = row.Int();
            row.Int();
            row.Byte();
            return new RanchCare(id, label, time, item, quantity);
        }),
        row.Many(() =>
        {
            int id = row.Int();
            row.Int();
            int sort = row.Short();
            row.Int();
            row.Byte();
            return new RanchBehaviour(id, sort);
        }),
        row.Ints());
}
