using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Who goes with whom out in the world, and who does not belong there.</summary>
public sealed class OpenWorldGroupTests
{
    private const long BellaphoneIsland = 1478, CelestialPrairies = 146;
    private const int CelestialFamily = 1160, CelestialGobball = 5891;

    /// <summary>Those that only come when they are called in their dungeon, two of them in the same one.</summary>
    private static readonly int[] _called = [1636, 1750, 1751, 1753, 4889];

    private static string Content => new WakfuSettings().ContentFolder;

    [Fact]
    public void Those_who_follow_are_of_every_kind_and_never_more_than_three_alike()
    {
        Random dice = new(11);
        for (int time = 0; time < 400; time++)
            for (int kinds = 1; kinds <= 9; kinds++)
            {
                IReadOnlyList<int> all = MonsterArea.Following([.. Enumerable.Range(1, kinds)], MonsterArea.Horde - 1, dice);
                Assert.Equal(7, all.Count);
                Assert.Equal(Math.Min(kinds, 7), all.Distinct().Count());
                Assert.True(kinds < 3 || all.GroupBy(kind => kind).All(same => same.Count() <= 3));
            }
    }

    [Fact]
    public async Task An_archmonster_or_a_dominant_goes_with_seven_of_all_sorts_of_its_family()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, maps, kinds, Content);
        var territories = new Territories(folder, maps, kinds, dungeons);
        await using var monsters = new MonsterGroups(maps, kinds, []) { Dungeons = dungeons, Territories = territories };
        void Check(MonsterGroup group, string what)
        {
            int leader = group.Monsters[0].Kind.Id;
            int[] others = [.. group.Monsters.Skip(1).Select(monster => monster.Kind.Id)];
            Assert.True(group.Monsters.Count == 8, $"{what}: {group.Monsters.Count}");
            Assert.True(kinds[leader].Rank is MonsterRank.Archmonster or MonsterRank.Dominant && !others.Contains(leader), what);
            Assert.True(territories.With(leader).Where(kind => kind != leader).ToHashSet().SetEquals(others), $"{what}: {string.Join(",", others)}");
            Assert.True(others.GroupBy(kind => kind).All(same => same.Count() <= 3), what);
            Assert.Equal(8, group.Monsters.Select(monster => (monster.Place.X, monster.Place.Y)).Distinct().Count());
        }

        MonsterArea[] ours = [.. MonsterArea.Load(Content).Where(area => area.Name.EndsWith("among its own", StringComparison.Ordinal))];
        Assert.True(ours.Length > 50);
        foreach (MonsterArea area in ours)
            Check(Assert.Single(await monsters.BringAsync(area with { Passing = true })), area.Name);

        // And those that come with the events of a territory.
        var all = Challenge.All(folder);
        var lists = Challenge.Lists(folder);
        foreach (var (world, protector) in territories.All.Where(each => each.World is 527 or 1134))
            foreach (Challenge horde in lists[protector.Challenges].Select(each => all[each.Challenge]).Where(each => each.Kind == ChallengeKind.Hordes).DistinctBy(each => each.Id))
            {
                int leader = horde.Of("specialBreedId");
                MonsterArea area = ChallengeHandler.Pack(world, protector, territories.Of(world).First(each => each.Protector.Id == protector.Id).Ground, horde, [leader, .. territories.With(leader)]);
                foreach (MonsterGroup group in await monsters.BringAsync(area))
                    Check(group, area.Name);
            }
    }

    [Fact]
    public void Those_who_are_called_in_a_dungeon_and_those_who_meddle_wait_nowhere()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, maps, kinds, Content);
        var territories = new Territories(folder, maps, kinds, dungeons);
        const int reincarnated = 4744;                                   // the six with Chaferfu: the client has them as archmonsters, and nobody calls them
        foreach (MonsterArea area in dungeons.All.SelectMany(dungeon => dungeons.AreasOf(dungeon.World)))
        {
            Assert.DoesNotContain(area.Monsters, _called.Contains);
            Assert.DoesNotContain(area.Monsters, kind => kind != reincarnated && kinds[kind].Rank is MonsterRank.Archmonster or MonsterRank.Intervention);
        }

        Assert.DoesNotContain(2018, dungeons.AreasOf(1451).SelectMany(area => area.Monsters));   // the old boss beside the new one
        foreach (var (_, protector) in territories.All)
            Assert.All(protector.Monsters.SelectMany(wanted => territories.KindsOf(wanted.Family)), kind => Assert.Equal(MonsterRank.Common, kind.Rank));
        Assert.All(MonsterArea.Load(Content), area => Assert.DoesNotContain(area.Monsters, _called.Contains));
    }

    /// <summary>Several monsters share a name, one of a low level and another of the highest: a group out in the world has those of its place.</summary>
    [Fact]
    public void No_group_mixes_levels_that_do_not_go_together()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        string[] wrong = [.. MonsterArea.Load(Content).Where(area => !area.Together && !area.Staged && area.Monsters.Count > 1)
            .Where(area => area.Monsters.Max(kind => kinds[kind].MinLevel) - area.Monsters.Min(kind => kinds[kind].MinLevel) > 25 || area.Monsters.Any(kind => kinds[kind].Rank == MonsterRank.Archmonster))
            .Select(area => area.Name)];
        Assert.True(wrong.Length == 0, string.Join("\n", wrong));
    }

    /// <summary>The client asks how many of an archmonster there are before it comes: that is who comes, and not another one of its name.</summary>
    [Fact]
    public void Who_comes_with_an_event_is_whom_the_client_counts()
    {
        if (MapTests.Client is not { } folder)
            return;
        var all = Challenge.All(folder);
        var groups = Challenge.GroupsIn(Content);
        int seen = 0;
        foreach (var (id, when) in Challenge.Lists(folder).Values.SelectMany(list => list))
            if (System.Text.RegularExpressions.Regex.Match(when, @"GetMonsterCountInZone\((\d+)\)") is { Success: true } match
                && groups.GetValueOrDefault(all[id].Of("userGroupTemplateId")) is { } group)
            {
                seen++;
                Assert.Equal([int.Parse(match.Groups[1].Value)], group);
            }
        Assert.True(seen > 50, $"{seen}");
    }

    [Fact]
    public void The_celestial_ones_are_in_their_prairies_and_not_on_the_island()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, maps, kinds, Content);
        Assert.DoesNotContain(MonsterArea.Load(Content).Where(area => area.World == BellaphoneIsland).SelectMany(area => area.Monsters), kind => kinds[kind].Family == CelestialFamily);
        IReadOnlyList<MonsterArea> rooms = dungeons.AreasOf(CelestialPrairies);
        Assert.Equal([0, 0, 0, CelestialGobball], rooms.Select(room => room.Boss));
        Assert.Equal(4, rooms.Select(room => room.Room).Distinct().Count());
        Assert.All(rooms.SelectMany(room => room.Monsters), kind => Assert.Equal(CelestialFamily, kinds[kind].Family));
    }
}
