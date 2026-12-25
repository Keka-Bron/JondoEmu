using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The spells of the client's tables with the numbers a fight uses.
/// </summary>
public sealed class FightSpells(SpellBook book, IReadOnlyDictionary<int, Monster>? monsters = null)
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

    /// <summary>A monster as it comes to a fight at a level.</summary>
    public Challenger Of(Monster kind, int level, long id, World.Place place)
    {
        int Has(FighterStat stat) => kind.At(stat, level);
        return new Challenger(id, ActorKind.Monster, kind.Id, level, place)
        {
            Health = Math.Max(1, Has(FighterStat.Health)),
            ActionPoints = Has(FighterStat.ActionPoints),
            MovementPoints = Has(FighterStat.MovementPoints),
            WakfuPoints = Has(FighterStat.WakfuPoints),
            Initiative = Has(FighterStat.Initiative),
            Stat = Has,
            Properties = kind.FightProperties,
            Spells = OfMonster(kind, level),
        };
    }

    private Challenger? Summoned(int kind, int level) =>
        monsters?.GetValueOrDefault(kind) is { } monster ? Of(monster, level > 0 ? level : monster.MinLevel, 0, default) : null;

    /// <summary>The levels at which a character has room for one more passive spell.</summary>
    private static readonly int[] RoomForPassives = [10, 20, 30, 50, 100, 200];

    /// <summary>The first passive spells of a breed that there is room for, until a player can choose.</summary>
    public IReadOnlyList<FightSpell> PassivesOf(int breed, int level) =>
    [
        .. book.Of(breed, level).Where(spell => spell.IsPassive).OrderBy(spell => spell.FromLevel).ThenBy(spell => spell.Order)
            .Take(RoomForPassives.Count(from => from <= level)).Select(spell => Of(spell, level)),
    ];

    public FightSpell Of(Spell spell, int level)
    {
        IReadOnlyList<SpellEffect> effects = [.. book.EffectsOf(spell, level, critical: false)];
        FightSpell made = new(spell.Id, spell.Id, level, 0, 0, 0, effects)
        {
            CriticalEffects = [.. book.EffectsOf(spell, level, critical: true)],
            Inside = book.Within, EffectOf = book.Effect, StateOf = book.State, AreaOf = book.Area, SummonOf = Summoned, SpellOf = (id, at) => book.Spell(id) is { } other ? Of(other, at) : null,
            Power = effects.Sum(effect => PowerOf(effect, level, Deepest)),
        };
        return Cast(made, spell.Cast) with { Others = [.. spell.OtherCasts.Select(other => (other.Criterion, Cast(made, other.Cast)))] };
    }

    private static FightSpell Cast(FightSpell spell, CastRules rules) => spell with
    {
        Cost = rules.Cost(FighterStat.ActionPoints, spell.Level),
        MovementCost = rules.Cost(FighterStat.MovementPoints, spell.Level),
        WakfuCost = rules.Cost(FighterStat.WakfuPoints, spell.Level),
        MinRange = rules.MinRange.Whole(spell.Level), MaxRange = rules.MaxRange.Whole(spell.Level),
        PerTurn = rules.PerTurn.Whole(spell.Level), PerTarget = rules.PerTarget, Cooldown = rules.Cooldown,
        InLineOnly = rules.InLineOnly, OnFreeCellOnly = rules.OnFreeCellOnly, OnItself = rules.OnItself, RangeCanGrow = rules.RangeCanGrow,
    };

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
