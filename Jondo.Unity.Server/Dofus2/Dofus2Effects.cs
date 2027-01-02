using System.Runtime.CompilerServices;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A lasting effect on a fighter: a bonus, a state, damage each turn, a skipped turn...</summary>
internal sealed class Dofus2Buff
{
    public required uint Uid { get; init; }
    public required int EffectId { get; init; }
    public required int SpellId { get; init; }
    public required Dofus2Fighter Source { get; init; }

    /// <summary>
    /// Whose turn starts count it down: the fighter playing when it was set, as the client does
    /// (BuffManager.decrementDuration over the buffs whose aliveSource starts its turn).
    /// </summary>
    public required int AliveSource { get; init; }

    /// <summary>Turns left; below 0 or from 63 on it lasts the whole fight.</summary>
    public int Turns { get; set; }

    /// <summary>The stat it changes and by how much (signed), when it is a bonus or a malus.</summary>
    public string? Stat { get; init; }
    public int Delta { get; init; }

    /// <summary>The state it holds; -1, none.</summary>
    public int State { get; init; } = -1;

    /// <summary>The spell whose base damage it raises; 0, none.</summary>
    public int BoostedSpell { get; init; }

    /// <summary>The spell's row, for what it does later (each turn, or when hit).</summary>
    public required Dofus2EffectRow Row { get; set; }

    /// <summary>Turns before a row that begins later does anything.</summary>
    public int Delay { get; set; }

    /// <summary>What sets the row off, for one that does nothing until then, and the spell it is of.</summary>
    public Dofus2Trigger On { get; set; }
    public Dofus2SpellLevel? Spell { get; set; }

    /// <summary>What the clients were told of it, for one that comes in later.</summary>
    public uint Shown { get; set; }
    public Jondo.Dofus2.Protocol.AbstractFightDispellableEffect? Effect { get; set; }

    public bool Endless => Turns is < 0 or >= 63;
}

/// <summary>One row of a spell level, as numbers: EffectInstanceDice of the 2.x client.</summary>
internal readonly record struct Dofus2EffectRow(int EffectId, int DiceNum, int DiceSide, int Value, int Duration,
                                                int Random, char Shape, int Size, int MinSize, int Mask)
{
    /// <summary>Rows with a chance and the same number here come out together, on one draw; 0, each on its own.</summary>
    public int Group { get; init; }

    /// <summary>What the content says of it besides (Dofus2Triggers.Ruled).</summary>
    public Dofus2RowRule? Rule { get; init; }

    /// <summary>What its dice give in the long run.</summary>
    public double Average => DiceSide > DiceNum ? (DiceNum + DiceSide) / 2.0 : DiceNum;

    /// <summary>A roll of its dice; a row with no second number always gives the first.</summary>
    public int Roll() => DiceSide > DiceNum ? Dofus2Effects.Dice.Next(DiceNum, DiceSide + 1) : DiceNum;
}

/// <summary>What the effects of the 2.x client's spells are, by effect id: the same for every class and monster.</summary>
internal static class Dofus2Effects
{
    public const int CasterOnly = 32768;

    private static readonly AsyncLocal<Random?> _loaded = new();

    /// <summary>What a fight is thrown with. A test gives its own, of a seed, to play the same one again.</summary>
    internal static Random Dice => _loaded.Value ?? Random.Shared;

    internal static void Load(int? seed) => _loaded.Value = seed is { } known ? new Random(known) : null;

    /// <summary>
    /// The effects that change a stat, with the id the client's StatBuff knows them by (it changes its own copy of
    /// the stat from that id) and the sign of the change.
    /// </summary>
    private static readonly Dictionary<int, (int Shown, string Stat, int Sign)> Stats = new()
    {
        [111] = (111, "ap", 1), [120] = (111, "ap", 1), [101] = (168, "ap", -1), [168] = (168, "ap", -1),
        [128] = (128, "mp", 1), [78] = (128, "mp", 1), [127] = (169, "mp", -1), [169] = (169, "mp", -1),
        [112] = (112, "damage", 1), [121] = (121, "damage", 1), [145] = (145, "damage", -1),
        [142] = (142, "physicalDamage", 1), [115] = (115, "critical", 1), [171] = (171, "critical", -1),
        [116] = (116, "range", -1), [117] = (117, "range", 1),
        [118] = (118, "strength", 1), [157] = (157, "strength", -1), [119] = (119, "agility", 1), [154] = (154, "agility", -1),
        [123] = (123, "chance", 1), [152] = (152, "chance", -1), [124] = (124, "wisdom", 1), [156] = (156, "wisdom", -1),
        [125] = (125, "vitality", 1), [153] = (153, "vitality", -1), [126] = (126, "intelligence", 1), [155] = (155, "intelligence", -1),
        [138] = (138, "power", 1), [1054] = (138, "power", 1), [186] = (186, "power", -1),
        [160] = (160, "dodgeAp", 1), [161] = (161, "dodgeMp", 1), [162] = (162, "dodgeAp", -1), [163] = (163, "dodgeMp", -1),
        [174] = (174, "initiative", 1), [175] = (175, "initiative", -1),
        [176] = (176, "prospecting", 1), [177] = (177, "prospecting", -1),
        [178] = (178, "heal", 1), [179] = (179, "heal", -1), [182] = (182, "summons", 1),
        [210] = (210, "earthResist", 1), [211] = (211, "waterResist", 1), [212] = (212, "airResist", 1),
        [213] = (213, "fireResist", 1), [214] = (214, "neutralResist", 1),
        [215] = (215, "earthResist", -1), [216] = (216, "waterResist", -1), [217] = (217, "airResist", -1),
        [218] = (218, "fireResist", -1), [219] = (219, "neutralResist", -1),
        [240] = (240, "earthReduction", 1), [241] = (241, "waterReduction", 1), [242] = (242, "airReduction", 1),
        [243] = (243, "fireReduction", 1), [244] = (244, "neutralReduction", 1),
        [245] = (245, "earthReduction", -1), [246] = (246, "waterReduction", -1), [247] = (247, "airReduction", -1),
        [248] = (248, "fireReduction", -1), [249] = (249, "neutralReduction", -1),
        [1076] = (1076, "allResist", 1), [1077] = (1077, "allResist", -1),
        [105] = (105, "reduction", 1), [265] = (265, "reduction", 1), [107] = (107, "reflect", 1), [220] = (220, "reflect", 1),
        [414] = (414, "pushDamage", 1), [776] = (776, "erosion", 1),
        [752] = (752, "tackleEvade", 1), [754] = (754, "tackleEvade", -1), [753] = (753, "tackleBlock", 1), [755] = (755, "tackleBlock", -1),
        // A shield in per cent of the life is sent as the points it comes to: the client writes 1039 as "104% of LP".
        [1039] = (1040, "shield", 1), [1040] = (1040, "shield", 1),
        [1078] = (125, "vitality", 1), [1033] = (153, "vitality", -1), [1048] = (153, "vitality", -1),
        [410] = (410, "removeAp", 1), [411] = (411, "removeAp", -1), [412] = (412, "removeMp", 1),
        [110] = (110, "vitality", 1), [122] = (122, "fumble", 1),
        [183] = (183, "magicReduction", 1), [184] = (184, "physicalReduction", 1),
        [416] = (416, "pushResist", 1), [417] = (417, "pushResist", -1),
    };

    /// <summary>Stat steals: what the target loses and the caster gains.</summary>
    private static readonly Dictionary<int, (int Loss, int Gain)> Steals = new()
    {
        [266] = (152, 123), [267] = (153, 125), [268] = (154, 119), [269] = (155, 126), [270] = (156, 124), [271] = (157, 118),
        [320] = (116, 117), [84] = (101, 111), [77] = (127, 128),
        // These two cannot be dodged.
        [440] = (168, 111), [441] = (169, 128),
    };

    /// <summary>The element a damage effect hits with: 96 water, 97 earth, 98 air, 99 fire, 100 neutral.</summary>
    public static int DamageElement(int effect) => effect switch
    {
        >= 96 and <= 100 => effect,
        91 or 85 => 96, 92 or 86 => 97, 93 or 87 => 98, 94 or 88 => 99, 95 or 89 or 82 or 672 => 100,
        // Fixed, of the life the caster is missing, and of the life the target has.
        144 or 279 or 1071 => 100, 275 or 1068 => 96, 276 or 1070 => 97, 277 or 1067 => 98, 278 or 1069 => 99,
        _ => 0,
    };

    public static bool StealsLife(int effect) => effect is >= 91 and <= 95 or 82;
    public static bool Heals(int effect) => effect is 81 or 108 or 143 or 1109;
    public static bool IsStat(int effect) => Stats.ContainsKey(effect);
    public static bool Shown(int effect, out (int Shown, string Stat, int Sign) stat) => Stats.TryGetValue(effect, out stat);
    public static bool Steal(int effect, out (int Loss, int Gain) steal) => Steals.TryGetValue(effect, out steal);

    public static Dofus2EffectRow Row(Dictionary<string, object?> row)
    {
        int Int(string key) => row.GetValueOrDefault(key) is { } value ? Convert.ToInt32(value) : 0;
        var (shape, size, minSize) = Dofus2SpellRows.Zone(row.GetValueOrDefault("rawZone") as string);
        return new(Int("effectId"), Int("diceNum"), Int("diceSide"), Int("value"), Int("duration"), Int("random"),
            (char)shape, size, minSize, Int("targetId")) { Group = Int("group") };
    }

    /// <summary>
    /// The rows a cast plays. A critical one takes the critical rows; where one of them names no target, its
    /// ordinary row's targets stand: Espada divina's critical damage would otherwise raise its enemies' damage too.
    /// </summary>
    public static List<Dofus2EffectRow> RowsOf(Dofus2SpellLevel spell, bool critical) =>
        (critical ? _criticalRows : _rows).GetValue(spell, critical ? CriticalRowsOf : NormalRowsOf);

    // The levels are read once and kept, and so are their rows: a turn of the AI asks for them hundreds of times.
    private static readonly ConditionalWeakTable<Dofus2SpellLevel, List<Dofus2EffectRow>> _rows = new(), _criticalRows = new();

    private static List<Dofus2EffectRow> NormalRowsOf(Dofus2SpellLevel spell) => ReadRows(spell, false);

    private static List<Dofus2EffectRow> CriticalRowsOf(Dofus2SpellLevel spell) => ReadRows(spell, true);

    private static List<Dofus2EffectRow> ReadRows(Dofus2SpellLevel spell, bool critical)
    {
        var normal = spell.Effects.Select(Row).ToList();
        if (!critical || spell.Criticals.Count == 0) return Dofus2Triggers.Ruled(spell.SpellId, normal);
        var used = new HashSet<int>();
        var rows = new List<Dofus2EffectRow>();
        foreach (var row in spell.Criticals.Select(Row))
        {
            int twin = Enumerable.Range(0, normal.Count).Where(i => !used.Contains(i) && normal[i].EffectId == row.EffectId)
                .DefaultIfEmpty(-1).First();
            if (twin >= 0) used.Add(twin);
            rows.Add(row.Mask == 0 && twin >= 0 ? row with { Mask = normal[twin].Mask } : row);
        }
        return Dofus2Triggers.Ruled(spell.SpellId, rows);
    }

    /// <summary>One of the rows that carry a chance, drawn by it, and every row that does not.</summary>
    public static List<Dofus2EffectRow> Draw(List<Dofus2EffectRow> rows, Func<int, int> next)
    {
        int total = rows.Sum(r => Math.Max(0, r.Random));
        if (total == 0) return rows;
        int draw = next(Math.Max(100, total));
        int group = 0;
        var drawn = new List<Dofus2EffectRow>();
        foreach (var row in rows)
        {
            if (row.Random <= 0) { drawn.Add(row); continue; }
            if (draw >= 0 && draw < row.Random)
            {
                drawn.Add(row);
                group = row.Group;
            }
            draw -= row.Random;
        }
        // A number says which go together: the Kwakwa's state and the weakness that comes with it.
        return group == 0 ? drawn : [.. rows.Where(r => r.Random <= 0 || r.Group == group)];
    }

    /// <summary>
    /// Whether a row's targets take in a fighter: the caster's own bits (1 and 32768), one bit per kind of ally
    /// (2 characters, 4 monsters), and the enemies' the same ones eight bits up. No bits: whoever stands there.
    /// </summary>
    public static bool Takes(int mask, Dofus2Fighter caster, Dofus2Fighter target)
    {
        if (mask == 0) return true;
        if (caster == target) return (mask & (1 | CasterOnly)) != 0;
        // For each side, a bit for characters and one for monsters, one for summons and one for those that never play.
        // A Rogue's image passes for its Rogue: what hits a character hits it (the punch takes no summon).
        int kind = target.Image ? 6 : target.Still ? 0x10 : target.Summoner is not null ? 8 : 6;
        return (mask & (caster.Team == target.Team ? kind : kind switch { 0x10 => 0x800, 8 => 0x400, _ => 0x300 })) != 0;
    }

    /// <summary>Whom a row takes: whoever the content says, or else its mask.</summary>
    public static bool Takes(Dofus2EffectRow row, Dofus2Fighter caster, Dofus2Fighter target) =>
        row.Rule?.To is { } to ? to.Takes(caster, target) : Takes(row.Mask, caster, target);

    /// <summary>The cells a row covers when the spell is cast from one cell at another.</summary>
    public static List<int> Cells(Dofus2EffectRow row, int from, int at) =>
        row.Shape is 'P' or '\0' ? [at] : Zone.Casillas(row.Shape, row.Size, from, at, row.MinSize);
}
