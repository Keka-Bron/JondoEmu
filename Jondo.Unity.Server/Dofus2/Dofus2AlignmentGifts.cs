using System.Collections;
using Jondo.Dofus2.Data;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The gifts each rank of an alignment's orders gives, and at what level (AlignmentRankJntGift.d2o).</summary>
internal static class Dofus2AlignmentGifts
{
    private static Dictionary<int, Dictionary<int, int>> _levels = [];

    public static void Open(string clientFolder) =>
        _levels = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "AlignmentRankJntGift.d2o")).ReadAll().ToDictionary(
            r => Convert.ToInt32(r["id"]),
            r => Numbers(r["gifts"]).Zip(Numbers(r["levels"])).GroupBy(g => g.First).ToDictionary(g => g.Key, g => g.Max(x => x.Second)));

    /// <summary>The level of a gift at a rank, 0 when the rank does not give it.</summary>
    public static int LevelOf(int rank, int gift) => _levels.GetValueOrDefault(rank)?.GetValueOrDefault(gift) ?? 0;

    private static IEnumerable<int> Numbers(object? list) => ((IList?)list ?? Array.Empty<object>()).Cast<object>().Select(Convert.ToInt32);
}
