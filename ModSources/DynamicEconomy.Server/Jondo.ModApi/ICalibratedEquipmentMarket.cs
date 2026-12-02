using System.Collections.Generic;

namespace Jondo.ModApi;

public interface ICalibratedEquipmentMarket
{
	IReadOnlyList<EquipmentListing> EquipmentListings(int houseId, long sellerAccountId);

	GeneratedEquipment PrepareVerifiedEquipment(int itemId, int seed, IReadOnlyList<int> runeIds, string expectedEffects);

	GeneratedEquipment PreparePlannedEquipment(int itemId, int seed, IReadOnlyList<NativeTemplateLine> expectedTemplate, IReadOnlyDictionary<int, int> values);

	int PublishTrackedEquipment(int houseId, MarketSeller seller, GeneratedEquipment generated, long price);

	IReadOnlyList<PlayerMarketSale> RecentPlayerSales(long excludedSellerAccountId, long sinceUnix, int limit);
}
