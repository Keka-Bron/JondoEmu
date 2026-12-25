using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The spells of the client's tables with the numbers a fight uses, those of a hit that is not critical.
/// </summary>
public sealed class FightSpells(SpellBook book)
{
    /// <summary>How deep groups are followed; the client's own never go past a few.</summary>
    private const int Deepest = 6;

    /// <summary>The active spells a breed has at a level, which is also the level they are cast at.</summary>
    public IReadOnlyList<FightSpell> OfBreed(int breed, int level) =>
        [.. book.Of(breed, level).Where(spell => !spell.IsPassive).Select(spell => Of(spell, level))];

    public IReadOnlyList<FightSpell> OfMonster(Monster monster, int level) =>
    [
        .. from known in monster.Spells
           let spell = book.Spell(known.Spell)
           where spell is not null
           select Of(spell, known.At(level)),
    ];

    public FightSpell Of(Spell spell, int level)
    {
        IReadOnlyList<SpellEffect> effects = [.. book.EffectsOf(spell, level, critical: false)];
        CastRules rules = spell.Cast;
        return new FightSpell(
            spell.Id, spell.Id, level, rules.Cost(FighterStat.ActionPoints, level),
            rules.MinRange.Whole(level), rules.MaxRange.Whole(level), effects)
        {
            Inside = book.Within, EffectOf = book.Effect, StateOf = book.State,
            Power = effects.Sum(effect => PowerOf(effect, level, Deepest)),
            MovementCost = rules.Cost(FighterStat.MovementPoints, level),
            WakfuCost = rules.Cost(FighterStat.WakfuPoints, level),
            PerTurn = rules.PerTurn.Whole(level), PerTarget = rules.PerTarget, Cooldown = rules.Cooldown,
            InLineOnly = rules.InLineOnly,
        };
    }

    /// <summary>The blows an enemy next to the caster takes from an effect and from those inside it.</summary>
    private int PowerOf(SpellEffect effect, int level, int deep)
    {
        if (deep == 0 || effect.Critical || !effect.IsAt(level) || (effect.Targets & (EffectTargets.Caster | EffectTargets.Allies)) != 0
            || !Criterion.Holds(effect.Criterion, (name, _) => name switch
            {
                "getlevel" => level, "isenemy" or "isennemy" or "getdistancebetweencasterandtarget" => 1, _ => 0,
            }))
            return 0;
        if (effect.DamageElement is not null)
            return effect.Values.Count is 1 or 2 ? effect.Values[0].Rounded(level) : 0;
        return effect.Action is EffectAction.Group or EffectAction.GroupOnTargets or EffectAction.GroupOnCells
            or EffectAction.OneAfterAnother or EffectAction.GroupByLevel
            ? book.Within(effect).Sum(inner => PowerOf(inner, level, deep - 1))
            : 0;
    }
}
