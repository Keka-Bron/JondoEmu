using System.Collections.Generic;

namespace Jondo.DynamicEconomy;

public sealed record CostResult(decimal? Cost, IReadOnlyList<int> Missing, bool Cycle, bool Invalid);
