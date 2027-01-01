using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// What each mimic has of all that its kind may leave. INFERRED: the client says of some of it that it asks for something more, and not for what; it is told here by what there
/// is: the runic one has sixteen amounts of shards, as many as there are brackets of levels; each fragment is of a relic, which has a level, the last of one of those
/// brackets; and there is a blueprint for the sword of each nation, when that mimic is only in the dungeons of their lands.
/// </summary>
/// <param name="nations">Whose land each world is by the client, whoever holds it now.</param>
internal sealed class MimicLoot(IReadOnlyDictionary<int, Item> items, IReadOnlyDictionary<long, int> nations)
{
    private const int Brackets = 16;

    /// <summary>The blueprint of the sword of each nation, by the names of the client.</summary>
    private static readonly IReadOnlyDictionary<int, int> _swords = new Dictionary<int, int> { [26718] = 30, [26720] = 31, [26721] = 32, [26719] = 33 };

    /// <summary>1 to 20, 21 to 35 and so on up to 231 to 245.</summary>
    internal static int BracketOf(int level) => Math.Clamp((level - 6) / 15, 0, Brackets - 1);

    public static MimicLoot From(string clientFolder, IReadOnlyDictionary<int, Item> items)
    {
        Dictionary<int, long> worlds = Territory.All(clientFolder).DistinctBy(land => land.Id).ToDictionary(land => land.Id, land => land.World);
        return new(items, Protector.All(clientFolder).Where(each => each.Nation != 0 && worlds.ContainsKey(each.Zone)).GroupBy(each => worlds[each.Zone])
            .ToDictionary(world => world.Key, world => world.GroupBy(each => each.Nation).MaxBy(same => same.Count())!.Key));
    }

    public Monster Of(Monster kind, int level, DungeonRun? run)
    {
        if (kind.Family != Fight.MimicFamily)
            return kind;
        int bracket = BracketOf(level), nation = run is null ? 0 : nations.GetValueOrDefault(run.Dungeon.Entry);
        Dictionary<int, int> amounts = kind.Drops.Where(drop => drop.Conditional).GroupBy(drop => drop.Item).Where(same => same.Count() == Brackets)
            .ToDictionary(same => same.Key, same => same.Select(drop => drop.Fewest).Order().ElementAt(bracket));
        return kind with
        {
            Drops = [.. kind.Drops.Where(drop => !drop.Conditional
                || (amounts.TryGetValue(drop.Item, out int amount) ? drop.Fewest == amount
                    : _swords.TryGetValue(drop.Item, out int own) ? own == nation
                    : RelicOf(drop.Item) is not { } relic || BracketOf(relic.Level) <= bracket))],
        };
    }

    /// <summary>What so many of a fragment make.</summary>
    private Item? RelicOf(int fragment) => items.GetValueOrDefault(fragment)?.Actions.Where(action => action.Values.Count > 1)
        .Select(action => int.TryParse(action.Values[1], out int whole) ? items.GetValueOrDefault(whole) : null).FirstOrDefault(whole => whole is not null);
}
