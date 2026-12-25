using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What a spell's row can wait for.</summary>
[Flags]
internal enum Dofus2Trigger
{
    None = 0,
    Blow = 1, Water = 2, Earth = 4, Air = 8, Fire = 16, Neutral = 32, Melee = 64, Ranged = 128,
    Healed = 256, ApTaken = 512, MpTaken = 1024, TurnStart = 2048, TurnEnd = 4096,
    Died = 8192, Pushed = 16384, Crashed = 32768, CrashedOn = 65536, Moved = 131072, BySummon = 262144,
    // A state that comes on, a foe that walks off from the next cell, a blow from the next cell that need not hurt, and so many turns.
    StateOn = 1 << 19, LeftContact = 1 << 20, StruckClose = 1 << 21, Delayed = 1 << 22,
}

/// <summary>
/// Whom a row is for, where the 2.x mask falls short of it: the 3.6 client's own letters. Several sides add up, F names
/// the only monsters it takes, f the ones it leaves out, E a state they hold and e one they do not.
/// </summary>
internal sealed class Dofus2Audience
{
    private readonly string _sides;
    private readonly HashSet<int> _kinds, _others, _held, _free;

    /// <summary>The caster and nobody else, wherever the row lands.</summary>
    public bool CasterOnly { get; }

    public Dofus2Audience(string mask)
    {
        var parts = mask.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _sides = string.Concat(parts.Where(p => p.Length == 1));
        if (_sides.Any(s => !"aAgcClLmMjJiI".Contains(s))) throw new FormatException($"unknown side in '{mask}'");
        HashSet<int> Numbers(char letter) => [.. parts.Where(p => p.Length > 1 && p[0] == letter).Select(p => int.Parse(p[1..]))];
        (_kinds, _others, _held, _free) = (Numbers('F'), Numbers('f'), Numbers('E'), Numbers('e'));
        if (parts.Any(p => p.Length > 1 && !"FfEe".Contains(p[0]))) throw new FormatException($"unknown condition in '{mask}'");
        CasterOnly = _sides == "C";
    }

    public bool Takes(Dofus2Fighter caster, Dofus2Fighter target) =>
        (_sides.Length == 0 || _sides.Any(s => Side(s, caster, target)))
        && (_kinds.Count == 0 || target.Kind is { } kind && _kinds.Contains(kind.Id))
        && (target.Kind is not { } other || !_others.Contains(other.Id))
        && _held.All(target.Holds) && !_free.Any(target.Holds);

    private static bool Side(char side, Dofus2Fighter caster, Dofus2Fighter target)
    {
        if (caster == target) return side is 'a' or 'c' or 'C';
        if (side is 'c' or 'C' || char.IsUpper(side) == (caster.Team == target.Team)) return false;
        // A Rogue's image passes for its Rogue.
        bool summon = target.Summoner is not null && !target.Image;
        return char.ToLowerInvariant(side) switch { 'a' or 'g' => true, 'l' => !summon && target.Kind is null, 'm' => !summon && target.Kind is not null, _ => summon };
    }
}

/// <summary>What the 2.x client's row does not say of itself: what it waits for, for how many turns, and whom it is for.</summary>
internal sealed record Dofus2RowRule(Dofus2Trigger On, int Turns, int Delay, Dofus2Audience? To, int State, bool Skip)
{
    /// <summary>One that only waits says nothing of a row that works on the spot.</summary>
    public bool OnTheSpot => Delay > 0 || To is not null || Skip;
}

/// <summary>
/// The rows of monster spells that wait for something or are not for whom they seem (content/dofus2/spell_triggers.json):
/// the 2.x client's data has a duration for them, but does not say that they wait.
/// </summary>
internal static class Dofus2Triggers
{
    /// <summary>One entry of the file: which rows of the spell it is about, and what it says of them.</summary>
    internal sealed record Entry(int Spell, int Effect, int? Value, int? Dice, int? Nth, Dofus2RowRule Rule)
    {
        public bool Fits(Dofus2EffectRow row) => row.EffectId == Effect && (Value is null || Value == row.Value) && (Dice is null || Dice == row.DiceNum);

        /// <summary>The more an entry says of its row, the sooner it counts.</summary>
        public int Weight => (Nth is null ? 0 : 4) + (Dice is null ? 0 : 2) + (Value is null ? 0 : 1);
    }

    private static readonly Lazy<IReadOnlyDictionary<int, List<Entry>>> All = new(Read);

    private static IReadOnlyDictionary<int, List<Entry>> Read()
    {
        var entries = new List<Entry>();
        try
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/spell_triggers.json")));
            foreach (var spell in file.RootElement.GetProperty("spells").EnumerateArray())
                foreach (var row in spell.GetProperty("rows").EnumerateArray())
                {
                    int? Number(string name) => row.TryGetProperty(name, out var number) ? number.GetInt32() : null;
                    var on = row.TryGetProperty("on", out var names)
                        ? names.EnumerateArray().Aggregate(Dofus2Trigger.None, (all, one) => all | Enum.Parse<Dofus2Trigger>(one.GetString()!, true)) : Dofus2Trigger.None;
                    int delay = Number("delay") ?? 0;
                    if (delay > 0) on |= Dofus2Trigger.Delayed;
                    entries.Add(new(spell.GetProperty("spell").GetInt32(), row.GetProperty("effect").GetInt32(), Number("value"), Number("dice"), Number("nth"),
                        new(on, Number("turns") ?? 0, delay, row.TryGetProperty("to", out var to) ? new Dofus2Audience(to.GetString()!) : null,
                            Number("state") ?? -1, row.TryGetProperty("skip", out var skip) && skip.GetBoolean())));
                }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn("combat", $"the triggers of the spells could not be read: {ex.Message}");
        }
        return entries.GroupBy(e => e.Spell).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Weight).ToList());
    }

    internal static IEnumerable<Entry> Entries => All.Value.Values.SelectMany(e => e);

    /// <summary>The rows of a spell with what the file says of each, without the ones it leaves out.</summary>
    public static List<Dofus2EffectRow> Ruled(int spellId, List<Dofus2EffectRow> rows)
    {
        if (!All.Value.TryGetValue(spellId, out var entries)) return rows;
        var ruled = new List<Dofus2EffectRow>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var rule = entries.FirstOrDefault(e => e.Fits(row) && (row.Duration != 0 || e.Rule.OnTheSpot)
                && (e.Nth is null || e.Nth == rows.Take(i + 1).Count(e.Fits)))?.Rule;
            if (rule?.Skip != true) ruled.Add(rule is null ? row : row with { Rule = rule });
        }
        return ruled;
    }

    /// <summary>What a row waits for; None when it works at once, as every row without a duration does unless the file says otherwise.</summary>
    public static Dofus2Trigger Of(int spellId, Dofus2EffectRow row) => Find(spellId, row)?.On ?? Dofus2Trigger.None;

    /// <summary>How long a row works once it is set off; 0, its own duration.</summary>
    public static int TurnsOf(int spellId, Dofus2EffectRow row) => Find(spellId, row)?.Turns ?? 0;

    private static Dofus2RowRule? Find(int spellId, Dofus2EffectRow row) => row.Rule
        ?? (All.Value.TryGetValue(spellId, out var entries) ? entries.FirstOrDefault(e => e.Nth is null && e.Fits(row) && (row.Duration != 0 || e.Rule.OnTheSpot))?.Rule : null);

    public static Dofus2Trigger Of(int element) => element switch
    {
        96 => Dofus2Trigger.Water, 97 => Dofus2Trigger.Earth, 98 => Dofus2Trigger.Air, 99 => Dofus2Trigger.Fire, _ => Dofus2Trigger.Neutral,
    };
}
