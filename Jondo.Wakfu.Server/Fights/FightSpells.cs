using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The spells of the client's tables with the numbers a fight uses.
/// </summary>
public sealed class FightSpells(SpellBook book, IReadOnlyDictionary<int, Monster>? monsters = null)
{
    /// <summary>The sides from which the client can show the kinds that it has not drawn from them all.</summary>
    public IReadOnlyDictionary<int, string> Sides { get; init; } = new Dictionary<int, string>();

    /// <summary>How deep groups are followed; the client's own never go past a few.</summary>
    private const int Deepest = 6;

    /// <summary>How many numbers say each state a monster is always in.</summary>
    private const int NumbersOfState = 3;

    /// <summary>The active spells a breed has at a level, which is also the level they are cast at.</summary>
    public IReadOnlyList<FightSpell> OfBreed(int breed, int level) =>
        [.. book.Of(breed, level).Where(spell => !spell.IsPassive).Select(spell => Of(spell, level))];

    public IReadOnlyList<FightSpell> OfMonster(Monster monster, int level) =>
    [
        .. from known in monster.Spells
           let spell = book.Spell(known.Spell)
           where spell is { IsPassive: false }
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
            // The timeline takes the gauge, which is never below nothing; the Nanny Larva has -10 in the table.
            Initiative = Math.Max(0, Has(FighterStat.Initiative)),
            Stat = Has,
            Properties = kind.FightProperties,
            WorldProperties = kind.WorldProperties,
            Radius = kind.Radius, Height = kind.Height, Ways = DrawnSides.WaysOf(Sides, kind.Id),
            Spells = OfMonster(kind, level),
            Passives =
            [
                .. kind.States.Chunk(NumbersOfState).Where(each => each.Length == NumbersOfState).Select(each => Being(each[0], each[1] < 0 ? level : each[1])),
                .. from known in kind.Spells let spell = book.Spell(known.Spell) where spell is { IsPassive: true } select Of(spell, known.At(level)),
            ],
        };
    }

    private Challenger? Summoned(int kind, int level) =>
        monsters?.GetValueOrDefault(kind) is { } monster ? Of(monster, level > 0 ? level : monster.MinLevel, 0, default) : null;

    /// <summary>Those spells of a deck, without its empty places.</summary>
    public IReadOnlyList<FightSpell> Of(IEnumerable<int> deck, int level) =>
        [.. deck.Where(id => id != 0).Select(book.Spell).OfType<Spell>().Select(spell => Of(spell, level))];

    /// <summary>The passive spells a breed has at a level; no character has room for all of them.</summary>
    public IReadOnlyList<FightSpell> PassivesOf(int breed, int level) =>
        [.. book.Of(breed, level).Where(spell => spell.IsPassive).Select(spell => Of(spell, level))];

    public FightSpell Of(Spell spell, int level)
    {
        IReadOnlyList<SpellEffect> effects = [.. book.EffectsOf(spell, level, critical: false)];
        FightSpell made = new(spell.Id, spell.Id, level, 0, 0, 0, effects)
        {
            Element = spell.IsOfLight ? Element.Light : spell.Element, IsPassive = spell.IsPassive,
            CriticalEffects = [.. book.EffectsOf(spell, level, critical: true)],
            Power = effects.Sum(effect => PowerOf(effect, level, book.Within)),
            Criterion = spell.Breed > 0 ? "" : spell.Criterion,
        };
        made = With(made);
        return Cast(made, spell.Cast) with { Others = [.. spell.OtherCasts.Select(other => (other.Criterion, Cast(made, other.Cast)))] };
    }

    /// <summary>A weapon, or something else that is used on somebody, as if it were a spell.</summary>
    public FightSpell Of(long uid, Item item, IReadOnlyList<SpellEffect> uses)
    {
        IReadOnlyList<SpellEffect> effects = [.. uses.Where(effect => !effect.Critical && effect.IsAt(item.Level))];
        return With(new FightSpell(uid, item.Id, item.Level, item.ActionPoints, item.MinRange, item.MaxRange, effects)
        {
            IsItem = true, MovementCost = item.MovementPoints, WakfuCost = item.WakfuPoints, CriticalEffects = [.. uses.Where(effect => effect.Critical && effect.IsAt(item.Level))],
            NeedsSight = item.InSightOnly, InLineOnly = item.InLineOnly, OnFreeCellOnly = item.OnFreeCellOnly, Power = effects.Sum(effect => PowerOf(effect, item.Level, book.Within)),
        });
    }

    /// <summary>What puts a state on whoever has it, as a passive spell of its own.</summary>
    public FightSpell Being(int state, int level)
    {
        const int anyRow = 223, always = -1;             // the client asks for a row of its table and does not look at it
        var puts = new SpellEffect(anyRow, EffectAction.PutState, 0)
        {
            Area = AreaShape.Point, Targets = EffectTargets.Caster, Chance = new PerLevel(100, 0), MaxLevel = short.MaxValue,
            Values = [new PerLevel(state, 0), new PerLevel(level, 0), new PerLevel(always, 0)],
        };
        return With(new FightSpell(-state, -state, level, 0, 0, 0, [puts]));
    }

    /// <summary>What lends a spell of the client to whoever has it for the whole fight, as a passive spell of its own.</summary>
    public FightSpell Lending(int spell)
    {
        const int anyRow = 289818, always = -1, inTheBar = 3, ofItsOwnLevel = -1;
        var lends = new SpellEffect(anyRow, EffectAction.LendSpell, 0)
        {
            Area = AreaShape.Point, Targets = EffectTargets.Caster, Chance = new PerLevel(100, 0), MaxLevel = short.MaxValue, Turns = new PerLevel(always, 0),
            Values = [new PerLevel(inTheBar, 0), new PerLevel(-1, 0), new PerLevel(spell, 0), new PerLevel(ofItsOwnLevel, 0)],
        };
        long own = -1_000_000L - spell;                  // away from those of the states
        return With(new FightSpell(own, (int)own, 1, 0, 0, 0, [lends])) with { IsOurs = true };
    }

    /// <summary>What an area of the ground does when nobody has left it there with a spell.</summary>
    public FightSpell? Ground(int area) => book.Area(area) is null ? null : With(new FightSpell(area, area, 0, 0, 0, 0, []));

    /// <summary>A bonus of the gauge, which whoever takes it casts on itself.</summary>
    public FightSpell? Bonus(int effect, int level) => book.Effect(effect) is { } row ? With(new FightSpell(effect, effect, level, 0, 0, 0, [row])) : null;

    /// <summary>Gives a spell the tables that what it does may need.</summary>
    public FightSpell With(FightSpell spell) => spell with
    {
        Inside = book.Within, EffectOf = book.Effect, StateOf = book.State, AreaOf = book.Area, SummonOf = Summoned,
        SpellOf = (id, at) => book.Spell(id) is { } other ? Of(other, at) : null,
    };

    private static FightSpell Cast(FightSpell spell, CastRules rules) => spell with
    {
        Cost = rules.Cost(FighterStat.ActionPoints, spell.Level),
        MovementCost = rules.Cost(FighterStat.MovementPoints, spell.Level),
        WakfuCost = rules.Cost(FighterStat.WakfuPoints, spell.Level),
        StasisCost = rules.Cost(FighterStat.StasisPoints, spell.Level),
        Breeze = rules.Cost(FighterStat.QuadramentalBreeze, spell.Level),
        MinRange = rules.MinRange.Whole(spell.Level), MaxRange = rules.MaxRange.Whole(spell.Level),
        PerTurn = rules.PerTurn.Whole(spell.Level), PerTarget = rules.PerTarget, Cooldown = rules.Cooldown,
        NeedsSight = rules.NeedsSight, Diagonally = rules.Diagonally, InLineOnly = rules.InLineOnly, OnFreeCellOnly = rules.OnFreeCellOnly, OnItself = rules.OnItself, RangeCanGrow = rules.RangeCanGrow,
    };

    /// <summary>The blows an enemy next to the caster takes from an effect and from those inside it.</summary>
    internal static int PowerOf(SpellEffect effect, int level, Func<SpellEffect, IEnumerable<SpellEffect>> within, int deep = Deepest)
    {
        bool Allows(SpellEffect row) => Criterion.Holds(row.Criterion, (name, _) => name switch
        {
            "getlevel" => level, "isenemy" or "isennemy" or "getdistancebetweencasterandtarget" => 1, _ => 0,
        });
        if (deep == 0 || effect.Critical || !effect.IsAt(level) || (effect.Targets & (EffectTargets.Caster | EffectTargets.Allies)) != 0
            || !Allows(effect))
            return 0;
        if (effect.DamageElement is not null)
            return effect.Values.Count is 1 or 2 ? effect.Values[0].Rounded(level) : 0;
        if (effect.Action == EffectAction.Group && effect.Values.Count >= 4
            && effect.Values[0].Rounded(level) == 1 && effect.Values[3].Rounded(level) == 1)
        {
            double weight = 0, power = 0;
            foreach (var child in within(effect).Where(child => child.IsAt(level)))
            {
                double chance = child.Chance.At(level);
                if (chance <= 0 || !Allows(child))
                    continue;
                weight += chance;
                power += chance * PowerOf(child, level, within, deep - 1);
            }
            return weight > 0 ? (int)Math.Ceiling(power / weight) : 0;
        }
        if (effect.Action == EffectAction.GroupSomeByLot)
        {
            // Estimate the draw without consuming the fight's random numbers.
            var pool = within(effect).Where(child => child.IsAt(level) && Allows(child)).ToArray();
            int draws = effect.Values.Count == 0 ? 1 : effect.Values[0].Rounded(level);
            if (pool.Length == 0 || draws <= 0)
                return 0;
            double mean = pool.Average(child => PowerOf(child, level, within, deep - 1));
            return (int)Math.Ceiling(mean * Math.Min(draws, pool.Length));
        }
        return effect.Action is EffectAction.Group or EffectAction.GroupOnTargets or EffectAction.GroupOnCells
            or EffectAction.OneAfterAnother or EffectAction.GroupByLevel
            ? within(effect).Sum(inner => PowerOf(inner, level, within, deep - 1))
            : 0;
    }
}
