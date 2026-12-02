using System.Collections.Generic;

namespace Jondo.ModApi;

public record MarketHouseInfo(int Id, int MaxItemLevel, int MaxListings, IReadOnlyList<int> Types, IReadOnlyList<int> Lots);
