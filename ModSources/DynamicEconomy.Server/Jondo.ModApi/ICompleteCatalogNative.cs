using System.Collections.Generic;

namespace Jondo.ModApi;

public interface ICompleteCatalogNative
{
	IReadOnlyList<MarketHouseInfo> CatalogHouses();

	IReadOnlyList<OwnedCatalogListing> SnapshotCatalogListings(long accountId);

	void PublishCatalogItem(int houseId, MarketSeller seller, int itemId, int quantity, long price, int expectedEffects);
}
