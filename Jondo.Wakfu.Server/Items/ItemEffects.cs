using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>What the items somebody wears add to it, those of the sets they make included.</summary>
public sealed class ItemEffects(ItemBook items, SpellBook effects)
{
    private const string WhileWorn = "ITEM_EQUIP", WhenUsed = "ITEM_USE";

    /// <summary>In the order of their bits in an item.</summary>
    public static readonly IReadOnlyList<Element> Four = [Element.Fire, Element.Water, Element.Earth, Element.Air];

    /// <summary>In how many elements an item gives something, or 0 when it is not one of those.</summary>
    /// <param name="action"><see cref="Bonuses.SomeMastery"/> or <see cref="Bonuses.SomeResistance"/>.</param>
    public int ElementsOf(Item item, int action) =>
        EffectsOf(item).FirstOrDefault(effect => effect.Action == action) is { Values.Count: > 1 } effect ? effect.Values[1].Rounded(item.Level) : 0;

    /// <summary>What an item does as long as it is worn.</summary>
    public IEnumerable<SpellEffect> EffectsOf(Item item) =>
        item.Effects.Select(effects.Effect).OfType<SpellEffect>().Where(effect => effect.ParentKind == WhileWorn);

    /// <summary>What it does when it is used on somebody.</summary>
    public IReadOnlyList<SpellEffect> UsesOf(Item item) =>
        [.. item.Effects.Select(effects.Effect).OfType<SpellEffect>().Where(effect => effect.ParentKind == WhenUsed)];

    public Item? KindOf(OwnedItem item) => items.Items.GetValueOrDefault(item.Kind);

    public void AddTo(Bonuses all, IEnumerable<OwnedItem> worn)
    {
        List<(OwnedItem Owned, Item Kind)> each = [.. worn.Where(item => items.Items.ContainsKey(item.Kind)).Select(item => (item, items.Items[item.Kind]))];
        foreach (var (owned, kind) in each)
            foreach (SpellEffect effect in EffectsOf(kind))
                if (effect.Action is Bonuses.SomeMastery or Bonuses.SomeResistance)
                {
                    (int marks, FighterStat ofFire) = effect.Action == Bonuses.SomeMastery
                        ? (owned.Damage, FighterStat.FireMastery) : (owned.Resistance, FighterStat.FireResistance);
                    for (int element = 0; element < Four.Count; element++)
                        if ((marks & 1 << (int)Four[element]) != 0)
                            all.Add(ofFire + element, effect.Values[0].Rounded(kind.Level));
                }
                else
                    all.Add(effect, kind.Level, effects.Within);

        foreach (var set in each.Where(item => item.Kind.Set != 0).DistinctBy(item => item.Kind.Id).GroupBy(item => item.Kind.Set))
            if (items.Sets.GetValueOrDefault(set.Key) is { } made)
                foreach (SpellEffect effect in made.ByCount.Where(more => more.Key <= set.Count()).SelectMany(more => more.Value).Select(effects.Effect).OfType<SpellEffect>())
                    all.Add(effect, 1, effects.Within);
    }
}
