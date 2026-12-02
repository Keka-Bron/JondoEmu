using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IResourceBootstrapNative
{
	IReadOnlyList<ResourceTemplate> ResourceTemplates();

	MarketHouseInfo ResourceHouse();

	IReadOnlyList<OwnedMarketListing> SnapshotResourceListings(IReadOnlyList<long> accountIds);
}
