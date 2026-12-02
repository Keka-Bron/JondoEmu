using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IMarketplaceSnapshot
{
	IReadOnlyList<OwnedCatalogListing> SnapshotListings(IReadOnlyCollection<int> houseIds);
}
