namespace Jondo.Wakfu.Server.Data;

/// <summary>On whom an effect falls: every mark set has to hold. Read in the client's own check of a target.</summary>
[Flags]
public enum EffectTargets : long
{
    Anybody = 0,

    /// <summary>Without it an effect falls on whoever fits, wherever it is.</summary>
    InArea = 1L << 0,

    Caster = 1L << 1,
    Allies = 1L << 2,
    Enemies = 1L << 3,
    NotSummoned = 1L << 5,
    EffectArea = 1L << 6,
    Players = 1L << 4,
    OtherAllies = 1L << 7,
    NotCaster = 1L << 8,
    KnockedOut = 1L << 14,
    Monsters = 1L << 41,
    Summoned = 1L << 44,
    Fighter = 1L << 47,

    /// <summary>What nobody in a fight is for now: an area, a summon, somebody knocked out…</summary>
    OnlySomethingElse = EffectArea | KnockedOut | Summoned | 1L << 9 | 1L << 10 | 1L << 12 | 1L << 40 | 1L << 42 | 1L << 43 | 1L << 45
        | 1L << 46 | 1L << 48,
}

/// <summary>The shape of the cells an effect reaches, by the client's numbers.</summary>
public enum AreaShape
{
    Point = 1,
    Circle = 2,
    Cross = 3,
    T = 4,
    Ring = 5,
    Rectangle = 6,
    RectangleRing = 7,
    FreeCells = 8,
    InvertedT = 9,
    DirectedRectangle = 10,
    DiagonalCross = 11,
    CrossRing = 12,
    Cone = 13,
    InvertedCone = 14,
    Nothing = 32767,
}

/// <summary>One thing that a spell, a state or another effect does.</summary>
/// <param name="Action">What is done, by the numbers of <c>wakfu/map/effect_actions.tsv</c>.</param>
/// <param name="Parent">The spell, state or effect it belongs to.</param>
public sealed record SpellEffect(int Id, int Action, int Parent)
{
    /// <summary>SPELL, STATE, GROUP (of another effect), AREA, ITEM_EQUIP…</summary>
    public string ParentKind { get; init; } = "";

    public AreaShape Area { get; init; }
    public IReadOnlyList<int> AreaSize { get; init; } = [];

    public EffectTargets Targets { get; init; }

    /// <summary>True for what happens only on a critical hit; the others, only without one.</summary>
    public bool Critical { get; init; }

    /// <summary>What the action needs, each growing with the level.</summary>
    public IReadOnlyList<PerLevel> Values { get; init; } = [];

    /// <summary>In turns; zero is at once and -1 for ever.</summary>
    public PerLevel Turns { get; init; }

    public bool EndsWithTurn { get; init; }

    /// <summary>
    /// What it waits for, by the client's numbers: before something is worked out, before and (fourth) after it is done, after
    /// all of it is, and whatever has nothing to do with that. The third list ends it, and the last one tells what this is.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<int>> Triggers { get; init; } = [];

    /// <summary>Whether it does nothing until something else happens.</summary>
    public bool Waits => Triggers.Where((list, which) => which is not (2 or 6) && list.Count > 0).Any();

    /// <summary>Out of a hundred.</summary>
    public PerLevel Chance { get; init; }

    /// <summary>On how many of those it could; zero is on all of them.</summary>
    public int MostTargets { get; init; }

    public int MinLevel { get; init; }
    public int MaxLevel { get; init; }

    /// <summary>What has to hold for it to happen, in the client's criterion language.</summary>
    public string Criterion { get; init; } = "";

    /// <summary>Marks of the client: 2 cannot be blocked, 4 area, 22 single target, 23 close, 24 far, 28 goes through armour…</summary>
    public IReadOnlyList<int> Marks { get; init; } = [];

    public bool IsAt(int level) => level >= MinLevel && level <= MaxLevel;

    /// <summary>The element of a blow, or null when the effect is not one.</summary>
    public Element? DamageElement => Action switch
    {
        1 => Element.Neutral,
        2 => Element.Fire,
        3 => Element.Earth,
        4 => Element.Water,
        5 => Element.Air,
        917 => Element.Stasis,
        1083 => Element.Light,
        _ => null,
    };

    internal static SpellEffect Read(RowReader row)
    {
        int id = row.Int(), action = row.Int(), parent = row.Int();
        row.Short();                                     // order of the cells of the area
        int[] size = row.Ints();
        short area = row.Short();
        row.Short();                                     // the area that has to be empty: order, sizes and shape
        row.Ints();
        row.Short();
        int[][] triggers = [.. Enumerable.Range(0, 7).Select(_ => row.Ints())]; // what sets it off, what ends it, and what it sets off
        bool critical = row.Text().StartsWith("CRITICAL", StringComparison.Ordinal);
        long[] targets = row.Longs();
        row.Bool();
        var turns = new PerLevel(row.Int(), row.Float());
        bool endsWithTurn = row.Bool();
        row.Bool();
        row.Short();                                     // turns before it starts, base and step
        row.Float();
        float[] values = row.Floats();
        PerLevel chance = PerLevel.Read(row);
        row.Byte();
        row.Byte();
        row.Byte();
        row.Int();
        row.Bool();
        row.Short();                                     // how many times it goes, base and step
        row.Float();
        int mostTargets = row.Byte();
        row.Bool();
        row.Text();                                      // what the client shows
        int minLevel = row.Int(), maxLevel = row.Int();
        string criterion = row.Text(), kind = row.Text();
        row.Text();
        for (int flag = 0; flag < 6; flag++)
            row.Bool();
        row.Int();
        row.Bool();
        int[] marks = row.Ints();
        for (int flag = 0; flag < 5; flag++)
            row.Bool();

        return new SpellEffect(id, action, parent)
        {
            ParentKind = string.Intern(kind.TrimEnd()),
            Area = (AreaShape)area,
            AreaSize = size,
            Targets = targets.Length == 1 ? (EffectTargets)targets[0] : EffectTargets.Anybody,
            Critical = critical,
            Values = [.. values.Chunk(2).Where(pair => pair.Length == 2).Select(pair => new PerLevel(pair[0], pair[1]))],
            Turns = turns,
            EndsWithTurn = endsWithTurn,
            Triggers = triggers,
            Chance = chance,
            MostTargets = mostTargets,
            MinLevel = minLevel,
            MaxLevel = maxLevel,
            Criterion = criterion,
            Marks = marks,
        };
    }
}
