using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IMarketSalesFeed
{
	long LatestSaleId(long sellerAccountId);

	IReadOnlyList<MarketSale> SalesAfter(long sellerAccountId, long lastId, int limit, long settledBeforeUnix);
}
