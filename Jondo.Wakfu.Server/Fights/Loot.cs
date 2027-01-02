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

    /// <summary>Whether something may be left in such a place. A rift is one of the dungeons for the client.</summary>
    /// <param name="score">What all of them together have done to a boss that is only scored, which is what the client shows as the score; 0 in the other fights.</param>
    /// <remarks>The world outside is as the second level of stasis, which is what the client has its encyclopedia at.</remarks>
    internal static bool Allows(MonsterDrop drop, DungeonRun? run, bool rift, long score = 0) =>
        drop.Stasis <= (run?.Level ?? Stasis.Normal) && drop.Score <= score
        && (!drop.Only.HasFlag(DropPlace.InDungeon) || run is not null || rift)
        && (!drop.Only.HasFlag(DropPlace.OutOfDungeons) || (run is null && !rift))
        && (!drop.Only.HasFlag(DropPlace.OutOfRifts) || !rift)
        && (!drop.Only.HasFlag(DropPlace.Competitive) || run is { Competitive: true });

    /// <summary>What a kind leaves in a fight: whoever a stone has brought has only the prizes of it, as the scenes of the client show them.</summary>
    internal static Monster As(Monster kind, IReadOnlyList<Guest>? guests) => guests?.FirstOrDefault(guest => guest.Kind == kind.Id) is { Barred.Count: > 0 } guest
        ? kind with { Drops = [.. kind.Drops.Where(drop => !guest.Barred.Contains(drop.Item))] } : kind;

    /// <summary>What a kind leaves with the steles of its dungeon as they are.</summary>
    internal static Monster As(Monster kind, AwakeSteles? steles) => steles?.Of(kind) ?? kind;

    /// <summary>Each thing by its own luck, better by a hundredth for each point of prospecting.</summary>
    /// <param name="gain">What the place makes of the luck, in hundredths.</param>
    /// <param name="shared">How the tries that are for all of a side are shared; without it all are for this one.</param>
    /// <param name="may">Whether this one may have an item that asks for something more, such as a quest.</param>
    public static IReadOnlyList<(int Item, int Quantity)> Of(IEnumerable<Monster> beaten, int prospecting, Random luck,
        int gain = 100, DungeonRun? run = null, int boss = 0, bool rift = false, SharedTries? shared = null, long score = 0, Func<int, bool>? may = null)
    {
        double helped = (1 + Math.Clamp(prospecting, 0, 200) / 100.0) * gain / 100;
        var choices = run?.Stele?.Drops.GroupBy(reward => (reward.Item, reward.Quantity))
            .ToDictionary(g => g.Key, g => g.Count());
        List<(int, int)> drops = [];
        Dictionary<int, int> rolled = [];
        shared?.Next();
        foreach (var (at, monster) in beaten.Index())
            foreach (var (line, drop) in monster.Drops.Index())
            {
                if (!Allows(drop, run, rift, score) || (drop.Conditional && may?.Invoke(drop.Item) == false))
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
                int tries = drop.Tries <= 0 ? 1 : shared?.Of(at, line, drop.Tries, luck) ?? drop.Tries;
                if (drop.Limit > 0)
                    tries = Math.Min(tries, drop.Limit - rolled.GetValueOrDefault(drop.Item));
                if (tries <= 0)
                    continue;
                rolled[drop.Item] = rolled.GetValueOrDefault(drop.Item) + tries;
                for (; tries > 0; tries--)
                    if (luck.NextDouble() < drop.Rate * helped)
                        drops.Add((drop.Item, drop.Most == drop.Fewest ? drop.Fewest : luck.Next(drop.Fewest, drop.Most + 1)));
            }
        return Report(drops);
    }
}

/// <summary>
/// Some things are tried so many times in a fight and not once for each of those who win it: each of those tries is for
/// one of them, whoever it is. They ask in turn for their share.
/// </summary>
public sealed class SharedTries(int winners)
{
    private readonly Dictionary<(int Monster, int Line), int[]> _shares = [];
    private int _winner = -1;

    /// <summary>It is the turn of the next of them.</summary>
    internal void Next() => _winner++;

    internal int Of(int monster, int line, int tries, Random luck)
    {
        if (!_shares.TryGetValue((monster, line), out int[]? shares))
        {
            _shares[(monster, line)] = shares = new int[Math.Max(1, winners)];
            for (; tries > 0; tries--)
                shares[luck.Next(shares.Length)]++;
        }

        return _winner < shares.Length ? shares[_winner] : 0;
    }
}
