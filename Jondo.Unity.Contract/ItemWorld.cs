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

    /// <summary>
    /// Whether a copy of the item can be listed in a marketplace: no character or account link and no exchange delay on its
    /// template (the marketplace's own binding rule). Reads the world base: ask it only when needed.
    /// </summary>
    bool Tradable(int itemId) => true;

    /// <summary>A natural roll of the item, as a drop would get it, from <paramref name="seed"/> (same seed, same roll).</summary>
    string Roll(int itemId, int seed);

    /// <summary>
    /// The natural roll of <paramref name="seed"/> with chosen values, checked against the server's forgemagic limits:
    /// <paramref name="values"/> sets single, simple characteristic lines of the template, at most their natural maximum
    /// unless the line is listed in <paramref name="overEffects"/> (then strictly above it); <paramref name="addedEffects"/>
    /// adds positive characteristics the item does not carry (no malus, no weapon damage). Throws when a rule is broken.
    /// </summary>
    string Forge(int itemId, int seed, IReadOnlyDictionary<int, int> values, IReadOnlySet<int> overEffects, IReadOnlyDictionary<int, int> addedEffects);

    /// <summary>
    /// The effects with a crafter's signature ("Crafted by", effect 988) in place of any previous one, as a signature rune gives
    /// it at craft. <paramref name="name"/> is 1 to 40 characters.
    /// </summary>
    string Signed(string effects, string name) => throw new NotSupportedException("This server cannot sign items.");

    /// <summary>
    /// The effects of a weapon made a hunting weapon (effect 795, "Hunting weapon"). Throws for an item that deals no weapon
    /// damage; an item that already is one is returned unchanged.
    /// </summary>
    string Hunting(int itemId, string effects) => throw new NotSupportedException("This server cannot make hunting weapons.");

    /// <summary>
    /// The effects of a weapon whose neutral damage (effect 100) is turned into another element's, as a smithmagic potion does it:
    /// <paramref name="damageEffect"/> is 96 (water), 97 (earth), 98 (air) or 99 (fire), and the damage keeps
    /// <paramref name="percent"/> % of its range (the game's potions give 50 or 85), rounded down, never under 1. Throws for an
    /// item without a neutral weapon damage line.
    /// </summary>
    string ElementChanged(int itemId, string effects, int damageEffect, int percent) => throw new NotSupportedException("This server cannot change a weapon's element.");

    /// <summary>The levels a pet or a ride can have (a fresh one's, then the top a feeding or breeding reaches); null for any other item.</summary>
    ItemGrowth? Growth(int itemId) => null;

    /// <summary>
    /// The effects of a pet or a ride at <paramref name="level"/>, as the game makes it: fresh, then grown by the experience of
    /// that level, its characteristics with it. <paramref name="seed"/> draws what a fresh ride draws (gender, serenity).
    /// Throws for an item that does not grow or a level outside <see cref="Growth"/>.
    /// </summary>
    string Grown(int itemId, int level, int seed) => throw new NotSupportedException("This server cannot grow pets or rides.");

    /// <summary>Every craft recipe: the item made and its ingredients.</summary>
    IReadOnlyList<ItemRecipe> Recipes();

    /// <summary>Every forgemagic rune: the characteristic it adds, how many points, and its weight.</summary>
    IReadOnlyList<RuneInfo> Runes();
}

public sealed record ItemTemplate(int Id, int Type, int Level, bool Stacks, IReadOnlyList<ItemTemplateLine> Lines);

/// <summary>The levels of a pet or a ride: a fresh one's, and the highest it can reach.</summary>
public sealed record ItemGrowth(int MinLevel, int MaxLevel);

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
