using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Who looks after each territory, and who is only there while something is on.</summary>
public sealed class KeeperTests
{
    private const long Astrub = 527;

    private static NpcContent Content => NpcContent.Load(new WakfuSettings().ContentFolder);

    /// <summary>A ghoul of Al Howin stood on the platforms of Astrub, in the place of those who look after its plants, its fields and its mines.</summary>
    [Fact]
    public void Each_territory_has_the_protector_that_the_client_names()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        var kinds = Monster.All(folder);
        var territories = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds));
        IReadOnlyDictionary<int, int> keepers = Keepers.Of(folder, [.. territories.All.Select(each => each.Protector.Id)], kinds);
        Assert.Equal((4056, 4058, 4059, 1709), (keepers[292], keepers[299], keepers[300], keepers[203]));
        Assert.True(keepers.Count > territories.All.Select(each => each.Protector.Id).Distinct().Count() * 9 / 10);
        var residents = new Residents(Content, null!, _ => { });
        residents.UseTerritories(territories, maps, keepers);
        Assert.DoesNotContain(residents.Everybody, npc => npc.World == Astrub && npc.Kind is >= 4862 and <= 4865);
        foreach (var (world, protector) in territories.All)
            if (keepers.TryGetValue(protector.Id, out int kind) && world == Astrub)
                Assert.Single(residents.Everybody, npc => npc.World == world && npc.Kind == kind && npc.When.Length == 0
                    && Math.Max(Math.Abs(npc.X - protector.X), Math.Abs(npc.Y - protector.Y)) <= 12);
    }

    /// <summary>Pascal Liko only has quests of an event of 2025, by the dates of the client's tables.</summary>
    [Fact]
    public void The_cook_of_an_event_waits_for_it() =>
        Assert.All(Content.Npcs.Where(npc => npc.Kind == 5773), npc => Assert.Contains("IsAfter", npc.When));
}
