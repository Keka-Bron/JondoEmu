using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the worn items change of one spell or another: a class set lowers a cost, lengthens a range, frees a line of sight.</summary>
/// <remarks>The same effect can name several spells on one item, so these are read from the template's lines and never kept with the item.</remarks>
internal sealed class Dofus2SpellBoosts
{
    // CharacterSpellModificationTypeEnum of the client, by item effect; 294 is a range taken away.
    private static readonly Dictionary<int, (uint Type, int Sign)> Types = new()
    {
        [281] = (Range, 1), [282] = (Rangeable, 1), [283] = (Damage, 1), [284] = (Heal, 1), [285] = (ApCost, 1), [286] = (Interval, 1),
        [287] = (Critical, 1), [288] = (Line, 1), [289] = (Sight, 1), [290] = (PerTurn, 1), [291] = (PerTarget, 1), [292] = (IntervalSet, 1),
        [293] = (BaseDamage, 1), [294] = (Range, -1),
    };

    public const uint Rangeable = 1, Damage = 2, BaseDamage = 3, Heal = 4, ApCost = 5, Interval = 6, IntervalSet = 7, Critical = 8, Line = 9,
        Sight = 10, PerTurn = 11, PerTarget = 12, Range = 13;

    private readonly Dictionary<(int Spell, uint Type), int> _sums = [];

    public static Dofus2SpellBoosts Of(IEnumerable<Dofus2Item> items)
    {
        var boosts = new Dofus2SpellBoosts();
        foreach (var item in items.Where(i => i.Position != Dofus2Items.Bag))
            foreach (var line in Dofus2Items.Template(item.Gid)?.Lines ?? [])
                if (Types.TryGetValue(line.Id, out var kind))
                {
                    // "Out of a line" and the like carry no amount: being there is enough.
                    int amount = line.Value == 0 && kind.Type is Rangeable or Line or Sight ? 1 : line.Value;
                    boosts._sums[(line.Num, kind.Type)] = boosts.Sum(line.Num, kind.Type) + kind.Sign * amount;
                }
        return boosts;
    }

    public int Sum(int spell, uint type) => _sums.GetValueOrDefault((spell, type));

    /// <summary>The spell as its wearer casts it, reckoned as the client does.</summary>
    public Dofus2SpellLevel? Apply(Dofus2SpellLevel? spell)
    {
        if (spell is null || !_sums.Keys.Any(k => k.Spell == spell.SpellId)) return spell;
        int Of(uint type) => Sum(spell.SpellId, type);
        return spell with
        {
            Range = Math.Max(spell.MinRange, spell.Range + Of(Range)),
            RangeBoosts = spell.RangeBoosts || Of(Rangeable) > 0,
            ApCost = Math.Max(0, spell.ApCost - Of(ApCost)),
            CastInterval = Of(IntervalSet) > 0 ? Of(IntervalSet) : Math.Max(0, spell.CastInterval - Of(Interval)),
            CriticalHit = spell.CriticalHit > 0 ? Math.Max(2, spell.CriticalHit - Of(Critical)) : 0,
            InLine = spell.InLine && Of(Line) == 0,
            NeedsSight = spell.NeedsSight && Of(Sight) == 0,
            // None at all means as many as one likes, which nothing adds to.
            MaxCastPerTurn = spell.MaxCastPerTurn > 0 ? spell.MaxCastPerTurn + Of(PerTurn) : 0,
            MaxCastPerTarget = spell.MaxCastPerTarget > 0 ? spell.MaxCastPerTarget + Of(PerTarget) : 0,
        };
    }

    /// <summary>One entry per spell and change: the client reads the first it finds.</summary>
    public List<CharacterSpellModification> Sheet() => _sums.Where(s => s.Value != 0).OrderBy(s => s.Key).Select(s => new CharacterSpellModification
    {
        SpellId = (uint)s.Key.Spell, ModificationType = s.Key.Type, Value = new CharacterBaseCharacteristic { ObjectsAndMountBonus = s.Value },
    }).ToList();
}
