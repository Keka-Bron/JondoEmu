using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IBulkCatalogMarket
{
	IReadOnlyList<CatalogPublishResult> PublishCatalogBatch(MarketSeller seller, IReadOnlyList<CatalogToPublish> items);
}
