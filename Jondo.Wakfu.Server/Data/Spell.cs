namespace Jondo.Wakfu.Server.Data;

/// <summary>Active spells are cast; passive ones work by being in the deck.</summary>
public enum SpellKind
{
    Active = 0,
    PassiveFromOne = 1,
    PassiveFromZero = 2,
}

/// <summary>What casting a spell takes and where it reaches; some conditions change it whole.</summary>
public sealed record CastRules
{
    /// <summary>What it costs, by what is paid with; what costs nothing is not here.</summary>
    public IReadOnlyDictionary<FighterStat, PerLevel> Costs { get; init; } = new Dictionary<FighterStat, PerLevel>();

    public PerLevel MinRange { get; init; }
    public PerLevel MaxRange { get; init; }

    /// <summary>Zero is no limit.</summary>
    public PerLevel PerTurn { get; init; }

    /// <summary>Zero is no limit.</summary>
    public int PerTarget { get; init; }

    /// <summary>Turns from a cast to the next one; -1 is once in a fight.</summary>
    public int Cooldown { get; init; }

    public bool NeedsSight { get; init; }
    public bool InLineOnly { get; init; }
    public bool RangeCanGrow { get; init; }
    public bool OnFreeCellOnly { get; init; }
    public bool OnItself { get; init; }
    public bool Diagonally { get; init; }

    public int Cost(FighterStat of, int level) => Costs.TryGetValue(of, out PerLevel cost) ? cost.Whole(level) : 0;
}

/// <summary>A spell as the client's own table has it.</summary>
public sealed record Spell(int Id, int MaxLevel, int Breed)
{
    public SpellKind Kind { get; init; }
    public Element Element { get; init; }

    /// <summary>The level of the character from which it is there.</summary>
    public int FromLevel { get; init; }

    /// <summary>Its place among the spells of its kind of the breed.</summary>
    public int Order { get; init; }

    public required CastRules Cast { get; init; }

    /// <summary>Conditions, in the client's criterion language, that change how it is cast; the last one met counts.</summary>
    public IReadOnlyList<(string Criterion, CastRules Cast)> OtherCasts { get; init; } = [];

    /// <summary>What has to hold for it to be cast at all.</summary>
    public string Criterion { get; init; } = "";

    /// <summary>What has to hold to have it; empty for the ones there from the start.</summary>
    public string LearnCriterion { get; init; } = "";

    /// <summary>Marks of the client: element 1 to 4, single target 8, area 9, close 10, far 11, through portals 12…</summary>
    public IReadOnlyList<int> Marks { get; init; } = [];

    /// <summary>What it does, in <see cref="TableId.StaticEffect"/>.</summary>
    public IReadOnlyList<int> Effects { get; init; } = [];

    public bool IsPassive => Kind != SpellKind.Active;

    /// <summary>LIGHT_SPELL of the client (fDk): it is of light, whatever its element says.</summary>
    public bool IsOfLight => Marks.Contains(17);

    internal static Spell Read(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // script of the animation
        row.Int();                                       // icon
        short maxLevel = row.Short(), breed = row.Short();
        int perTarget = row.Short();
        PerLevel perTurn = PerLevel.Read(row);
        int cooldown = row.Short();
        bool sight = row.Bool(), line = row.Bool();
        row.Bool();                                      // how the way to the target is looked for (fgy.a of the client); only the Charge of the Iop has it
        bool diagonally = row.Bool(), freeCell = row.Bool();
        row.Bool();                                      // not on the border of the board
        row.Bool();                                      // the way to the target has to be free
        row.Int();                                       // sort of target
        string criterion = row.Text();
        short fromLevel = row.Short();
        PerLevel action = PerLevel.Read(row), movement = PerLevel.Read(row), wakfu = PerLevel.Read(row);
        PerLevel far = PerLevel.Read(row), near = PerLevel.Read(row);
        row.Short();
        short element = row.Short();
        row.Short();                                     // length of the cast
        row.Short();                                     // what a fumble does
        short order = row.Short();
        string first = row.Text(), second = row.Text();
        sbyte kind = row.Byte();
        row.Bool();
        row.Bool();
        row.Bool();
        row.Byte();
        bool grows = row.Bool();
        row.Bool();
        row.Bool();
        row.Bool();
        bool itself = row.Bool();
        row.Bool();                                      // costs what the weapon in hand does
        int[] marks = row.Ints(), effects = row.Ints();

        Dictionary<FighterStat, PerLevel> costs = Costs(action, movement, wakfu);
        for (int left = row.Int(); left > 0; left--)
            costs[(FighterStat)row.Byte()] = OtherCost(row);
        for (int left = row.Int(); left > 0; left--)
        {
            row.Short();                                 // a table the client reads and never looks at
            row.Short();
            row.Ints();
        }

        var others = new (string, CastRules)[row.Int()];
        for (int at = 0; at < others.Length; at++)
            others[at] = (row.Text(), ReadOtherCast(row));

        return new Spell(id, maxLevel, breed)
        {
            Kind = (SpellKind)kind,
            Element = (Element)element,
            FromLevel = fromLevel,
            Order = order,
            Criterion = criterion,
            LearnCriterion = second.Length > 0 ? second : first,
            Marks = marks,
            Effects = effects,
            OtherCasts = others,
            Cast = new CastRules
            {
                Costs = costs, MinRange = near, MaxRange = far, PerTurn = perTurn, PerTarget = perTarget,
                Cooldown = cooldown, NeedsSight = sight, InLineOnly = line, RangeCanGrow = grows,
                OnFreeCellOnly = freeCell, OnItself = itself, Diagonally = diagonally,
            },
        };
    }

    private static CastRules ReadOtherCast(RowReader row)
    {
        row.Int();
        Dictionary<FighterStat, PerLevel> more = [];
        for (int left = row.Int(); left > 0; left--)
            more[(FighterStat)row.Int()] = OtherCost(row);
        Dictionary<FighterStat, PerLevel> costs = Costs(PerLevel.Read(row), PerLevel.Read(row), PerLevel.Read(row));
        foreach (var (of, cost) in more)
            costs[of] = cost;
        PerLevel near = PerLevel.Read(row), far = PerLevel.Read(row);
        bool sight = row.Bool(), line = row.Bool();
        row.Bool();                                      // how the way to the target is looked for
        bool grows = row.Bool();
        float cooldown = row.Float(), perTarget = row.Float();
        PerLevel perTurn = PerLevel.Read(row);
        bool diagonally = row.Bool(), freeCell = row.Bool();
        row.Bool();                                      // the way to the target has to be free
        return new CastRules
        {
            Costs = costs, MinRange = near, MaxRange = far, PerTurn = perTurn, PerTarget = (int)perTarget,
            Cooldown = (int)cooldown, NeedsSight = sight, InLineOnly = line, RangeCanGrow = grows,
            OnFreeCellOnly = freeCell, OnItself = row.Bool(), Diagonally = diagonally,
        };
    }

    private static PerLevel OtherCost(RowReader row) => new(row.Int(), row.Float());

    private static Dictionary<FighterStat, PerLevel> Costs(PerLevel action, PerLevel movement, PerLevel wakfu)
    {
        Dictionary<FighterStat, PerLevel> costs = [];
        if (action != default) costs[FighterStat.ActionPoints] = action;
        if (movement != default) costs[FighterStat.MovementPoints] = movement;
        if (wakfu != default) costs[FighterStat.WakfuPoints] = wakfu;
        return costs;
    }
}
