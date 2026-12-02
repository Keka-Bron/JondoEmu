using System.Collections.Generic;

namespace Jondo.ModApi;

public interface ISyntheticListingBatchControl
{
	IReadOnlyList<int> RemoveListings(int houseId, MarketSeller seller, IReadOnlyList<MarketListing> listings);
}
