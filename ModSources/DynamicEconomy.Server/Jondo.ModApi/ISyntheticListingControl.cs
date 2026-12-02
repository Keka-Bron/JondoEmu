namespace Jondo.ModApi;

public interface ISyntheticListingControl
{
	void RemoveUnpricedListing(int houseId, MarketSeller seller, MarketListing listing);
}
