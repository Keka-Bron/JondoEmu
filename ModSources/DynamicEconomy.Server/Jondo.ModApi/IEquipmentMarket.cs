using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IEquipmentMarket
{
	int GetEquipmentLevel(int itemId);

	GeneratedEquipment GenerateEquipment(int itemId, IReadOnlyList<int> runeIds, int seed);

	void PublishEquipment(int houseId, MarketSeller seller, GeneratedEquipment generated, long price);

	void DiscardEquipment(GeneratedEquipment generated);
}
