using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>How much a blow or a heal comes to, worked out as the client does.</summary>
internal static class Blow
{
    /// <summary>How somebody is hit: from the side and from behind it hurts more.</summary>
    private const int FromTheSide = 10, FromBehind = 25;

    /// <summary>What stops a blow leaves four fifths of it.</summary>
    private const double Blocked = 0.8;

    /// <summary>Up to so many cells away it counts as close.</summary>
    private const int CloseBy = 2;

    /// <summary>What the second number of a blow or a heal lets in: what the caster adds, and what the target takes away.</summary>
    [Flags]
    private enum Counts
    {
        Caster = 1,
        Target = 2,
        Both = Caster | Target,
    }

    private static Counts CountsOf(SpellEffect effect, int level) => effect.Values.Count > 1 && !EffectAction.IsBetween(effect.Action) ? (Counts)effect.Values[1].Rounded(level) : Counts.Both;

    public static int Damage(Fighter caster, Fighter target, SpellEffect effect, Element element, int level, int amount, int bonus, bool indirect)
    {
        Counts counts = CountsOf(effect, level);
        bool casters = counts.HasFlag(Counts.Caster), targets = counts.HasFlag(Counts.Target);
        float blow = amount;
        // Light hits with the best element of the caster, and it is that one that the target resists.
        Element against = element == Element.Light ? caster.BestElement() : element;
        bool facing = effect.ByFacing && element != Element.Neutral;
        if (casters)
            blow *= 1 + Mastery(caster, target, effect, element, heals: false, facing) / 100f;
        if (targets)
            blow *= Left(target, against, effect.Critical, facing && IsFromBehind(caster, target));
        if (facing)
            blow *= (100 + Facing(caster, target)) / 100f;
        int more = casters ? caster.Stat(FighterStat.DamageInflicted) + (indirect ? caster.Stat(FighterStat.IndirectDamage) : 0) + bonus : 0;
        blow *= (100 + Math.Max(-50, more) - (targets ? target.Stat(FighterStat.DamageReduction) : 0)) / 100f;
        if (caster != target)
            blow *= caster.Who.Strength / 100f;
        return Math.Max(1, Round(blow));
    }

    public static int Heal(Fighter caster, Fighter target, SpellEffect effect, Element element, int level, int amount, int bonus)
    {
        Counts counts = CountsOf(effect, level);
        float heal = amount;
        if (counts.HasFlag(Counts.Caster))
            heal *= (1 + Mastery(caster, target, effect, element, heals: true) / 100f) * (100 + caster.Stat(FighterStat.HealsPerformed) + bonus) / 100f;
        if (counts.HasFlag(Counts.Target))
            heal -= heal * (target.Stat(FighterStat.HealingResistance) / 10) / 100f; // it goes by the thousand
        return Math.Max(1, Round(heal));
    }

    /// <summary>Health taken from somebody else: no mastery makes it more.</summary>
    public static int Stolen(Fighter caster, Fighter target, int amount)
    {
        float heal = amount * (100f + caster.Stat(FighterStat.LifeStolen)) / 100f;
        return Math.Max(0, (int)MathF.Floor(heal - heal * target.Stat(FighterStat.HealingResistance) / 1000f));
    }

    /// <summary>Armour that takes the blows instead of health: more by who gives it and by who gets it, and up to a share of health.</summary>
    public static int Armor(Fighter caster, Fighter target, SpellEffect effect, int level, int amount, int bonus)
    {
        const int byGiver = 1, byWhoGetsIt = 2;
        int counts = effect.Values.Count > 1 ? effect.Values[1].Rounded(level) : byGiver | byWhoGetsIt;
        int more = ((counts & byGiver) != 0 && caster != target ? caster.Stat(FighterStat.ArmorGiven) : 0)
            + ((counts & byWhoGetsIt) != 0 ? target.Stat(FighterStat.ArmorReceived) : 0);
        // The client works it out in floats too, rounded down after each step: 90 and 30 % more are 116 there, not 117.
        static int Apply(int value, int modifier) => (int)(value * Math.Max(0, 1 + modifier / 100f));
        int armor = Apply(amount, more);
        if (effect.Values.Count > 2 && (Element)effect.Values[2].Rounded(level) is not Element.Neutral and var element)
            armor = Apply(armor, Mastery(caster, target, effect, element, heals: false));
        if (counts != 0)
            armor = Apply(armor, bonus);
        return Math.Clamp(armor, 0, target.RoomForArmor);
    }

    /// <summary>The third number of a blow or a heal: a share of somebody's health in place of an amount.</summary>
    public static int Share(int amount, int of, Fighter caster, Fighter target)
    {
        int health = of switch
        {
            1 => caster.MostHealth,
            2 => caster.Health,
            3 => caster.MostHealth - caster.Health,
            4 => target.MostHealth,
            5 => target.Health,
            6 => target.MostHealth - target.Health,
            _ => 100,
        };
        return Percent(health, amount);
    }

    // Keep the product wide until after division, including for large phase thresholds.
    internal static int Percent(int amount, int percent) =>
        (int)Math.Clamp(Math.Floor((long)amount * percent / 100d + 0.5), int.MinValue, int.MaxValue);

    internal static int TruncatedPercent(int amount, int percent, int extra = 0) =>
        (int)Math.Clamp((long)amount * percent / 100 + extra, int.MinValue, int.MaxValue);

    public static int Round(float number) => (int)Math.Clamp(Math.Floor((double)number + 0.5), int.MinValue, int.MaxValue);

    public static int AfterBlock(int amount) => (int)Math.Ceiling(amount * Blocked);

    private static int Facing(Fighter caster, Fighter target)
    {
        if (caster == target || caster.Cell == target.Cell)
            return 0;
        int way = Fight.Towards(target.Cell, caster.Cell);
        return way == target.Direction ? 0 : way == (target.Direction + 4) % 8 ? FromBehind : FromTheSide;
    }

    public static bool IsFromTheSide(Fighter caster, Fighter target) => Facing(caster, target) == FromTheSide;

    public static bool IsFromBehind(Fighter caster, Fighter target) => target.Who.Kind != ActorKind.Ground && Facing(caster, target) == FromBehind;

    /// <summary>Whether an effect counts as one at close quarters: by the distance, unless it says so itself (fcT.b of the client).</summary>
    public static bool IsMelee(SpellEffect effect, Fighter caster, Fighter target) =>
        effect.Has(EffectMark.Close) || (!effect.Has(EffectMark.Far) && caster.DistanceTo(target) <= CloseBy);

    /// <summary>All that adds to an amount of an element, besides what is added at the end.</summary>
    private static int Mastery(Fighter caster, Fighter target, SpellEffect effect, Element element, bool heals, bool facing = false)
    {
        int all = caster.Stat(FighterStat.ElementalMastery) + caster.Own(element, FighterStat.FireMastery)
            + caster.Stat(effect.Critical ? FighterStat.CriticalMastery : FighterStat.NonCriticalMastery)
            + caster.Stat(IsMelee(effect, caster, target) ? FighterStat.MeleeMastery : FighterStat.DistanceMastery);
        if (heals)
            all += caster.Stat(FighterStat.HealingMastery);
        else if (facing && IsFromBehind(caster, target))
            all += caster.Stat(FighterStat.RearMastery);
        if (effect.Has(EffectMark.SingleTarget))
            all += caster.Stat(FighterStat.SingleTargetMastery);
        if (effect.Has(EffectMark.Area))
            all += caster.Stat(FighterStat.AreaMastery);
        if (2L * caster.Health < caster.MostHealth)
            all += caster.Stat(FighterStat.BerserkMastery);
        return all;
    }

    /// <summary>How much of a blow is left after a resistance: each hundred takes a fifth away, and never more than nine tenths.</summary>
    private static float Left(Fighter target, Element element, bool critical, bool fromBehind)
    {
        int resistance = target.Stat(FighterStat.ElementalResistance) + target.Own(element, FighterStat.FireResistance)
            + (critical ? target.Stat(FighterStat.CriticalResistance) : 0) + (fromBehind ? target.Stat(FighterStat.RearResistance) : 0);
        return Math.Max(0.1f, MathF.Ceiling(100 * MathF.Pow(0.8f, resistance / 100f)) / 100);
    }
}
