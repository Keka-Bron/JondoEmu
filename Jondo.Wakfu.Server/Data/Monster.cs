namespace Jondo.Wakfu.Server.Data;

/// <summary>A spell a monster has; at the level of the monster unless it says one.</summary>
public readonly record struct MonsterSpell(int Spell, int Level)
{
    public int At(int monsterLevel) => Level < 0 ? monsterLevel : Level;
}

/// <summary>Where alone something is left, by the client's list of conditions.</summary>
[Flags]
public enum DropPlace
{
    Anywhere = 0,
    InDungeon = 1,
    OutOfDungeons = 2,
    OutOfRifts = 4,

    /// <summary>In a dungeon, by those who are there at its level.</summary>
    Competitive = 8,
}

/// <summary>What a monster may leave and how often, from 0 to 1.</summary>
/// <param name="Stasis">The least it takes, as with the score.</param>
/// <param name="Stele">Only as one of the winnings of a stele.</param>
public readonly record struct MonsterDrop(int Item, double Rate, int Fewest = 1, int Most = 1, int Stasis = 0, bool Stele = false, DropPlace Only = DropPlace.Anywhere, int Score = 0)
{
    /// <summary>How many times it is tried in a fight, among all who win it; 0 is once for each of them.</summary>
    public int Tries { get; init; }

    /// <summary>The most that come of all the tries of a fight; 0 is no end.</summary>
    public int Limit { get; init; }

    /// <summary>Whether the item is a list to draw from.</summary>
    public bool IsList { get; init; }

    /// <summary>The prospecting it asks for.</summary>
    public int Prospecting { get; init; }

    /// <summary>Whether it asks for something more, of which the client only knows that there is something ("m_hasComplexCriterion").</summary>
    public bool Conditional { get; init; }
}

/// <summary>What one can get of a monster that is about in the world.</summary>
/// <param name="Craft">The craft it is for, and at which level of it.</param>
/// <param name="LootList">What it gives.</param>
/// <param name="Milliseconds">How long it takes.</param>
/// <param name="Ratio">The experience of it.</param>
/// <param name="When">What the client asks for before it lets one.</param>
public readonly record struct MonsterCollect(int Id, int Craft, int Level, int LootList, int Milliseconds, float Ratio, string When)
{
    /// <summary>Whether it wants the monster dead.</summary>
    public bool Dead => When.TrimStart().StartsWith("IsDead", StringComparison.Ordinal);

    /// <summary>Whether one can get it of a monster that is about, or of its body: what asks for nothing is there in both.</summary>
    public bool IsOf(bool body) => Dead ? body : !body || !When.Contains("IsDead", StringComparison.Ordinal);
}

/// <summary>Something its client offers to do with it, talking for one, and when it does.</summary>
/// <param name="Near">Whether the client walks up to it first; if not, it asks for it from wherever the player is.</param>
public readonly record struct MonsterAction(int Id, int Kind, string When, bool Near)
{
    /// <summary>Those that a script or a conversation answers.</summary>
    public const int Script = 1, Talk = 4;
}

/// <summary>A kind of monster, as the client's own table has it.</summary>
public sealed record Monster(int Id, int Family, int MinLevel, int MaxLevel)
{
    private const int CannotBeAttacked = 13, Ultimate = 49;

    /// <summary>What it has at its lowest level.</summary>
    /// <summary>The level of those that are as strong as whoever they meet.</summary>
    public const int OfAnyLevel = 999;

    public int Health { get; init; }
    public int WakfuPoints { get; init; }
    public int ActionPoints { get; init; }
    public int MovementPoints { get; init; }

    /// <summary>Everything it has at its lowest level and what each level over it adds.</summary>
    public IReadOnlyDictionary<FighterStat, PerLevel> Characteristics { get; init; } = new Dictionary<FighterStat, PerLevel>();

    /// <summary>How many ordinary monsters of its level it is worth.</summary>
    public float ExperienceFactor { get; init; }

    public IReadOnlyList<MonsterSpell> Spells { get; init; } = [];
    public IReadOnlyList<MonsterDrop> Drops { get; init; } = [];


    /// <summary>Whether its body stays on the ground.</summary>
    public bool LeavesBody { get; init; }

    /// <summary>What trappers get of it.</summary>
    public IReadOnlyList<MonsterCollect> Collects { get; init; } = [];

    public IReadOnlyList<MonsterAction> Actions { get; init; } = [];

    /// <summary>What it is like in a fight (28 can be thrown…) and in the world (8 does not attack, 13 cannot be attacked…).</summary>
    public IReadOnlyList<int> FightProperties { get; init; } = [];
    public IReadOnlyList<int> WorldProperties { get; init; } = [];

    /// <summary>What sort of its family it is, by the client's numbers.</summary>
    public MonsterRank Rank { get; init; }

    /// <summary>The states it is always in: three numbers for each, the state, its level and a mark.</summary>
    public IReadOnlyList<short> States { get; init; } = [];

    /// <summary>How it walks and runs, by the client's numbers: 1 is 300 ms a cell, 2 is 600, 3 is 1000 and 4 is 1200.</summary>
    public int WalkSpeed { get; init; }
    public int RunSpeed { get; init; }

    /// <summary>Its number among the pictures that move.</summary>
    public int Look { get; init; }
    public int Height { get; init; }

    /// <summary>How many cells it takes on each side of its own: the big ones are a square of nine or more.</summary>
    public int Radius { get; init; }

    /// <summary>Whether it is an ultimate boss: no sidekick comes to a fight with one, by what the client says of them.</summary>
    internal bool IsUltimate => WorldProperties.Contains(Ultimate);

    public bool CanBeAttacked => !WorldProperties.Contains(CannotBeAttacked);

    public int At(FighterStat of, int level) =>
        Characteristics.TryGetValue(of, out PerLevel value) ? (int)value.Base + (int)((level - MinLevel) * (double)value.Step) : 0;

    public long ExperienceAt(int level) => (long)Math.Round(Experience.OfMonster(level) * (double)ExperienceFactor);

    public static IReadOnlyDictionary<int, Monster> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Monster).Rows(Read, whole: true).ToDictionary(monster => monster.Id);

    /// <summary>The numbers of a row in its order, null for the ones the client does not use.</summary>
    private static readonly FighterStat?[] Early =
    [
        FighterStat.Health, FighterStat.WakfuPoints, FighterStat.ActionPoints, FighterStat.MovementPoints,
        FighterStat.Range, FighterStat.Initiative, null, FighterStat.Block, FighterStat.Willpower,
        FighterStat.CriticalHit, null, null,
    ];

    private static readonly FighterStat?[] Late =
    [
        FighterStat.Lock, FighterStat.FireMastery, FighterStat.WaterMastery, FighterStat.EarthMastery,
        FighterStat.AirMastery, FighterStat.FireResistance, FighterStat.WaterResistance,
        FighterStat.EarthResistance, FighterStat.AirResistance, FighterStat.Dodge,
    ];

    private static Monster Read(RowReader row)
    {
        var monster = new Monster(row.Int(), row.Int(), row.Short(), row.Short()) { ExperienceFactor = row.Float() };
        row.Float();

        int[] early = Numbers(row, Early.Length);
        int knockOut = row.Int();
        float[] earlySteps = Steps(row, Early.Length);
        Numbers(row, 3);
        int[] late = Numbers(row, Late.Length);
        Numbers(row, 3);
        row.Float();
        float[] lateSteps = Steps(row, Late.Length);
        Steps(row, 3);

        Dictionary<FighterStat, PerLevel> all = new() { [FighterStat.KnockOutTurns] = new PerLevel(knockOut, 0) };
        Keep(all, Early, early, earlySteps);
        Keep(all, Late, late, lateSteps);

        bool body = row.Bool();
        row.Short();
        row.Short();
        row.Short();
        int radius = row.Int();
        int[] fight = row.Ints(), world = row.Ints();
        short[] states = row.Shorts();
        MonsterSpell[] spells = row.Many(() => new MonsterSpell(row.Int(), row.Int()));
        row.Byte();                                      // its rank
        short walk = row.Short(), run = row.Short();
        row.Short();                                     // how far it strays and sees
        row.Short();
        MonsterAction[] actions = row.Many(() => Action(row));
        MonsterCollect[] collects = row.Many(() => Harvest(row));
        row.Many(() => (row.Int(), row.Int(), row.Int(), row.Bool()));
        row.Many(() => (row.Int(), row.Int(), row.Int()));
        row.Int();
        row.Short();
        row.Int();
        MonsterDrop[] drops = row.Many(() => Drop(row));
        int height = row.Int();
        row.Int();
        row.Ints();
        row.Many(() => (row.Text(), row.Texts()));
        row.Many(() => (row.Int(), row.Int()));
        row.Many(() => (row.Byte(), row.Text()));
        int look = row.Int();
        row.Int();
        row.Text();
        var rank = (MonsterRank)row.Int();

        return monster with
        {
            Health = early[0], WakfuPoints = early[1], ActionPoints = early[2], MovementPoints = early[3],
            Characteristics = all, Spells = spells, Drops = drops, Collects = collects, Actions = actions, FightProperties = fight, WorldProperties = world,
            LeavesBody = body, States = states, WalkSpeed = walk, RunSpeed = run, Look = look, Height = height, Rank = rank, Radius = radius,
        };
    }

    private static int[] Numbers(RowReader row, int count)
    {
        var numbers = new int[count];
        for (int at = 0; at < count; at++)
            numbers[at] = row.Int();
        return numbers;
    }

    private static float[] Steps(RowReader row, int count)
    {
        var steps = new float[count];
        for (int at = 0; at < count; at++)
            steps[at] = row.Float();
        return steps;
    }

    private static void Keep(
        Dictionary<FighterStat, PerLevel> all, FighterStat?[] names, int[] bases, float[] steps)
    {
        for (int at = 0; at < names.Length; at++)
            if (names[at] is { } name)
                all[name] = new PerLevel(bases[at], steps[at]);
    }

    /// <summary>What a player may do with it besides fighting it.</summary>
    private static MonsterAction Action(RowReader row)
    {
        int id = row.Int(), kind = row.Byte();
        string when = row.Text();
        row.Bool();
        var action = new MonsterAction(id, kind, when, row.Bool());
        row.Int();
        row.Bool();
        row.Int();
        row.Int();
        return action;
    }

    private static MonsterCollect Harvest(RowReader row)
    {
        int id = row.Int(), craft = row.Int(), level = row.Int();
        row.Int();                                       // what the player seems to do
        string when = row.Text();
        float ratio = row.Float();
        int list = row.Int(), milliseconds = row.Int();
        row.Int();                                       // what it shows that it gives
        row.Many(() => (row.Int(), row.Short(), row.Short()));
        row.Bool();
        return new MonsterCollect(id, craft, level, list, milliseconds, ratio, when);
    }

    private static MonsterDrop Drop(RowReader row)
    {
        int item = row.Int();
        int tries = row.Byte(), min = row.Short(), max = row.Short(), limit = row.Short();
        bool list = row.Bool();
        int prospecting = row.Short();
        double rate = row.Double();
        var conditions = row.Ints();
        bool more = row.Bool();
        var drop = new MonsterDrop(item, rate, Math.Max(1, min), Math.Max(1, Math.Max(min, max)))
        {
            Tries = tries, Limit = limit, IsList = list, Prospecting = prospecting, Conditional = more,
        };
        for (int i = 0; i + 1 < conditions.Length; i += 2)
            drop = conditions[i] switch                  // 6, not known yet, and 8, of the Neo servers, are in no row
            {
                0 => drop with { Only = drop.Only | DropPlace.InDungeon },
                1 => drop with { Only = drop.Only | DropPlace.OutOfDungeons },
                2 => drop with { Only = drop.Only | DropPlace.OutOfRifts },
                3 => drop with { Stasis = conditions[i + 1] },
                4 => drop with { Score = conditions[i + 1] },
                5 => drop with { Stele = true },
                7 => drop with { Only = drop.Only | DropPlace.Competitive },
                _ => drop,
            };
        return drop;
    }
}

/// <summary>The sorts of monsters of the client's encyclopaedia.</summary>
public enum MonsterRank : byte
{
    Common = 0,
    Dominant = 1,
    Archmonster = 2,
    Boss = 3,
    UltimateBoss = 4,
    Intervention = 5,
    Quest = 6,
    Challenge = 7,
    Season = 8,
    Person = 9,
}
