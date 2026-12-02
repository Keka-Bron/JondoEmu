using System.Collections.Generic;

namespace Jondo.ModApi;

public interface INativeForgemagic
{
	string RollAndApply(int itemId, IReadOnlyList<int> runeIds, int seed);
}
