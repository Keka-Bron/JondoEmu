using System;

namespace Jondo.ModApi;

public interface IMarketplaceEquipmentBuyer
{
	bool SupportsEquipmentBuyback { get; }

	int CraftBuybackCount(long sellerAccountId, MarketSeller buyer, DateTimeOffset since);

	MarketBuyResult? BuyEquipment(int listingId, long price, MarketSeller buyer, int? quota, DateTimeOffset since);
}
