using System.Collections.Generic;

namespace Jondo.ModApi;

public record GeneratedEquipment(string Token, int ItemId, IReadOnlyList<EquipmentRange> Ranges, IReadOnlyList<EquipmentStat> Stats)
{
	public string SerializedEffects { get; init; } = "";
}
