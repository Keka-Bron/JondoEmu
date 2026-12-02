using System.Collections.Generic;

namespace Jondo.ModApi;

public record LotSourceEvidence(IReadOnlySet<int> Harvested, IReadOnlySet<int> SimpleRunes, IReadOnlySet<int> BossDrops, IReadOnlySet<int>? Runes = null, IReadOnlySet<int>? ExclusiveBoss50 = null);
