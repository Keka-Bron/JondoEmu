using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IMarketplace
{
	MarketSeller EnsureSeller(string login, string characterName);

	IReadOnlyList<MarketListing> Listings(int houseId, long accountId);

	void Add(int houseId, MarketSeller seller, int itemId, int quantity, long price);

	void ChangePrice(int houseId, long accountId, int listingId, long price);
}
