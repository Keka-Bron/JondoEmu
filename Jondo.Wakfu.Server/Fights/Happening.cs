using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>When, in the course of an effect, those that wait for it are set off; the numbers are the lists of <see cref="SpellEffect.Triggers"/>.</summary>
public enum Moment
{
    BeforeWorkingOut = 0,
    BeforeDoing = 1,
    AfterDoing = 3,
    AfterAll = 4,

    /// <summary>For what is not an effect: a turn that starts, a spell that is cast…</summary>
    Event = 5,
}

/// <summary>Something that goes on in a fight and may set off what waits for it: an effect, or an event of the fight itself.</summary>
internal sealed class Happening(IReadOnlySet<int> ids, Fighter? caster, Fighter? target)
{
    public IReadOnlySet<int> Ids { get; private set; } = ids;

    /// <summary>An attempted transfer or move may still signal its own scripted events.</summary>
    public void SkipChange(SpellEffect effect)
    {
        // A table row can repeat the standard change id alongside an unrelated signal.
        int change = FightEvent.ChangeOf(effect);
        if (change > 0)
            Ids = Ids.Where(id => id != change).ToHashSet();
    }
    public Fighter? Caster { get; } = caster;
    public Fighter? Target { get; set; } = target;

    /// <summary>For a spell that is cast, the cell it goes to and whoever stands there.</summary>
    public (Cell Cell, Fighter? Standing)? Aimed { get; init; }

    /// <summary>The cell that a spell goes to instead, once something has turned it aside.</summary>
    public Cell? Elsewhere { get; set; }

    // Cast events are delivered to the caster's listeners. Their external
    // target, however, is the original occupant (possibly nobody).
    public Fighter? OutsideTarget => Aimed is { } aim ? aim.Standing : Target;

    /// <summary>It happens to the whole fight and not to somebody: all those who wait for it hear of it, once each.</summary>
    public bool ToAll { get; init; }

    /// <summary>Null for an event.</summary>
    public SpellEffect? Effect { get; init; }
    public FightSpell? Spell { get; init; }

    // Cast events carry the spell's element. Individual blows and heals can
    // differ from it. Paying for the spell has no element of its own.
    public Element? TriggeringElement => Effect is { } effect
        ? effect.DamageElement ?? EffectAction.HealElement(effect.Action)
        : Aimed is not null ? Spell?.Element : null;

    /// <summary>Whether it comes from a state, or from something on the ground, and not from the spell itself.</summary>
    public bool Indirect { get; init; }

    /// <summary>Whether it is something on the ground that does it.</summary>
    public bool OfGround { get; init; }

    /// <summary>How much it comes to: those set off before it is done may change it.</summary>
    public int Value { get; set; }

    /// <summary>It turns out to be something more once it is done, such as a blow that has been blocked.</summary>
    internal void IsAlso(int id) => Ids = new HashSet<int>(Ids) { id };

    /// <summary>Whether it was a critical blow, and whether it has been blocked.</summary>
    public bool Critical { get; init; }
    public bool Blocked { get; set; }

    /// <summary>The state it comes from, if it does.</summary>
    public int State { get; init; }
    public int AppliedState { get; init; }

    /// <summary>What was paid: action, movement and wakfu points.</summary>
    public (int Action, int Movement, int Wakfu) Cost { get; init; }

    /// <summary>What it would come to on somebody else.</summary>
    public Func<Fighter, int>? WorkOut { get; set; }

    /// <summary>In hundredths, added up to what the damage inflicted adds.</summary>
    public int Bonus { get; set; }

    public static Happening Of(int id, Fighter who, Fighter? target = null) => new(new HashSet<int> { id }, who, target ?? who);
}

/// <summary>What sets effects off, by the client's numbers.</summary>
public static class FightEvent
{
    public const int Heal = 1, Damage = 2;

    /// <summary>A turn of the holder starts; it is about to end, and it ends.</summary>
    public const int TurnStart = 1001, TurnEnd = 1002, TurnEnding = 1037;

    public const int RoundStart = 1003, RoundEnd = 1004, AnyTurnStart = 1005, Death = 1010, BeforeCast = 1024, AfterCast = 1025;

    /// <summary>The same two for a weapon, which is no spell; and a hit, of either, that is a critical one.</summary>
    public const int BeforeWeapon = 1018, AfterWeapon = 1015, CriticalHit = 1016;

    /// <summary>What a spell does is about to begin, once it has been paid: for whoever casts it and for whoever is aimed at.</summary>
    public const int SpellBegins = 500;

    /// <summary>Somebody pays points to get away from an enemy: that enemy is the one who does it to it.</summary>
    public const int Locked = 1032;

    /// <summary>
    /// Somebody gets away from an enemy that locks it without paying anything for it, and it is the one who does it. The client only has the number: those who wait for it are
    /// what a Masqueraider has for its mobility (Coward Mask, Fancy Footwork), Fluctuation, that marks the enemy it was with, and the state of all the bosses that lets them lock
    /// nobody else in that turn, which waits as well for <see cref="Locked"/>.
    /// </summary>
    public const int Escapes = 1042;

    /// <summary>What the lock of an enemy costs, of each kind of points (the client's own words for its actions 1077 and 1078, whose fdO and fdP name these).</summary>
    public const int LockTakesAction = 2241, LockTakesMovement = 2242;

    /// <summary>
    /// Somebody goes on foot from a cell to the next one. Only the number is in the client: a trail of mucus or of slime is left at the start of a turn, at its end and at this,
    /// where there is none yet; and whoever is perched is no longer so.
    /// </summary>
    public const int Steps = 1029;

    /// <summary>
    /// Somebody that was carried is let go of. Only the number: at it whoever carries has no longer the state of carrying, and what goes by the distance to others is looked at
    /// again for who was carried, as with a push or a teleport.
    /// </summary>
    public const int LetGo = 1031;

    /// <summary>
    /// Somebody goes through a portal. Only the number: it is with the push, the pull, the swap and the teleport in all the links that a movement that is not on foot breaks (K'mir,
    /// Cavalcade, the Black Widow), and by itself in what an Eliotrope has for its portals (Transitory, Final Shield).
    /// </summary>
    public const int ThroughGate = 1045;

    /// <summary>
    /// Somebody that cannot be brought back falls. Only the number: those who wait for it count who is left of their side, and it goes with being out of play or knocked out in
    /// the rows that are for players as well.
    /// </summary>
    public const int DiesForGood = 1041;

    /// <summary>Others come in the middle of a fight, as the waves of a rift do.</summary>
    public const int Reinforcements = 1048;

    /// <summary>A blow that has been blocked (fbI.c of the client).</summary>
    public const int BlockedBlow = 2233;

    /// <summary>Somebody pushed is stopped by something, and what it loses for it.</summary>
    public const int Collision = 204, LossByCollision = 2254;

    /// <summary>
    /// Something is put down on the ground; what has a body is broken by blows; and anything goes from it, once it is no longer there. The client only has their numbers: what
    /// they are is told by the rows that wait for them (Vampyrmortis lets go when its platform is broken, and Robowl goes on when none of his glyphs is left).
    /// </summary>
    public const int PutDown = 1035, Broken = 1033, Cleared = 1036;

    /// <summary>Somebody comes back from being knocked out.</summary>
    public const int ComesBack = 1011;

    /// <summary>The fight begins, before its first round; somebody has fallen, and somebody will not come back.</summary>
    public const int FightStart = 1028, KnockedOut = 1013, OutOfPlay = 1012;

    /// <summary>
    /// The fight ends, with its gains still to be worked out (the flasks of wisdom and of prospecting give theirs then, and the potion of regeneration its health); a side has
    /// won it, which is what the dishes that last for some fights count; and it is over for whoever was in it, won or not (the ways of running come back then).
    /// </summary>
    public const int FightEnds = 1026, FightWon = 1030, FightOver = 1043;

    private const int FromBehind = 29, Area = 2215, SingleTarget = 2216, Far = 2217, Close = 2218, Indirect = 2268;

    /// <summary>Either of the two teleports, that of the caster and that of the target (fdQ of the client, from which both come).</summary>
    private const int Teleport = 189;

    /// <summary>Somebody walks: what a fighter pays with its movement points when it is for no spell.</summary>
    private const int Walk = 74;

    /// <summary>A spell of a Huppermage gives or takes some of its breeze.</summary>
    private const int Breeze = 2246;

    /// <summary>
    /// Somebody goes from one hour of its dial to another. The hour of the Xelor goes on "with each WP used": it hears of those of
    /// spells by themselves, and of the only other ones there are by this. What waits for any movement names it too.
    /// </summary>
    public const int ByDial = 1047;

    /// <summary>Somebody pays with some of its points; for a spell there are others of each.</summary>
    internal static Happening Paid(Fighter who, int action, int movement, int wakfu, FightSpell? spell)
    {
        HashSet<int> ids = [];
        foreach (var (paid, any, forSpell) in new[] { (action, 55, 2234), (movement, 65, 2188), (wakfu, 60, 2263) })
            if (paid > 0)
                ids.UnionWith(spell is null ? [any] : [any, forSpell]);
        if (movement > 0 && spell is null)
            ids.Add(Walk);
        if (spell is { Breeze: not 0 })
            ids.Add(Breeze);
        return new Happening(ids, who, who) { Cost = (action, movement, wakfu), Spell = spell };
    }

    /// <summary>The points that the lock of an enemy has taken from who gets away: for the client they are spent too (fdO.baO and fdP.baO).</summary>
    internal static Happening LockCost(Fighter who, int action, int movement)
    {
        const int spent = 76;
        return new Happening(new HashSet<int> { spent, action > 0 ? 55 : 65, action > 0 ? LockTakesAction : LockTakesMovement }, who, who) { Cost = (action, movement, 0), Value = action + movement };
    }

    /// <summary>All that somebody may be waiting for of an effect.</summary>
    internal static IReadOnlySet<int> Of(SpellEffect effect, bool indirect, bool fromBehind)
    {
        HashSet<int> ids = [0, .. effect.Triggers.ElementAtOrDefault(6) ?? []];
        if (effect.DamageElement is { } element)
        {
            ids.Add(Damage);
            if (element switch
                {
                    Element.Fire => 5, Element.Water => 6, Element.Air => 7, Element.Earth => 8, Element.Stasis => 9, Element.Light => 11, _ => 0,
                } is > 0 and var its)
                ids.Add(its);
            if (fromBehind)
                ids.Add(FromBehind);
            if (indirect)
                ids.Add(Indirect);
            foreach (var (mark, id) in new[] { (EffectMark.Area, Area), (EffectMark.SingleTarget, SingleTarget), (EffectMark.Far, Far), (EffectMark.Close, Close) })
                if (effect.Has(mark))
                    ids.Add(id);
        }
        else if (EffectAction.HealElement(effect.Action) is not null)
            ids.Add(Heal);

        if (effect.Action == EffectAction.LifeStealHeal)
            ids.Add(20);
        if (Movement(effect.Action) is > 0 and var moves)
            ids.Add(moves);
        if (effect.Action is EffectAction.TeleportCaster or EffectAction.TeleportTarget)
            ids.Add(Teleport);
        if (StatEvent(effect) is > 0 and var change)
            ids.Add(change);
        return ids;
    }

    internal static int ChangeOf(SpellEffect effect) => effect.Action switch
    {
        EffectAction.AnyGain or EffectAction.AnyLoss => StatEvent(effect),
        // Only rows that explicitly announce a pickup or landing emit these signals.
        EffectAction.Carry => 2224,
        EffectAction.Throw => 2158,
        _ => Movement(effect.Action),
    };

    /// <summary>Whether it tells of what a breed gathers, from the Feca to the Foggernaut: one number for more and another for less.</summary>
    internal static bool IsOfGauge(int id) => id is >= 2283 and <= 2314;

    private static int StatEvent(SpellEffect effect) =>
        StatChange.Of(effect) is { } change && OfStat(change.Stat) is { Gain: > 0 } both
            ? change.Sign > 0 ? both.Gain : both.Loss
            : 0;

    private static int Movement(int action) => action switch
    {
        EffectAction.Swap => 184, EffectAction.Push => 187, EffectAction.Pull => 188, EffectAction.Kill => 192, EffectAction.Approach => 193,
        EffectAction.GoAway => 194, EffectAction.TeleportCaster => 197, EffectAction.TeleportTarget => 198, EffectAction.Summon => 2130,
        EffectAction.TakeState => 2225, EffectAction.PutState => 2226, EffectAction.ActionPointsGain => 51, EffectAction.ActionPointsBoost => 53,
        EffectAction.ActionPointsLoss => 77, EffectAction.ActionPointsLower => 78, EffectAction.MovementPointsGain => 61,
        EffectAction.MovementPointsBoost => 63, EffectAction.MovementPointsLoss => 79, EffectAction.MovementPointsLower => 80,
        EffectAction.WakfuPointsGain => 67, EffectAction.WakfuPointsLoss => 68, EffectAction.WakfuPointsBoost => 69, EffectAction.WakfuPointsLower => 70, EffectAction.ArmorGain or EffectAction.ArmorGift => 2235,
        EffectAction.ArmorLoss => 2236, _ => 0,
    };

    /// <summary>The numbers of having more of something and of having less.</summary>
    private static (int Gain, int Loss) OfStat(FighterStat stat) => stat switch
    {
        FighterStat.Lock => (211, 212), FighterStat.Dodge => (209, 210), FighterStat.CriticalHit => (222, 221), FighterStat.Range => (205, 206),
        FighterStat.RearMastery => (213, 214), FighterStat.RearResistance => (215, 216), FighterStat.HealingMastery => (181, 182),
        FighterStat.ElementalMastery => (121, 122), FighterStat.FireMastery => (161, 162), FighterStat.WaterMastery => (131, 132),
        FighterStat.EarthMastery => (141, 142), FighterStat.AirMastery => (151, 152), FighterStat.ElementalResistance => (71, 72),
        FighterStat.FireResistance => (111, 112), FighterStat.WaterResistance => (81, 82), FighterStat.EarthResistance => (91, 92),
        FighterStat.AirResistance => (101, 102), FighterStat.Initiative => (173, 174), FighterStat.DamageInflicted => (245, 246),
        FighterStat.CriticalMastery => (217, 218), FighterStat.CriticalResistance => (219, 220), FighterStat.Willpower => (2255, 2256),
        FighterStat.Block => (223, 224), FighterStat.ArmorLimit => (2315, 2316), FighterStat.ArmorErosion => (2317, 2318),
        FighterStat.StasisMastery => (165, 166), FighterStat.StasisResistance => (115, 116), FighterStat.IndirectDamage => (241, 242),
        FighterStat.MeleeMastery => (225, 226), FighterStat.DistanceMastery => (227, 228), FighterStat.SingleTargetMastery => (229, 230),
        FighterStat.AreaMastery => (231, 232), FighterStat.BerserkMastery => (233, 234), FighterStat.LightMastery => (167, 168),
        FighterStat.LightResistance => (117, 118), FighterStat.QuadramentalBreeze => (2244, 2245), FighterStat.HealsPerformed => (239, 240),
        FighterStat.OuginakResource => (2252, 2253), FighterStat.ArmorGiven => (2264, 2265), FighterStat.ArmorReceived => (2266, 2267),
        FighterStat.StasisPoints => (2272, 2273),
        >= FighterStat.FecaResource and <= FighterStat.FoggernautResource => (2283 + 2 * (stat - FighterStat.FecaResource), 2284 + 2 * (stat - FighterStat.FecaResource)),
        _ => default,
    };
}
