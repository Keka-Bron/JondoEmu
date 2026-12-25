using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What beaten monsters leave.</summary>
public static class Loot
{
    /// <summary>Each thing by its own luck, better by a hundredth for each point of prospecting.</summary>
    public static IReadOnlyList<(int Item, int Quantity)> Of(IEnumerable<Monster> beaten, int prospecting, Random luck)
    {
        double helped = 1 + Math.Max(0, prospecting) / 100.0;
        return
        [
            .. beaten.SelectMany(monster => monster.Drops).Where(drop => luck.NextDouble() < drop.Rate * helped)
                .GroupBy(drop => drop.Item).Select(same => (same.Key, same.Count())),
        ];
    }
}
