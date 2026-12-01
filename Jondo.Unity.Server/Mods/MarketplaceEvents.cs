using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

/// <summary>
/// Dispatches <see cref="IMarketplaceEvents"/> after a player's marketplace action. With no registered hook nothing is
/// built or called. A failing hook is logged; the player's action and the other hooks go on.
/// </summary>
internal static class MarketplaceEvents
{
    internal static MarketplaceListing ToContract(MarketplaceListings.Listing l)
        => new(l.Id, l.House, l.SellerAccountId, l.SellerCharacterId, l.Gid, l.Quantity, l.Price, l.Effects ?? "");

    internal static void Bought(MarketplaceListings.Listing listing, long buyerCharacterId)
        => Each(listing, (hook, l) => hook.ListingBought(l, buyerCharacterId));

    internal static string PurchasedEffects(MarketplaceListings.Listing listing)
    {
        var hooks = ServerModHooks.All<IMarketplacePurchaseEffects>();
        if (hooks.Count == 0) return listing.Effects;
        var view = ToContract(listing);
        string effects = listing.Effects;
        foreach (var hook in hooks)
        {
            try { effects = hook.PurchasedEffects(view, effects) ?? effects; }
            catch (Exception ex) { Console.WriteLine($"[Server mods] A purchase effects hook failed: {ex.Message}"); }
        }
        return effects;
    }

    internal static void Added(MarketplaceListings.Listing listing)
        => Each(listing, (hook, l) => hook.ListingAdded(l));

    internal static void PriceChanged(MarketplaceListings.Listing after, long previousPrice)
        => Each(after, (hook, l) => hook.ListingPriceChanged(l, previousPrice));

    /// <summary>An item's average for the sale window: its real one, or a package's reference price when it never sold.</summary>
    internal static long WithReference(int gid, long average)
    {
        if (average > 0) return average;
        foreach (var hook in ServerModHooks.All<IMarketplaceReferencePrices>())
        {
            try { if (hook.ReferencePrices().TryGetValue(gid, out long price) && price > 0) return price; }
            catch (Exception ex) { Console.WriteLine($"[Server mods] A reference price hook failed: {ex.Message}"); }
        }
        return average;
    }

    /// <summary>The tooltip table: real averages, completed with packages' reference prices for items that never sold.</summary>
    internal static IReadOnlyList<(int Gid, long Price)> WithReferences(IReadOnlyList<(int Gid, long Price)> averages)
    {
        var hooks = ServerModHooks.All<IMarketplaceReferencePrices>();
        if (hooks.Count == 0) return averages;
        var merged = averages.ToDictionary(row => row.Gid, row => row.Price);
        foreach (var hook in hooks)
        {
            try
            {
                foreach (var (gid, price) in hook.ReferencePrices())
                    if (price > 0) merged.TryAdd(gid, price);
            }
            catch (Exception ex) { Console.WriteLine($"[Server mods] A reference price hook failed: {ex.Message}"); }
        }
        return merged.OrderBy(row => row.Key).Select(row => (row.Key, row.Value)).ToArray();
    }

    private static void Each(MarketplaceListings.Listing listing, Action<IMarketplaceEvents, MarketplaceListing> call)
    {
        var hooks = ServerModHooks.All<IMarketplaceEvents>();
        if (hooks.Count == 0) return;
        var view = ToContract(listing);
        foreach (var hook in hooks)
        {
            try { call(hook, view); }
            catch (Exception ex) { Console.WriteLine($"[Server mods] A marketplace event handler failed: {ex.Message}"); }
        }
    }
}
