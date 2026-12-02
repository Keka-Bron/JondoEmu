namespace Jondo.ModApi;

public record MarketBuyResult(int ListingId, long SellerAccountId, int ItemId, int Quantity, long Price);
