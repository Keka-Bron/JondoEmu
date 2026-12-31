using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Pets;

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

    /// <summary>What somebody wears adds up to for its work; see <see cref="SpellEffect.ForWork"/>.</summary>
    public int ForWork(IEnumerable<OwnedItem> worn, int action, int craft) =>
        worn.Select(KindOf).OfType<Item>().Sum(kind => EffectsOf(kind).Sum(effect => effect.ForWork(action, craft, kind.Level)));

    /// <summary>What it does when it is used on somebody.</summary>
    public IReadOnlyList<SpellEffect> UsesOf(Item item) =>
        [.. item.Effects.Select(effects.Effect).OfType<SpellEffect>().Where(effect => effect.ParentKind == WhenUsed)];

    /// <summary>The families of what somebody has in its hands, those above them included (eRg of the client looks at both places).</summary>
    public IReadOnlySet<int> WeaponTypes(IEnumerable<OwnedItem> worn)
    {
        HashSet<int> all = [];
        foreach (int type in worn.Select(KindOf).OfType<Item>().Select(kind => kind.Type))
            if (items.Types.GetValueOrDefault(type) is { } its && its.Positions.Any(place => place is WornAt.FirstWeapon or WornAt.SecondWeapon))
                for (ItemType? each = its; each is not null && all.Add(each.Id);)
                    each = items.Types.GetValueOrDefault(each.Parent);
        return all;
    }

    public Item? KindOf(OwnedItem item) => items.Items.GetValueOrDefault(item.Kind);

    /// <summary>Whether it does anything for who plays at a level.</summary>
    public bool Fits(OwnedItem item, int level) => KindOf(item) is { } kind && items.Fits(kind, level);

    /// <summary>The effects of something on whoever wears it that count at a level.</summary>
    private void AddAt(Bonuses all, Item kind, int level, int times = 1)
    {
        List<SpellEffect> waiting = [];
        foreach (SpellEffect effect in EffectsOf(kind).Where(effect => kind.SocketBonus is null || (level > 0 && level >= effect.MinLevel && level <= effect.MaxLevel)))
            for (int left = times; left > 0; left--)
                if (!all.Add(effect, level, effects.Within))
                    waiting.Add(effect);
        if (waiting.Count > 0)
            all.Passives.Add(new Fights.FightSpell(kind.Id, kind.Id, level, 0, 0, 0, waiting));
    }

    /// <summary>What the bonuses in its sockets give, twice in the places they are best for, and its sublimations.</summary>
    private void AddEnchanted(Bonuses all, OwnedItem owned, Item kind)
    {
        foreach (Socket socket in owned.Sockets.Where(socket => socket.Rune != 0))
            if (items.Items.GetValueOrDefault(socket.Rune) is { SocketBonus: { } bonus } rune)
                AddAt(all, rune, bonus.LevelWith(socket.Shards), items.Types.GetValueOrDefault(kind.Type)?.Positions.Any(bonus.Doubled.Contains) == true ? 2 : 1);
        foreach (int sublimation in new[] { owned.Sublimation, owned.SpecialSublimation })
            if (items.Items.GetValueOrDefault(sublimation) is { } row)
                AddAt(all, row, 1);
    }

    /// <summary>
    /// Whether what an item does as it is worn goes on in fights, by itself or in the state it puts on: each Dofus, the emblems of the Clockmaker and the Eternal
    /// Sword among others. A state that only shows something is not for them, for the client draws by itself what the costumes that are worn look like (bgZ.l).
    /// </summary>
    private bool Works(SpellEffect effect) => effect.Waits || effect.Action == EffectAction.PutState && effect.Values.Count > 0
        && effects.State(effect.Values[0].Rounded(1)) is { } state && state.Effects.Select(effects.Effect).Any(row => row is not null && row.Action != EffectAction.Nothing);

    public void AddTo(Bonuses all, IEnumerable<OwnedItem> worn)
    {
        // A pet is as good as it has grown, and no good when it is ill or asleep.
        List<(OwnedItem Owned, Item Kind)> each = [.. worn.Where(item => items.Items.ContainsKey(item.Kind) && (item.Pet is null || PetCare.IsFit(item.Pet))).Select(item => (item, items.Items[item.Kind]))];
        int LevelOf(OwnedItem owned, Item kind) => owned.Pet is { } pet && items.Pets.GetValueOrDefault(owned.Kind) is { } its ? its.LevelOf(pet) : kind.Level;
        foreach (var (owned, kind) in each)
            AddEnchanted(all, owned, kind);
        foreach (var (owned, kind) in each)
        {
            List<SpellEffect> working = [];
            foreach (SpellEffect effect in EffectsOf(kind))
                if (effect.Action is Bonuses.SomeMastery or Bonuses.SomeResistance)
                {
                    (int marks, FighterStat ofFire) = effect.Action == Bonuses.SomeMastery
                        ? (owned.Damage, FighterStat.FireMastery) : (owned.Resistance, FighterStat.FireResistance);
                    for (int element = 0; element < Four.Count; element++)
                        if ((marks & 1 << (int)Four[element]) != 0)
                            all.Add(ofFire + element, effect.Values[0].Rounded(kind.Level));
                }
                else if (!all.Add(effect, LevelOf(owned, kind), effects.Within) && Works(effect))
                    working.Add(effect);
            if (working.Count > 0)
                all.Passives.Add(new Fights.FightSpell(kind.Id, kind.Id, LevelOf(owned, kind), 0, 0, 0, working));
        }

        foreach (var set in each.Where(item => item.Kind.Set != 0).DistinctBy(item => item.Kind.Id).GroupBy(item => item.Kind.Set))
            if (items.Sets.GetValueOrDefault(set.Key) is { } made)
            {
                List<SpellEffect> working = [.. made.ByCount.Where(more => more.Key <= set.Count()).SelectMany(more => more.Value).Select(effects.Effect).OfType<SpellEffect>()
                    .Where(effect => !all.Add(effect, 1, effects.Within) && Works(effect))];
                if (working.Count > 0)
                    all.Passives.Add(new Fights.FightSpell(set.Key, set.Key, 1, 0, 0, 0, working));
            }
    }
}
