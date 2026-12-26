namespace Jondo.Wakfu.Server.Data;

/// <summary>Where something can be worn, by the client's numbers.</summary>
public enum WornAt
{
    Head = 0, Hair = 1, Face = 2, Shoulders = 3, Neck = 4, Chest = 5, Arms = 6, LeftHand = 7, RightHand = 8, Skirt = 9, Belt = 10,
    Trousers = 11, Legs = 12, Back = 13, Wing = 14, FirstWeapon = 15, SecondWeapon = 16, Accessory = 17, FirstBag = 18, SecondBag = 19,
    ThirdBag = 20, FourthBag = 21, Pet = 22, Costume = 23, Mount = 24,
}

/// <summary>What happens when somebody uses an item: learns a recipe, opens a bag, plays a game script…</summary>
public sealed record ItemAction(int Id, int Kind, bool Consumes, string Criterion, IReadOnlyList<string> Values);

/// <summary>A kind of item, as the client's own table has it.</summary>
public sealed record Item(int Id, int Type, int Level)
{
    /// <summary>The set it belongs to; 0 is none.</summary>
    public int Set { get; init; }

    /// <summary>What each use asks of who wears or uses it, one after another in the client's order: to equip, to use in a fight, in the world…</summary>
    public IReadOnlyList<string> Criteria { get; init; } = [];

    /// <summary>How many go together in one place.</summary>
    public int Stack { get; init; }

    public int ActionPoints { get; init; }
    public int MovementPoints { get; init; }
    public int WakfuPoints { get; init; }
    public int MinRange { get; init; }
    public int MaxRange { get; init; }
    public bool OnFreeCellOnly { get; init; }
    public bool InSightOnly { get; init; }
    public bool InLineOnly { get; init; }

    public IReadOnlyList<int> Properties { get; init; } = [];

    /// <summary>From 0, old, to 7, epic, by the client's numbers.</summary>
    /// <summary>Whom it is bound to as soon as somebody has it; 0 is nobody.</summary>
    public int Binding { get; init; }

    /// <summary>Whether it may go to another account.</summary>
    public bool CanBeTraded => Binding == 0;

    /// <summary>It belongs to whoever picked it up, and not even the others of its account can have it.</summary>
    public bool IsOfOneCharacter => Binding is 2 or 6;

    /// <summary>The first of the rarities that only come out of what is hard.</summary>
    public const int Legendary = 4;

    public int Rarity { get; init; }

    public const int Relic = 5, Epic = 7;

    /// <summary>How many sockets for runes it may turn out to have; 0 is never any.</summary>
    public int FewestSockets { get; init; }
    public int MostSockets { get; init; }

    /// <summary>The colours of its sockets when they are always the same.</summary>
    public IReadOnlyList<int> SocketPattern { get; init; } = [];

    /// <summary>What it does to who wears it, or to who is hit with it, in <see cref="TableId.StaticEffect"/>.</summary>
    public IReadOnlyList<int> Effects { get; init; } = [];
    public IReadOnlyList<ItemAction> Actions { get; init; } = [];

    internal static Item Read(RowReader row)
    {
        int id = row.Int(), set = row.Short();
        row.Int();                                       // pictures
        row.Int();
        row.Int();
        int level = row.Short();
        string[] criteria = row.Texts();
        int type = row.Int(), stack = row.Short();
        int action = row.Byte(), movement = row.Byte(), wakfu = row.Byte();
        int min = row.Int(), max = row.Int();
        bool free = row.Bool(), sight = row.Bool(), line = row.Bool();
        row.Bool();
        int rarity = row.Short();
        int binding = row.Byte();
        row.Text();                                      // when it is bound
        int[] properties = row.Ints();
        row.Byte();
        row.Byte();
        int fewest = row.Byte(), most = row.Byte();
        row.Float();
        row.Float();
        row.Byte();
        int[] effects = row.Ints();
        ItemAction[] actions = row.Many(() =>
        {
            int number = row.Int(), kind = row.Int();
            bool consumes = row.Bool();
            row.Bool();
            row.Bool();
            row.Bool();
            string criterion = row.Text();
            string[] values = row.Texts();
            row.Texts();
            return new ItemAction(number, kind, consumes, criterion, values);
        });
        if (row.Bool())                                  // a sublimation: where it goes
        {
            row.Byte();
            row.Bytes();
            row.Ints();
            row.Ints();
            row.Bool();
        }

        int[] pattern = [];
        if (row.Bool())                                  // the sockets it always comes with
        {
            row.Int();
            pattern = [.. row.Bytes().Select(colour => (int)colour)];
            row.Bool();
            row.Bool();
        }

        row.Many(() => 0);
        return new Item(id, type, level)
        {
            Set = set, Criteria = criteria, Stack = Math.Max(1, stack), ActionPoints = action, MovementPoints = movement, WakfuPoints = wakfu,
            MinRange = min, MaxRange = max, OnFreeCellOnly = free, InSightOnly = sight, InLineOnly = line, Properties = properties,
            Rarity = rarity, Binding = binding, FewestSockets = fewest, MostSockets = most, SocketPattern = pattern, Effects = effects, Actions = actions,
        };
    }
}

/// <summary>A family of items: hats, rings, two-handed swords…</summary>
/// <param name="Positions">Where one can be worn; none for what is not worn.</param>
/// <param name="Blocks">What else it leaves no room for, such as the other hand.</param>
public sealed record ItemType(int Id, int Parent, IReadOnlyList<WornAt> Positions, IReadOnlyList<WornAt> Blocks)
{
    internal static ItemType Read(RowReader row)
    {
        int id = row.Short(), parent = row.Short();
        row.Bool();
        row.Bool();
        string[] worn = row.Texts(), blocks = row.Texts();
        row.Bool();
        row.Bool();
        row.Short();
        return new ItemType(id, parent, Places(worn), Places(blocks));
    }

    private static WornAt[] Places(IEnumerable<string> names) =>
        [.. names.Select(name => Enum.Parse<WornAt>(name.Replace("BAG_1", "FirstBag").Replace("BAG_2", "SecondBag")
            .Replace("BAG_3", "ThirdBag").Replace("BAG_4", "FourthBag").Replace("_", ""), ignoreCase: true))];
}

/// <summary>Items that do more when several are worn together.</summary>
/// <param name="ByCount">What it does by how many of them there are.</param>
public sealed record ItemSet(int Id, IReadOnlyList<int> Items, IReadOnlyDictionary<int, int[]> ByCount)
{
    internal static ItemSet Read(RowReader row)
    {
        int id = row.Short();
        row.Int();
        int[] items = row.Ints();
        return new ItemSet(id, items, row.Many(() => (Count: row.Int(), Effects: row.Ints())).ToDictionary(each => each.Count, each => each.Effects));
    }
}

/// <summary>What a bag can hold: how many things, and of which families when it says.</summary>
public sealed record BagKind(int Id, int Size, int Order, IReadOnlyList<int> Types)
{
    internal static BagKind Read(RowReader row) => new(row.Int(), row.Short(), row.Int(), row.Ints());
}
