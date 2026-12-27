using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What beaten monsters leave.</summary>
public static class Loot
{
    // Merge receipts after the pact and inventory have taken their shares.
    // Rolling and granting each source still happen independently.
    internal static IReadOnlyList<(int Item, int Quantity)> Report(IEnumerable<(int Item, int Quantity)> granted) =>
        [.. granted.Where(drop => drop.Quantity > 0).GroupBy(drop => drop.Item)
            .Select(same => (same.Key, same.Sum(drop => drop.Quantity)))];

    /// <summary>Each thing by its own luck, better by a hundredth for each point of prospecting.</summary>
    /// <param name="gain">What the place makes of the luck, in hundredths.</param>
    public static IReadOnlyList<(int Item, int Quantity)> Of(IEnumerable<Monster> beaten, int prospecting, Random luck, int gain = 100)
    {
        double helped = (1 + Math.Max(0, prospecting) / 100.0) * gain / 100;
        return
        [
            .. beaten.SelectMany(monster => monster.Drops).Where(drop => luck.NextDouble() < drop.Rate * helped)
                .GroupBy(drop => drop.Item).Select(same => (same.Key, same.Count())),
        ];
    }
}
