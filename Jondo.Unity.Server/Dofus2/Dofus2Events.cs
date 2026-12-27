using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The yearly events that Dofus 2.07 has: the island of Nowel and the archipelago of Vulkania, that boats sail to. While
/// one is shut nobody sails there; whoever is there already stays and sails back when they like.
/// </summary>
internal static class Dofus2Events
{
    private const int NowelArea = 42, VulkaniaArea = 50, FrigostArea = 48;

    /// <summary>What Nowel sends to Frigost: the Minotoball and the three Dragoturkeys of the season.</summary>
    private static readonly int[] NowelMonsters = [2819, 3117, 3118, 3119];

    /// <summary>Today, for the calendar of the events.</summary>
    internal static Func<DateTime> Today { get; set; } = () => DateTime.Now;

    /// <summary>Whether the event of an area is on; true of an area of none.</summary>
    internal static bool IsOpen(int area) => area switch
    {
        NowelArea => IsOn(Dofus2Rules.Current.Nowel, SeasonalEvents.Kwismas),
        VulkaniaArea => IsOn(Dofus2Rules.Current.Vulkania, SeasonalEvents.Vulkania),
        _ => true,
    };

    private static bool IsOn(EventMode held, int season) => held switch
    {
        EventMode.On => true,
        EventMode.Off => false,
        _ => SeasonalEvents.OnTheCalendar(season, Today()),
    };

    /// <summary>Whether what a reply does takes nobody to the place of an event that is shut.</summary>
    internal static bool MaySail(Dofus2Player player, IReadOnlyList<string> acts)
    {
        foreach (string act in acts)
            if (act.StartsWith("map.go:", StringComparison.Ordinal) && long.TryParse(act.Split(':')[1], out long map)
                && Dofus2Monsters.AreaOf(map) is var area && area != Dofus2Monsters.AreaOf(player.MapId) && !IsOpen(area))
                return false;
        return true;
    }

    /// <summary>The monster of an event that joins a new group of a map, when the operator lets them out and the dice say so.</summary>
    internal static Dofus2MonsterKind? GuestOf(long mapId, Random random) =>
        Dofus2Rules.Current is { EventMonsters: true } rules && Dofus2Monsters.AreaOf(mapId) == FrigostArea && IsOpen(NowelArea)
        && random.Next(100) < rules.EventMonsterChance ? Dofus2Monsters.Kind(NowelMonsters[random.Next(NowelMonsters.Length)]) : null;
}
