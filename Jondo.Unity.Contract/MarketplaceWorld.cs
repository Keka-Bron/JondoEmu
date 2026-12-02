namespace Jondo.Unity.ServerMods;

/// <summary>
/// Marketplace (HDV) operations for server mods. Listings published through this service are ordinary listings:
/// players see and buy them like any other. Writes go through the marketplace's own lock and storage, and every
/// open marketplace window is refreshed.
/// </summary>
public interface IMarketplaceWorld
{
    /// <summary>The marketplaces of the world, with the item types and lot sizes each one accepts.</summary>
    IReadOnlyList<MarketplaceHouse> Houses();

    /// <summary>
    /// The account and character a mod sells and buys under, created on first use. The same login and name give the
    /// same seller on every start. The character never enters the world.
    /// </summary>
    MarketplaceSeller EnsureSystemSeller(string login, string characterName);

    /// <summary>Every listing of one marketplace, all sellers included.</summary>
    IReadOnlyList<MarketplaceListing> Listings(int houseId);

    /// <summary>Every listing of one seller account, in all marketplaces.</summary>
    IReadOnlyList<MarketplaceListing> ListingsOf(long sellerAccountId);

    /// <summary>
    /// Puts lots on sale for a seller, in one storage transaction. A null <see cref="MarketplaceNewListing.Effects"/>
    /// takes the item's own effects: a fresh natural roll for equipment and pets, the template's fixed effects otherwise.
    /// One result per lot, in order: the new listing id, or the reason the marketplace refused it.
    /// </summary>
    IReadOnlyList<MarketplacePublishResult> Publish(MarketplaceSeller seller, IReadOnlyList<MarketplaceNewListing> listings);

    /// <summary>
    /// Takes listings of the seller off sale, in one storage transaction. The items are destroyed, not sent back to the
    /// seller. Ids that are gone or belong to another account are skipped. Returns the ids actually removed.
    /// </summary>
    IReadOnlyList<int> Withdraw(MarketplaceSeller seller, IReadOnlyList<int> listingIds);

    /// <summary>A new price for one of the seller's listings, keeping its id and time on sale. False when it is gone or not the seller's.</summary>
    bool ChangePrice(MarketplaceSeller seller, int listingId, long price);

    /// <summary>
    /// Buys one listing for the market, at its current price. The sale is recorded, the seller is paid into the bank and
    /// told as for any sale; the item goes to nobody and the buyer is not charged. Null when the listing is gone, its
    /// price is no longer <paramref name="price"/>, or it belongs to the buyer.
    /// </summary>
    MarketplaceListing? BuyForMarket(int listingId, long price, MarketplaceSeller buyer);
}

/// <summary>
/// Marketplace notifications, called after a player's action has changed the marketplace. Listing changes made through
/// <see cref="IMarketplaceWorld"/> raise no notification. Handlers run on the player's network thread: return quickly and
/// move any work elsewhere. A failing handler is logged and does not affect the player or the other handlers.
/// </summary>
public interface IMarketplaceEvents
{
    /// <summary>A player bought a listing and received the item.</summary>
    void ListingBought(MarketplaceListing listing, long buyerCharacterId) { }

    /// <summary>A player put a lot on sale.</summary>
    void ListingAdded(MarketplaceListing listing) { }

    /// <summary>A player changed the price of one of their listings.</summary>
    void ListingPriceChanged(MarketplaceListing listing, long previousPrice) { }
}

/// <summary>Optionally changes a player's purchased item before it is put in inventory. Null leaves its effects alone.</summary>
public interface IMarketplacePurchaseEffects
{
    string? PurchasedEffects(MarketplaceListing listing, string effects);
}

/// <summary>System purchases that can share a durable quota per seller account.</summary>
public interface IMarketplaceSystemPurchases
{
    int PurchaseCount(MarketplaceSeller buyer, int houseId, long sellerAccountId, string purpose, DateTimeOffset since);

    /// <summary>Removes the listing, pays the seller and records any quota use in the same storage transaction.</summary>
    MarketplaceListing? BuyForMarket(int listingId, long price, MarketplaceSeller buyer, MarketplacePurchaseQuota? quota);
}

public sealed record MarketplacePurchaseQuota(string Purpose, int Limit, DateTimeOffset Since);

public sealed record MarketplaceHouse(int Id, int MaxItemLevel, int MaxListings, IReadOnlyList<int> ItemTypes, IReadOnlyList<int> Lots);

public sealed record MarketplaceSeller(long AccountId, long CharacterId);

/// <summary>A listing: lot size, total price, and the item's effects as the marketplace stores them.</summary>
public sealed record MarketplaceListing(int Id, int HouseId, long SellerAccountId, long SellerCharacterId, int ItemId, int Quantity,
    long Price, string Effects);

public sealed record MarketplaceNewListing(int HouseId, int ItemId, int Quantity, long Price, string? Effects = null);

public sealed record MarketplacePublishResult(int ListingId, string? Refusal)
{
    public bool Published => Refusal == null;
}
