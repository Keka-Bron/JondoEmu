using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>What a build adds to a character: its characteristics, and what works by itself in fights.</summary>
public sealed class Bonuses
{
    /// <summary>Mastery and resistance in so many elements, each item in its own.</summary>
    public const int SomeMastery = 1068, SomeResistance = 1069;

    /// <summary>So much more health, in hundredths of all there is.</summary>
    private const int HealthShare = 986;

    private readonly Dictionary<FighterStat, int> _stats = [];

    public int this[FighterStat stat] => _stats.GetValueOrDefault(stat);

    /// <summary>In hundredths.</summary>
    public int MoreHealth { get; private set; }

    /// <summary>What waits for something to happen in a fight.</summary>
    public List<FightSpell> Passives { get; } = [];

    public void Add(FighterStat stat, int amount) => _stats[stat] = this[stat] + amount;

    /// <summary>Counts an effect that lasts as long as the build; false when it is not one of those.</summary>
    /// <param name="within">What a group of effects has inside.</param>
    public bool Add(SpellEffect effect, int level, Func<SpellEffect, IEnumerable<SpellEffect>> within)
    {
        if (effect.Waits || effect.Triggers.Any(list => list.Count > 0))
            return false;
        int amount = effect.Values.Count > 0 ? effect.Values[0].Rounded(level) : 0;
        if (effect.Action == HealthShare)
            MoreHealth += amount;
        else if (Of(effect) is { } change)
            Add(change.Stat, change.Sign * amount);
        else if (effect.Action == EffectAction.Group)
        {
            bool all = true;
            foreach (SpellEffect inner in within(effect))
                all &= Add(inner, level, within);
            return all;
        }
        else
            return effect.Action == EffectAction.Nothing;
        return true;
    }

    private static (FighterStat Stat, int Sign)? Of(SpellEffect effect) =>
        EffectAction.Boosts(effect.Action) is { } more ? (more, 1)
        : EffectAction.Lowers(effect.Action) is { } less ? (less, -1) : StatChange.Of(effect);
}
