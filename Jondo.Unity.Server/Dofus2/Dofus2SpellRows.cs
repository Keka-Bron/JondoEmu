using System.Text.Json.Nodes;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 client's spell rows, read by the one effect engine. A 2.07 row (EffectInstanceDice) has only
/// its effect, dice, value, duration, draw, zone and a target bitmask; the engine reads rows as the later
/// SpellLevels write them, so each is written that way here. The 2.07 spells go under ids of their own
/// (<see cref="IdBase"/> on), so they never meet the other versions' spells of the same number.
/// </summary>
internal sealed class Dofus2SpellRows : SpellEffects.IRowSource
{
    /// <summary>Where the 2.07 spell and monster ids start, as the engine sees them.</summary>
    public const int IdBase = 10_000_000;

    /// <summary>Rows whose dice name a spell and its level: traps, glyphs, the spells cast on someone.</summary>
    private static readonly HashSet<int> NameASpell = [400, 401, 402, 792, 793];

    /// <summary>Rows whose dice name a monster and its grade: the summons and the doubles.</summary>
    private static readonly HashSet<int> NameAMonster = [180, 181, 185, 405, 1008];

    /// <summary>Damage and heals: with a duration, they come back at the start of each of the target's turns.</summary>
    private static readonly HashSet<int> EachTurn = [81, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 108];

    private readonly HashSet<int> _playerSpells;

    private Dofus2SpellRows(HashSet<int> playerSpells) => _playerSpells = playerSpells;

    /// <summary>The engine's id of a 2.07 spell or monster.</summary>
    public static int Engine(int id) => id + IdBase;

    /// <summary>The 2.07 id behind an engine id.</summary>
    public static int Client(int id) => id >= IdBase ? id - IdBase : id;

    /// <summary>Hands the 2.07 rows to the effect engine.</summary>
    public static void Register()
    {
        // The class spells and those they reach: the traps, glyphs and spells their rows lay or cast.
        var reached = new HashSet<int>(Dofus2Spells.ClassSpells);
        var queue = new Queue<int>(reached);
        while (queue.Count > 0)
        {
            if (!Dofus2Spells.All.TryGetValue(queue.Dequeue(), out var levels)) continue;
            foreach (var row in levels.SelectMany(l => l.Effects.Concat(l.Criticals)))
                if (NameASpell.Contains(Int(row, "effectId")) && reached.Add(Int(row, "diceNum"))) queue.Enqueue(Int(row, "diceNum"));
        }
        SpellEffects.AddSource(new Dofus2SpellRows(reached.Select(Engine).ToHashSet()));
    }

    public bool IsPlayerSpell(int spell) => _playerSpells.Contains(spell);

    public bool TryRead(int spell, int grade, out string effects, out string criticals, out int maxStack)
    {
        effects = criticals = "";
        maxStack = -1;
        if (spell < IdBase || Dofus2Spells.Level(Client(spell), grade) is not { } level) return false;
        effects = Write(level.Effects, level.Id * 100 + 1);
        criticals = Write(level.Criticals, level.Id * 100 + 51);
        maxStack = level.MaxStack > 0 ? level.MaxStack : -1;
        return true;
    }

    /// <summary>The rows as the engine reads a SpellLevels EffectsJson; each gets a uid of its own from <paramref name="uid"/> on.</summary>
    internal static string Write(IReadOnlyList<Dictionary<string, object?>> rows, int uid)
    {
        var array = new JsonArray();
        foreach (var row in rows)
        {
            int effect = Int(row, "effectId"), diceNum = Int(row, "diceNum"), duration = Int(row, "duration");
            if (NameASpell.Contains(effect) || NameAMonster.Contains(effect)) diceNum = Engine(diceNum);
            var (shape, size, minSize) = Zone(row.GetValueOrDefault("rawZone") as string);
            int target = Int(row, "targetId");
            array.Add(new JsonObject
            {
                ["effectId"] = effect,
                ["effectUid"] = uid++,
                ["diceNum"] = diceNum,
                ["diceSide"] = Int(row, "diceSide"),
                ["value"] = Int(row, "value"),
                ["duration"] = duration,
                ["dispellable"] = 1,
                ["random"] = Convert.ToDouble(row.GetValueOrDefault("random") ?? 0),
                ["group"] = Int(row, "group"),
                ["triggers"] = duration > 0 && EachTurn.Contains(effect) ? "TB" : "I",
                // 0 limits nobody; any other mask is read bit by bit by the engine.
                ["targetMask"] = target == 0 ? "" : $"#{target}",
                ["zoneDescr"] = new JsonObject { ["shape"] = shape, ["param1"] = size, ["param2"] = minSize },
                // The client hides some rows from the spell's sheet; the engine still runs them.
                ["m_flags"] = 0,
            });
        }
        return array.ToJsonString();
    }

    /// <summary>
    /// A 2.07 rawZone, as the client reads it (EffectInstance.parseZone): the shape's letter, then the size
    /// and the inner size, comma apart ("P", "C3", "C2,0", "X3"). The letters are the engine's own.
    /// </summary>
    internal static (int Shape, int Size, int MinSize) Zone(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return ('P', 0, 0);
        var parts = raw[1..].Split(',');
        int size = parts.Length > 0 && int.TryParse(parts[0], out int a) ? a : 0;
        int minSize = parts.Length > 1 && int.TryParse(parts[1], out int b) ? b : 0;
        return (raw[0], size, minSize);
    }

    private static int Int(Dictionary<string, object?> row, string key) =>
        row.GetValueOrDefault(key) is { } value ? Convert.ToInt32(value) : 0;
}
