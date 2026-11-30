namespace Jondo.Unity.ServerMods;

/// <summary>
/// Item templates and item effects for server mods, with the server's own rules: the natural roll of a drop, the limits of
/// forgemagic. Effects travel as the server stores them on an item or a listing (a JSON array of <c>[effect, value, 0, 0]</c>
/// rows), so the result of <see cref="Roll"/> or <see cref="Forge"/> can be put on sale with <see cref="IMarketplaceWorld"/>.
/// </summary>
public interface IItemWorld
{
    /// <summary>An item template: type, level, whether it stacks, and its effect lines with what the server knows of each effect. Null when unknown.</summary>
    ItemTemplate? Template(int itemId);

    /// <summary>A natural roll of the item, as a drop would get it, from <paramref name="seed"/> (same seed, same roll).</summary>
    string Roll(int itemId, int seed);

    /// <summary>
    /// The natural roll of <paramref name="seed"/> with chosen values, checked against the server's forgemagic limits:
    /// <paramref name="values"/> sets single, simple characteristic lines of the template, at most their natural maximum
    /// unless the line is listed in <paramref name="overEffects"/> (then strictly above it); <paramref name="addedEffects"/>
    /// adds positive characteristics the item does not carry (no malus, no weapon damage). Throws when a rule is broken.
    /// </summary>
    string Forge(int itemId, int seed, IReadOnlyDictionary<int, int> values, IReadOnlySet<int> overEffects, IReadOnlyDictionary<int, int> addedEffects);

    /// <summary>Every craft recipe: the item made and its ingredients.</summary>
    IReadOnlyList<ItemRecipe> Recipes();

    /// <summary>Every forgemagic rune: the characteristic it adds, how many points, and its weight.</summary>
    IReadOnlyList<RuneInfo> Runes();
}

public sealed record ItemTemplate(int Id, int Type, int Level, bool Stacks, IReadOnlyList<ItemTemplateLine> Lines);

/// <summary>
/// One effect line of a template: its natural range, and how forgemagic sees the effect (<see cref="Weight"/> 0 for an effect
/// runes cannot touch, <see cref="Malus"/> for a characteristic that counts against the wearer, weapon damage lines).
/// </summary>
public sealed record ItemTemplateLine(int Effect, int Min, int Max, int Value, double Weight, bool Malus, bool WeaponDamage);

public sealed record ItemRecipe(int ResultId, IReadOnlyList<ItemRecipePart> Ingredients);

public sealed record ItemRecipePart(int ItemId, int Quantity);

public sealed record RuneInfo(int ItemId, int Effect, int Points, double Weight);

/// <summary>
/// Prices the marketplace shows as an item's average (tooltips, sale window) when the item has never sold there. Real
/// sales always take precedence. With several hooks, the first registered one that knows the item wins. Called on network
/// threads: return a table kept ready, never compute it on the call.
/// </summary>
public interface IMarketplaceReferencePrices
{
    IReadOnlyDictionary<int, long> ReferencePrices();
}
