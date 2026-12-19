using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

/// <summary>
/// <see cref="IMarketplaceWorld"/> over <see cref="MarketplaceListings"/>: the same checks as a player's sale (accepted item
/// type, lot size, level), one transaction per batch, then a refresh of the open marketplace windows.
/// </summary>
internal sealed class MarketplaceWorld : IMarketplaceWorld, IMarketplaceSystemPurchases
{
    public IReadOnlyList<MarketplaceHouse> Houses()
        => Marketplaces.All.Select(h => new MarketplaceHouse(h.Id, h.MaxItemLevel, h.MaxListings, h.ItemTypes, h.Lots)).ToArray();

    public MarketplaceSeller EnsureSystemSeller(string login, string characterName)
    {
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(characterName))
            throw new ArgumentException("A system seller needs a login and a character name.");
        long account = DatabaseManager.AccountIdOf(login);
        if (account == 0)
        {
            if (!DatabaseManager.RegisterNewAccount(login, Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)),
                    characterName, "127.0.0.1", out string error))
                throw new InvalidOperationException($"The system seller account could not be created: {error}");
            account = DatabaseManager.AccountIdOf(login);
        }
        long character = DatabaseManager.CharacterIdOfName(characterName);
        if (character == 0)
        {
            character = DatabaseManager.CreateCharacter(account, DatabaseManager.DefaultServerId, characterName, 9, 0, 0, new List<long>(), 154010884L, 1, 0L, 0,
                new List<(int Gid, int Slot)>(), 315);
            if (character <= 0) throw new InvalidOperationException("The system seller character could not be created.");
        }
        if (DatabaseManager.AccountIdOfCharacter(character) != account)
            throw new InvalidOperationException("The system seller character belongs to another account.");
        return new MarketplaceSeller(account, character);
    }

    public IReadOnlyList<MarketplaceListing> Listings(int houseId)
        => MarketplaceListings.InHouse(houseId).Select(MarketplaceEvents.ToContract).ToArray();

    public IReadOnlyList<MarketplaceListing> ListingsOf(long sellerAccountId)
        => MarketplaceListings.OfSeller(sellerAccountId).Select(MarketplaceEvents.ToContract).ToArray();

    public IReadOnlyList<MarketplacePublishResult> Publish(MarketplaceSeller seller, IReadOnlyList<MarketplaceNewListing> listings)
    {
        var results = new MarketplacePublishResult?[listings.Count];
        var lots = new List<MarketplaceListings.NewLot>();
        var positions = new List<int>();
        for (int i = 0; i < listings.Count; i++)
        {
            string? refusal = Prepare(seller, listings[i], out var lot);
            if (refusal != null) results[i] = new MarketplacePublishResult(0, refusal);
            else { lots.Add(lot!); positions.Add(i); }
        }
        var added = MarketplaceListings.AddMany(lots, DateTime.UtcNow);
        for (int k = 0; k < positions.Count; k++)
            results[positions[k]] = added.Count == lots.Count
                ? new MarketplacePublishResult(added[k].Listing.Id, null)
                : new MarketplacePublishResult(0, "The marketplace could not write the batch.");
        // One refresh per offer, with its final state.
        foreach (var group in added.GroupBy(a => (a.Listing.House, a.Offer.Id)))
            if (Marketplaces.TryGet(group.Key.House, out var house))
                Refresh(house, group.Last().Offer, group.Any(a => a.NewOffer));
        return results.Select(r => r!).ToArray();
    }

    public IReadOnlyList<int> Withdraw(MarketplaceSeller seller, IReadOnlyList<int> listingIds)
    {
        var removed = MarketplaceListings.WithdrawMany(seller.AccountId, listingIds);
        foreach (var group in removed.GroupBy(r => (r.Listing.House, r.Listing.Gid, r.Offer.Id)))
            if (Marketplaces.TryGet(group.Key.House, out var house))
                Refresh(house, group.Last().Offer, false);
        return removed.Select(r => r.Listing.Id).ToArray();
    }

    public bool ChangePrice(MarketplaceSeller seller, int listingId, long price)
    {
        if (price <= 0 || MarketplaceListings.Find(listingId) is not { } listing || !Marketplaces.TryGet(listing.House, out var house)) return false;
        var changed = MarketplaceListings.ChangePrice(house, seller.AccountId, listingId, price);
        if (changed == null) return false;
        Refresh(house, changed.Value.Offer, false);
        return true;
    }

    public MarketplaceListing? BuyForMarket(int listingId, long price, MarketplaceSeller buyer)
        => BuyForMarket(listingId, price, buyer, null);

    public int PurchaseCount(MarketplaceSeller buyer, int houseId, long sellerAccountId, string purpose, DateTimeOffset since)
        => MarketplaceListings.PurchaseCount(buyer.CharacterId, houseId, sellerAccountId, purpose, since);

    public MarketplaceListing? BuyForMarket(int listingId, long price, MarketplaceSeller buyer, MarketplacePurchaseQuota? quota)
    {
        var bought = MarketplaceListings.BuyAndPayForMarket(listingId, price, buyer, DateTime.UtcNow, quota);
        if (bought == null) return null;
        var (listing, offer) = bought.Value;
        try
        {
            BankHandler.RefreshWindowsAsync(listing.SellerAccountId, null).GetAwaiter().GetResult();
            MarketplaceHandler.NotifySellerPaidAsync(listing).GetAwaiter().GetResult();
        }
        catch (Exception ex) { Console.WriteLine($"[Server mods] Marketplace sale notification failed: {ex.Message}"); }
        if (Marketplaces.TryGet(listing.House, out var house)) Refresh(house, offer, false);
        return MarketplaceEvents.ToContract(listing);
    }

    /// <summary>The checks of a player's sale, and the effects stored with the lot; a refusal reason or null.</summary>
    private static string? Prepare(MarketplaceSeller seller, MarketplaceNewListing wanted, out MarketplaceListings.NewLot? lot)
    {
        lot = null;
        if (wanted.ItemId <= 0 || wanted.Quantity <= 0 || wanted.Price <= 0) return "Invalid item, lot size or price.";
        if (!Marketplaces.TryGet(wanted.HouseId, out var house)) return $"Unknown marketplace {wanted.HouseId}.";
        int type = DatabaseManager.GetItemTemplateType(wanted.ItemId);
        var template = Forgemagic.TemplateOf(wanted.ItemId);
        if (type <= 0 || template == null) return $"Unknown item {wanted.ItemId}.";
        if (!house.Accepts(type) || house.LotIndex(wanted.Quantity) < 0) return $"Item {wanted.ItemId} or lot {wanted.Quantity} not accepted by marketplace {house.Id}.";
        if (house.MaxItemLevel > 0 && template.Level > house.MaxItemLevel) return $"Item {wanted.ItemId} is above the marketplace's level.";
        if (wanted.Quantity > 1 && !Forgemagic.Stacks(template)) return $"Item {wanted.ItemId} does not stack.";
        string effects;
        if (wanted.Effects != null) effects = wanted.Effects;
        // An item rolled per instance (equipment, pets…) gets a fresh natural roll, like a drop; a stackable item its fixed effects.
        else if (template.Lines.Count > 0 && !Forgemagic.Stacks(template))
            effects = Forgemagic.Serialize(Forgemagic.Roll(template, Random.Shared));
        else if (!DatabaseManager.TryGetItemTemplateEffects(wanted.ItemId, out effects)) return $"Effects of item {wanted.ItemId} unavailable.";
        var parsed = Equipment.ParseEffects(effects);
        if (ItemBinding.CharacterOnly(parsed) || ItemBinding.BlocksTransfer(parsed, DateTimeOffset.UtcNow)) return $"Item {wanted.ItemId} is bound.";
        lot = new MarketplaceListings.NewLot(house, seller.CharacterId, seller.AccountId, wanted.ItemId, type, wanted.Quantity, effects, wanted.Price);
        return null;
    }

    private static void Refresh(Marketplaces.House house, MarketplaceListings.OfferView offer, bool added)
    {
        try { MarketplaceHandler.OfferChangedAsync(house, offer, added).GetAwaiter().GetResult(); }
        catch (Exception ex) { Console.WriteLine($"[Server mods] Marketplace window refresh failed: {ex.Message}"); }
    }
}
