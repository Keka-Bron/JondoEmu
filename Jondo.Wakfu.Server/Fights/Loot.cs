using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What beaten monsters leave.</summary>
public static class Loot
{
    // Merge receipts after the pact and inventory have taken their shares.
    // Rolling and granting each source still happen independently.
    internal static IReadOnlyList<(int Item, int Quantity)> Report(IEnumerable<(int Item, int Quantity)> granted) =>
        [.. granted.Where(drop => drop.Quantity > 0).GroupBy(drop => drop.Item)
            .Select(same => (same.Key, same.Sum(drop => drop.Quantity)))];

    /// <summary>Whether something may be left in such a place. A rift is one of the dungeons for the client; ours have no fights with a score.</summary>
    internal static bool Allows(MonsterDrop drop, DungeonRun? run, bool rift) =>
        drop.Stasis <= (run?.Level ?? 0) && drop.Score == 0
        && (!drop.Only.HasFlag(DropPlace.InDungeon) || run is not null || rift)
        && (!drop.Only.HasFlag(DropPlace.OutOfDungeons) || (run is null && !rift))
        && (!drop.Only.HasFlag(DropPlace.OutOfRifts) || !rift)
        && (!drop.Only.HasFlag(DropPlace.Competitive) || run is { Competitive: true });

    /// <summary>Each thing by its own luck, better by a hundredth for each point of prospecting.</summary>
    /// <param name="gain">What the place makes of the luck, in hundredths.</param>
    public static IReadOnlyList<(int Item, int Quantity)> Of(IEnumerable<Monster> beaten, int prospecting, Random luck,
        int gain = 100, DungeonRun? run = null, int boss = 0, bool rift = false)
    {
        double helped = (1 + Math.Clamp(prospecting, 0, 200) / 100.0) * gain / 100;
        var choices = run?.Stele?.Drops.GroupBy(reward => (reward.Item, reward.Quantity))
            .ToDictionary(g => g.Key, g => g.Count());
        List<(int, int)> drops = [];
        foreach (var monster in beaten)
            foreach (var drop in monster.Drops)
            {
                if (!Allows(drop, run, rift))
                    continue;
                if (drop.Stele)
                {
                    if (boss == 0 || monster.Id != boss || choices == null)
                        continue;
                    var key = (drop.Item, drop.Fewest);
                    if (choices.GetValueOrDefault(key) <= 0)
                        continue;
                    choices[key]--;
                }
                if (luck.NextDouble() < drop.Rate * helped)
                    drops.Add((drop.Item, drop.Most == drop.Fewest ? drop.Fewest : luck.Next(drop.Fewest, drop.Most + 1)));
            }
        return Report(drops);
    }
}
