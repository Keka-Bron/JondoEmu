using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Trade;

/// <summary>Something the stalls may have, for how much each and how many together.</summary>
internal sealed record Good(Item Kind, long Price, int Fewest, int Most);

/// <summary>Things of one sort and about one level, and how many of them are on sale at once.</summary>
internal sealed record Shelf(string Name, IReadOnlyList<Good> Goods, int Places);

/// <summary>
/// What a market with many sellers would have, so that a server of a few people has one to choose from. Only things that somebody can get in this world, by
/// making them, by gathering or from a monster: the tables of the client are full of others. The amounts and the prices are ours: these grow with the level and
/// the rarity, are never under what its materials cost here, and never under the kamas that anything in the game would give for it.
/// </summary>
internal static class StallGoods
{
    private static readonly int[] _harvests = [281, 282, 306, 308, 309, 313, 419], _drops = [531], _refined = [327, 393, 463, 514, 567, 568, 569, 570, 571, 574, 575, 576, 577, 578, 739],
        _meals = [630, 745, 746, 747];
    private const int Enchanting = 811, Sublimations = 812;

    /// <summary>The sorts of what is worn, with how many of each there are for a bracket of levels.</summary>
    private static readonly (WornAt At, int Places)[] _worn =
    [
        (WornAt.Head, 3), (WornAt.Shoulders, 3), (WornAt.Neck, 3), (WornAt.Chest, 3), (WornAt.LeftHand, 4), (WornAt.Belt, 3), (WornAt.Legs, 3), (WornAt.Back, 3),
        (WornAt.FirstWeapon, 6), (WornAt.SecondWeapon, 3),
    ];

    /// <summary>How many times dearer each rarity is: from the common ones to the legendary. The old ones, the relics and the epics are never on sale.</summary>
    private static readonly double[] _dearer = [0, 1, 1.6, 4, 12];

    /// <summary>How likely each rarity is on a shelf.</summary>
    private static readonly int[] _likely = [0, 25, 50, 35, 10];

    /// <summary>One more than what the game would pay would be enough; this leaves no doubt.</summary>
    private const double OverWorth = 1.25, OverMaterials = 1.1;

    internal static int LikelinessOf(Item kind) => _likely[kind.Rarity];

    internal static int BracketOf(int level) => level <= 20 ? 0 : (level - 21) / 15 + 1;

    /// <param name="found">What the world gives: what is gathered in it and what its monsters leave.</param>
    /// <param name="paid">The kamas that something of the game gives for one of these, wherever it does.</param>
    /// <param name="spared">Those that others see to.</param>
    public static IReadOnlyList<Shelf> Of(ItemBook book, IReadOnlyCollection<Recipe> recipes, IReadOnlySet<int> found, IReadOnlyDictionary<int, double> paid, IReadOnlySet<int> spared)
    {
        Recipe[] made = [.. recipes.Where(recipe => recipe.Ingredients.Count > 0 && recipe.Products.Count > 0)];
        HashSet<int> obtainable = [.. found, .. made.SelectMany(recipe => recipe.Products).Select(each => each.Item)];
        Dictionary<int, double> worth = Worths(book, made, paid), prices = [];
        foreach (Item kind in book.Items.Values.Where(kind => obtainable.Contains(kind.Id) && !spared.Contains(kind.Id) && MayBeSold(kind)))
            if (PriceOf(book, kind) is > 0 and var price)
                prices[kind.Id] = Math.Ceiling(Math.Max(price, worth.GetValueOrDefault(kind.Id) * OverWorth + 1));
        // What is made costs more than what it is made of, and that may have been made as well.
        for (int left = 12; left > 0; left--)
            foreach (var same in made.SelectMany(recipe => recipe.Products.Select(product => (product.Item, Cost: CostOf(recipe, prices) * OverMaterials / Math.Max(1, product.Quantity)))).GroupBy(each => each.Item))
                if (prices.TryGetValue(same.Key, out double now) && same.Min(each => each.Cost) is var least && least > now)
                    prices[same.Key] = Math.Ceiling(least);

        List<Shelf> shelves = [];
        IEnumerable<Good> All(Func<Item, bool> which, int fewest, int most) => prices.Keys.Select(id => book.Items[id]).Where(which).OrderBy(kind => kind.Id)
            .Select(kind => kind.Rarity < 3 || kind.Type == Enchanting ? new Good(kind, (long)prices[kind.Id], fewest, most) : new Good(kind, (long)prices[kind.Id], 1, Math.Max(1, most / 8)));
        void Fill(string name, IEnumerable<Good> goods, Func<int, int> places)
        {
            foreach (var bracket in goods.GroupBy(good => BracketOf(good.Kind.Level)))
                shelves.Add(new Shelf($"{name} {bracket.Key}", [.. bracket], Math.Min(places(bracket.Count()), bracket.Count())));
        }

        static int Most(int count) => (2 * count + 2) / 3;
        foreach (var (at, places) in _worn)
            Fill(at.ToString(), All(kind => IsWorn(book, kind) && book.Types[kind.Type].Positions.Contains(at), 1, 1), _ => places);
        foreach (int type in _harvests)
            Fill($"harvest {type}", All(kind => kind.Type == type, 15, 60), Most);
        foreach (int type in _drops)
            Fill($"drop {type}", All(kind => kind.Type == type, 8, 40), Most);
        foreach (int type in _refined)
            Fill($"refined {type}", All(kind => kind.Type == type, 5, 25), count => count);
        foreach (int type in _meals)
            Fill($"meal {type}", All(kind => kind.Type == type, 4, 16), Most);
        Fill("enchanting", All(kind => kind.Type == Enchanting, 50, 250), count => count);
        Fill("sublimations", All(kind => kind.Type == Sublimations, 1, 2), count => Math.Min(60, count));
        return shelves;
    }

    private static bool MayBeSold(Item kind) => kind is { CanBeTraded: true, IsForQuests: false, IsForAccountQuests: false, Rarity: >= 1 and <= Item.Legendary }
        && !kind.Actions.Any(action => action.Kind == ItemUses.Use.Kamas) && !(kind.Type == Sublimations && kind.Rarity == Item.Legendary);

    private static bool IsWorn(ItemBook book, Item kind) => kind.Effects.Count > 0 && kind.Level > 0 && !kind.Criteria.Chunk(2).Any(each => each is ["EQUIP", _])
        && book.Types.GetValueOrDefault(kind.Type) is { } type && _worn.Any(each => type.Positions.Contains(each.At));

    /// <summary>What it is asked for by its level and rarity alone; 0 is for what no shelf has.</summary>
    private static double PriceOf(ItemBook book, Item kind)
    {
        double level = kind.Level, square = level * level;
        double plain = _harvests.Contains(kind.Type) || _drops.Contains(kind.Type) ? 4 + square / 300 : _refined.Contains(kind.Type) ? 10 + square / 120
            : _meals.Contains(kind.Type) ? 12 + square / 90 : kind.Type == Sublimations ? 1_200 : IsWorn(book, kind) ? 80 + 0.6 * square : 0;
        return kind.Type == Enchanting ? 8 : plain * _dearer[kind.Rarity];
    }

    private static double CostOf(Recipe recipe, Dictionary<int, double> prices) => recipe.Ingredients.Sum(each => prices.GetValueOrDefault(each.Item) * each.Quantity);

    /// <summary>
    /// The most kamas that one of each thing could turn into: those the game gives for it, or for something made with it as if all the rest of the recipe were free.
    /// At no less than that, to buy here and hand over or make elsewhere is never a gain.
    /// </summary>
    private static Dictionary<int, double> Worths(ItemBook book, Recipe[] made, IReadOnlyDictionary<int, double> paid)
    {
        Dictionary<int, double> worth = new(paid);
        foreach (Item kind in book.Items.Values)
            foreach (var action in kind.Actions.Where(action => action.Kind == ItemUses.Use.Kamas))
                worth[kind.Id] = Math.Max(worth.GetValueOrDefault(kind.Id), ItemUses.NumbersOf(action).FirstOrDefault());
        for (bool more = true; more;)
        {
            more = false;
            foreach (Recipe recipe in made)
                if (recipe.Products.Sum(each => worth.GetValueOrDefault(each.Item) * each.Quantity) is > 0 and var all)
                    foreach (var (item, quantity) in recipe.Ingredients)
                        if (recipe.Products.All(product => product.Item != item) && all / Math.Max(1, quantity) is var each && each > worth.GetValueOrDefault(item) * 1.0001 && each < 1e9)
                            (worth[item], more) = (each, true);
        }

        return worth;
    }
}
