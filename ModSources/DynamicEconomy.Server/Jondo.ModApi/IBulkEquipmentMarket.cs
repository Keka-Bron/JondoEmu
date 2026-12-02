using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IBulkEquipmentMarket
{
	bool BulkTransactions { get; }

	IReadOnlyList<int> PublishEquipmentBatch(int houseId, MarketSeller seller, IReadOnlyList<EquipmentToPublish> items);
}
