namespace Jondo.ModApi;

public record MarketListed(int HouseId, int ListingId, long SellerAccountId, long SellerCharacterId, int ItemId, int Quantity, long Price, bool PriceChanged, long? PaidToMarket = null, bool PlayerCrafted = false);
