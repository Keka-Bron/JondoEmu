using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Gobgobs;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The creatures an Osamodas captures in its fights and calls to them.</summary>
public sealed partial class Fight
{
    /// <summary>In turns of the table, from the one in which a creature comes back until it can be called again.</summary>
    private const int Recharge = 4, LongestRecharge = 10;

    /// <summary>What a summon of the Gobgob may have less of: health, masteries and resistances by one share, and these by the other.</summary>
    private static readonly HashSet<FighterStat>
        MainStats =
        [
            FighterStat.Health, FighterStat.VirtualHealth, FighterStat.ElementalMastery, FighterStat.FireMastery, FighterStat.WaterMastery, FighterStat.EarthMastery, FighterStat.AirMastery,
            FighterStat.ElementalResistance, FighterStat.FireResistance, FighterStat.WaterResistance, FighterStat.EarthResistance, FighterStat.AirResistance,
        ],
        OtherStats = [FighterStat.Lock, FighterStat.Dodge, FighterStat.Initiative];

    /// <summary>Puts a beaten monster in the Gobgob of who has beaten it, if it is one of those that can be captured.</summary>
    internal void Capture(Fighter caster, Fighter target, SpellEffect effect)
    {
        if (target is { Who.Kind: ActorKind.Monster, Summoner: null } && target.Has(FightProperty.CanBeCaptured) && !target.Has(FightProperty.CannotBeCaptured)
            && caster.Who.Gobgob?.Add(target.Who.Breed) is { } place)
            Tell(Of(caster, target, effect, place) with { Outcome = EffectExecution.Captured });
    }

    /// <summary>Whether a creature is in its place: neither in the fight nor resting from it.</summary>
    internal bool IsReady(Fighter master, Captive? creature) =>
        creature is not null
        && !_fighters.Exists(each => each.Present && each.Summoner == master && each.Captive == creature.Place)
        && (!master.CameBack.TryGetValue(creature.Place, out int round) || _round - round >= Math.Clamp(Recharge + master.Stat(FighterStat.GobgobRecharge), 0, LongestRecharge));

    /// <summary>Calls the chosen creature, at the level of who calls it.</summary>
    /// <param name="main">How much it has of what makes it strong, in hundredths.</param>
    /// <param name="rest">The same for its lock, its dodge and its initiative.</param>
    /// <param name="after">How many turns after the one of its master comes its own.</param>
    internal bool SummonCaptive(Fighter master, SpellEffect effect, Func<int, int, Challenger?> summonOf, Cell cell, int main, int rest, int after,
        Happening? arrival = null)
    {
        if (master.Who.Gobgob is not { } gobgob || gobgob.At(gobgob.Chosen) is not { } creature || !IsReady(master, creature)
            || summonOf(creature.Kind, master.Who.Level) is not { } kind)
            return false;
        int Has(FighterStat stat, int value) => Blow.Percent(value, MainStats.Contains(stat) ? main : OtherStats.Contains(stat) ? rest : 100);
        Challenger who = kind with
        {
            Name = creature.Name,
            Health = Math.Max(1, Has(FighterStat.Health, kind.Health)),
            Initiative = Has(FighterStat.Initiative, kind.Initiative),
            Stat = stat => Has(stat, kind.Stat(stat)),
        };
        return Summon(master, effect, who, cell, master.Team, null, after, captive: (creature.Place, main / 100f, rest / 100f), arrival: arrival) is not null;
    }

    /// <summary>A creature goes back to the Gobgob of its master.</summary>
    internal void GoBack(Fighter master, Fighter creature, SpellEffect effect)
    {
        if (creature.Summoner == master && creature.Captive is not null)
            Kill(master, creature, effect);
    }

    /// <summary>Who plays somebody: its player, or that of who has called it when it is told not to act by itself; null when the server does.</summary>
    internal static WakfuConnection? PlayerOf(Fighter fighter) =>
        fighter.Who.Client ?? (fighter.Summoner is { } master && fighter.ActsAlone == false ? PlayerOf(master) : null);
}
