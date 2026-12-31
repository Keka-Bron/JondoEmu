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
    Players = 1L << 4,
    Summoned = 1L << 5,
    EffectArea = 1L << 6,
    OtherAllies = 1L << 7,
    NotCaster = 1L << 8,
    OwnSummon = 1L << 12,

    /// <summary>Those that cannot be aimed at count too; it says nothing of who they are.</summary>
    EvenHidden = 1L << 13,
    KnockedOut = 1L << 14,
    NotOwnSummon = 1L << 34,
    Monsters = 1L << 41,

    /// <summary>Who has called the caster.</summary>
    Summoner = 1L << 42,

    OwnArea = 1L << 43,
    NotSummoned = 1L << 44,

    /// <summary>For what an area does: who has put it, or anybody but that one.</summary>
    AreaOwner = 1L << 46,
    NotAreaOwner = 1L << 48,

    Fighter = 1L << 47,
    NotArea = 1L << 49,

    /// <summary>
    /// It takes its place on the ground of the fight, as every fighter does and, of what lies there, only what one cannot walk or see through (fgT of the client, by
    /// its number of obstacle). Whoever is carried counts: the claw of the Black Bow Meow works through its Ecaflip up on its tree.
    /// </summary>
    OnTheGround = 1L << 50,

    /// <summary>All areas count too; without it only those that are always targets do.</summary>
    AreasToo = 1L << 51,

    /// <summary>Somebody in play: neither knocked out nor out of the fight.</summary>
    InPlay = 1L << 40,

    /// <summary>Who has called the caster, or who has called that one; the caster itself when nobody has.</summary>
    OriginalController = 1L << 45,

    /// <summary>What nobody in a fight is for now.</summary>
    OnlySomethingElse = 1L << 9 | 1L << 10,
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

/// <summary>Marks of an effect, by the client's numbers.</summary>
public enum EffectMark
{
    /// <summary>Set off even by what is quiet.</summary>
    AlwaysSetOff = 1,
    CannotBeBlocked = 2,
    Area = 4,
    Quiet = 5,

    /// <summary>It sets nothing off, not even those that always are.</summary>
    Silent = 6,
    SingleTarget = 22,
    Close = 23,
    Far = 24,
    ThroughArmor = 28,
    IgnoresWillpower = 30,

    /// <summary>A heal that heals also whoever the others hurt.</summary>
    HealsUndead = 33,

    /// <summary>What a group gathers takes the level of the group, though it has not worked out one of its own.</summary>
    HandsOnLevel = 16,

    /// <summary>Whom it takes first when it does not take them all.</summary>
    LeastHealthFirst = 8,
    MostHealthFirst = 25,
    NearestFirst = 14,
    FarthestFirst = 26,

    /// <summary>It moves even who is held on its place.</summary>
    MovesStabilized = 13,
    MovesAnybody = 36,

    /// <summary>Points it takes do not make it harder to take more.</summary>
    GivesNoWill = 19,

    /// <summary>It is never indirect, though a state or something on the ground does it.</summary>
    AlwaysDirect = 34,
}

/// <summary>By the client's numbers.</summary>
public enum TriggerListener : byte
{
    Nobody = 0,

    /// <summary>It is set off by what its holder does.</summary>
    Caster = 1,

    /// <summary>It is set off by what is done to its holder.</summary>
    Target = 2,
    Anybody = 3,
}

/// <summary>Somebody in what set an effect off, or in the effect itself; by the client's numbers.</summary>
public enum TriggerRole : byte
{
    Nobody = 0,

    /// <summary>Whoever it was from the start: the target for a target, the caster for a caster.</summary>
    Same = 1,
    Holder = 2,

    /// <summary>The other one of its own: the caster for a target, the target for a caster.</summary>
    Other = 3,
    OutsideCaster = 4,
    OutsideTarget = 5,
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

    /// <summary>The cells that have to be there with nobody and nothing on them for it to happen, around the same cell and turned the same way as the others; most ask for none.</summary>
    public AreaShape EmptyArea { get; init; } = AreaShape.Nothing;
    public IReadOnlyList<int> EmptySize { get; init; } = [];

    /// <summary>Whether it only happens with some cells empty (eZT.fOC of the client).</summary>
    public bool WantsEmpty => EmptyArea is > 0 and not AreaShape.Nothing;

    public EffectTargets Targets { get; init; }

    /// <summary>True for what happens only on a critical hit; the others, only without one.</summary>
    public bool Critical { get; init; }

    /// <summary>How many turns of who does it go by before it starts.</summary>
    public PerLevel Delay { get; init; }

    /// <summary>Whether a blow hurts more from the side and from behind.</summary>
    public bool ByFacing { get; init; }

    /// <summary>What the action needs, each growing with the level.</summary>
    public IReadOnlyList<PerLevel> Values { get; init; } = [];

    /// <summary>In turns; zero is at once and -1 for ever.</summary>
    public PerLevel Turns { get; init; }

    public bool EndsWithTurn { get; init; }

    /// <summary>Put on somebody in its own turn, that turn is not one of them.</summary>
    public bool NotThisTurn { get; init; }

    /// <summary>Whether it is the turns of who puts it on that count, and not those of who has it (aZl of the client).</summary>
    public bool CountsCasterTurns { get; init; }

    /// <summary>
    /// What it waits for, by the client's numbers: before something is worked out, before and (fourth) after it is done, after
    /// all of it is, and whatever has nothing to do with that. The third list ends it, and the last one tells what this is.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<int>> Triggers { get; init; } = [];

    /// <summary>Whether it does nothing until something else happens.</summary>
    public bool Waits => Triggers.Where((list, which) => which is not (2 or 6) && list.Count > 0).Any();

    /// <summary>What part whoever has it on plays in what happens, for it to be set off.</summary>
    public TriggerListener Listens { get; init; }

    /// <summary>On whom it falls, and in whose name, once set off.</summary>
    public TriggerRole HitsWhenSetOff { get; init; }
    public TriggerRole CastsWhenSetOff { get; init; }

    /// <summary>Of several set off at once, the highest goes first.</summary>
    public int Priority { get; init; }

    /// <summary>Whether it stays on who puts it and not on the target.</summary>
    public bool StaysOnCaster { get; init; }

    /// <summary>How many times it goes before it is spent; below zero there is no end.</summary>
    public PerLevel Times { get; init; }

    /// <summary>Whether it sets nothing off.</summary>
    public bool Quiet { get; init; }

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

    /// <summary>Whether the client lists the state it is of, with its icon, while it has it: of the others it does not (cyI of its rows, bSt.c).</summary>
    public bool ListsState { get; init; }

    /// <summary>What the client plays when it is told of it, such as somebody coming into sight again; 0 is nothing.</summary>
    public int Script { get; init; }

    /// <summary>What its row has for the client to draw, as it is written there.</summary>
    public string Picture { get; init; } = "";

    /// <summary>Whether its row has something for the client to draw while it lasts or when it happens: the ring under who is stabilized, for one.</summary>
    public bool IsPictured => Picture.Length > 0;

    /// <summary>Whether what its row has to draw is played once and ends by itself: the animation of many a spell, such as the Revitalization of the Eniripsa.</summary>
    public bool PlaysOnce { get; init; }

    /// <summary>Whether some of what its row has to draw is there from when it is put on, and not only once it happens (bey.a and bgZ.b of the client).</summary>
    public bool DrawsFromTheStart => Picture.Split('~').Any(each => each.StartsWith(FromTheStart, StringComparison.Ordinal));

    private const string FromTheStart = "start|0|";

    /// <summary>The client's number for a drawing that ends by itself; the others last until the effect goes (bey.a of the client).</summary>
    private const string EndsByItself = "|end|10|";

    public bool Has(EffectMark mark) => Marks.Contains((int)mark);

    public bool IsAt(int level) => level >= MinLevel && level <= MaxLevel;

    /// <summary>What it gives, at a level, to the work in a craft; its second number is the craft it is for, and without it it is for all.</summary>
    public int ForWork(int action, int craft, int level) =>
        Action != action || Values.Count == 0 || (Values.Count > 1 && Values[1].Whole(level) is not 0 and var only && only != craft) ? 0 : Values[0].Whole(level);

    /// <summary>The element of a blow, or null when the effect is not one.</summary>
    public Element? DamageElement => Action switch
    {
        1 => Element.Neutral,
        2 or 637 => Element.Fire,
        3 or 636 => Element.Earth,
        4 or 638 => Element.Water,
        5 or 635 => Element.Air,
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
        int[] emptySize = row.Ints();
        short empty = row.Short();
        int[][] triggers = [.. Enumerable.Range(0, 7).Select(_ => row.Ints())]; // what sets it off, what ends it, and what it sets off
        bool critical = row.Text().StartsWith("CRITICAL", StringComparison.Ordinal);
        long[] targets = row.Longs();
        bool byFacing = row.Bool();
        var turns = new PerLevel(row.Int(), row.Float());
        bool endsWithTurn = row.Bool(), notThisTurn = row.Bool();
        var delay = new PerLevel(row.Short(), row.Float());
        float[] values = row.Floats();
        PerLevel chance = PerLevel.Read(row);
        var listens = (TriggerListener)row.Byte();
        var hits = (TriggerRole)row.Byte();
        var casts = (TriggerRole)row.Byte();
        int priority = row.Int();
        bool onCaster = row.Bool();
        var times = new PerLevel(row.Short(), row.Float());
        int mostTargets = row.Byte();
        row.Bool();
        string picture = row.Text();                     // what the client shows
        int minLevel = row.Int(), maxLevel = row.Int();
        string criterion = row.Text(), kind = row.Text();
        row.Text();
        bool quiet = row.Bool();
        for (int flag = 0; flag < 5; flag++)
            row.Bool();
        int script = row.Int();
        bool castersTurns = row.Bool();
        int[] marks = row.Ints();
        row.Bool();
        bool listed = row.Bool();
        for (int flag = 0; flag < 3; flag++)
            row.Bool();

        return new SpellEffect(id, action, parent)
        {
            ParentKind = string.Intern(kind.TrimEnd()),
            Area = (AreaShape)area,
            AreaSize = size,
            EmptyArea = (AreaShape)empty,
            EmptySize = emptySize,
            Targets = targets.Length == 1 ? (EffectTargets)targets[0] : EffectTargets.Anybody,
            Critical = critical,
            Delay = delay,
            ByFacing = byFacing,
            Values = [.. values.Chunk(2).Where(pair => pair.Length == 2).Select(pair => new PerLevel(pair[0], pair[1]))],
            Turns = turns,
            EndsWithTurn = endsWithTurn,
            NotThisTurn = notThisTurn,
            CountsCasterTurns = castersTurns,
            Triggers = triggers,
            Listens = listens,
            HitsWhenSetOff = hits,
            CastsWhenSetOff = casts,
            Priority = priority,
            StaysOnCaster = onCaster,
            Times = times,
            Quiet = quiet,
            Chance = chance,
            MostTargets = mostTargets,
            MinLevel = minLevel,
            MaxLevel = maxLevel,
            Criterion = criterion,
            Marks = marks,
            ListsState = listed,
            Script = script,
            Picture = picture,
            PlaysOnce = picture.Length > 0 && picture.Split('~').All(each => each.Contains(EndsByItself, StringComparison.Ordinal)),
        };
    }
}
