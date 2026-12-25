using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The spells of the client's tables with the numbers a fight uses. Of what a spell does only its blows and its plain
/// heals are taken, those of a hit that is not critical; states, areas and movements are left out.
/// </summary>
public sealed class FightSpells(SpellBook book)
{
    /// <summary>Two actions that only gather other effects and carry them out.</summary>
    private const int Group = 330, GroupOnTargets = 345;

    /// <summary>How deep groups are followed; the client's own never go past a few.</summary>
    private const int Deepest = 6;

    /// <summary>The active spells a breed has at a level, which is also the level they are cast at.</summary>
    public IReadOnlyList<FightSpell> OfBreed(int breed, int level) =>
        [.. book.Of(breed, level).Where(spell => !spell.IsPassive).Select(spell => Of(spell, level, _ => 0))];

    public IReadOnlyList<FightSpell> OfMonster(Monster monster, int level) =>
    [
        .. from known in monster.Spells
           let spell = book.Spell(known.Spell)
           where spell is not null
           select Of(spell, known.At(level), stat => monster.At(stat, level)),
    ];

    /// <param name="stat">What the caster has of each thing: its mastery is already in the numbers given back.</param>
    public FightSpell Of(Spell spell, int level, Func<FighterStat, int> stat)
    {
        List<FightEffect> effects =
            [.. book.EffectsOf(spell, level, critical: false).SelectMany(effect => Plain(effect, level, stat, Deepest))];
        if (effects.Exists(effect => EffectKind.IsDamage(effect.Kind)))
            effects.RemoveAll(effect => !EffectKind.IsDamage(effect.Kind)); // the heal of a blow is for somebody else
        CastRules rules = spell.Cast;
        return new FightSpell(
            spell.Id, spell.Id, level, rules.Cost(FighterStat.ActionPoints, level),
            rules.MinRange.Whole(level), rules.MaxRange.Whole(level), effects)
        {
            MovementCost = rules.Cost(FighterStat.MovementPoints, level),
            WakfuCost = rules.Cost(FighterStat.WakfuPoints, level),
            PerTurn = rules.PerTurn.Whole(level), PerTarget = rules.PerTarget, Cooldown = rules.Cooldown,
            InLineOnly = rules.InLineOnly,
        };
    }

    private IEnumerable<FightEffect> Plain(SpellEffect effect, int level, Func<FighterStat, int> stat, int deep)
    {
        if (deep == 0 || effect.Critical || !effect.IsAt(level) || !Criterion.Holds(effect.Criterion, level)
            || effect.Targets.HasFlag(EffectTargets.Caster))
            return [];
        if (effect.Action is Group or GroupOnTargets)
            return book.Within(effect).SelectMany(inner => Plain(inner, level, stat, deep - 1));
        if (effect.Values.Count == 0 || !(EffectKind.IsDamage(effect.Action) || effect.Action == EffectKind.NeutralHeal))
            return [];

        // Three numbers are a share of somebody's health, which a fight does not work out.
        if (effect.Values.Count > 2)
            return [];
        int mastery = stat(FighterStat.ElementalMastery) + (MasteryOf(effect.DamageElement) is { } own ? stat(own) : 0);
        int amount = (int)MathF.Round(effect.Values[0].Rounded(level) * (1 + mastery / 100f), MidpointRounding.AwayFromZero);
        return amount > 0 ? [new FightEffect(effect.Action, effect.Id, amount)] : [];
    }

    private static FighterStat? MasteryOf(Element? element) => element switch
    {
        Element.Fire => FighterStat.FireMastery,
        Element.Water => FighterStat.WaterMastery,
        Element.Earth => FighterStat.EarthMastery,
        Element.Air => FighterStat.AirMastery,
        _ => null,
    };
}
