namespace Jondo.ModApi;

public record MarketPurchase(int HouseId, int ListingId, long SellerAccountId, int ItemId, int Quantity, long Price, long BuyerCharacterId);
