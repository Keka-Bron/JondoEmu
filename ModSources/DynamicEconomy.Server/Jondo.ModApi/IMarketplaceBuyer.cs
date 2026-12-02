namespace Jondo.ModApi;

public interface IMarketplaceBuyer
{
	MarketBuyResult? BuyListing(int houseId, int listingId, long price, MarketSeller buyer);
}
