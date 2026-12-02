using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IForgedEquipmentMarket
{
	GeneratedEquipment PrepareForgedEquipment(int itemId, int seed, IReadOnlyList<NativeTemplateLine> expectedTemplate, IReadOnlyDictionary<int, int> values, IReadOnlySet<int> overEffects, IReadOnlyDictionary<int, int> addedEffects);
}
