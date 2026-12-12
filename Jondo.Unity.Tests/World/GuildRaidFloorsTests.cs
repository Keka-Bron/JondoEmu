using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Gigalodón's floors: the lifts and passages read off the client's maps, the Luminarium's
    /// board of lantern fish, and the key fragments that open the last floor (the guides).
    /// </summary>
    [Collection("guild raids")]
    public class GuildRaidFloorsTests : IDisposable
    {
        private readonly string _file;

        public GuildRaidFloorsTests()
        {
            _file = Path.Combine(Path.GetTempPath(), $"jondo-raidfloors-{Guid.NewGuid():N}.db");
            GuildStore.ConnectionStringOverride = $"Data Source={_file}";
            GuildRaidBoard.Forget();
            GuildRaidManager.Forget();
        }

        [Fact]
        public async Task The_last_floor_contains_one_group_with_one_Willorque()
        {
            const long bossMap = 239080463;
            var maps = DatabaseManager.MapsOfSubArea(Raids.Of(Raids.Gigalodon).Floors[^1]);
            if (!maps.Contains(bossMap) || MobSpawnManager.GetMonsterData(8252) == null) return;
            if (MapManager.GetMapInfo(bossMap) == null) MapManager.Initialize();
            var guild = GuildStore.Create(7001, "Abyss", 165, 8, 16744448, 9476018);
            GuildStore.SpendGuildKamas(guild.Id, -1000);
            var board = GuildRaidBoard.Purchase(7001, Raids.Gigalodon).Raid;
            try
            {
                await GuildRaidManager.LaunchAsync(board);
                var group = Assert.Single(MobSpawnManager.GetMobsForMap(bossMap));
                Assert.Equal(8252, Assert.Single(group.Members).Monster.Id);
                Assert.All(maps.Where(map => map != bossMap), map => Assert.Empty(MobSpawnManager.GetMobsForMap(map)));
            }
            finally
            {
                foreach (long map in maps) MobSpawnManager.RestoreMap(map);
            }
        }

        public void Dispose()
        {
            GuildRaidManager.Forget();
            GuildRaidBoard.Forget();
            GuildStore.ConnectionStringOverride = null;
            TestDatabases.ReleasePool(_file);
            try { File.Delete(_file); } catch (IOException) { }
        }

        [Fact]
        public async Task Each_intermediate_boss_has_one_group_without_random_duplicates()
        {
            var abyss = Raids.Of(Raids.Gigalodon);
            var floors = new[] { abyss.Floors[1], abyss.Floors[3] };
            var maps = floors.SelectMany(DatabaseManager.MapsOfSubArea).ToArray();
            if (!maps.Contains(239081223L) || !maps.Contains(239081990L)) return;
            if (MapManager.GetMapInfo(239081223) == null) MapManager.Initialize();
            if (MobSpawnManager.GetMonsterData(8333) == null) MobSpawnManager.InitializeAndSpawnAll();
            if (MobSpawnManager.GetMonsterData(8333) == null) return;
            var guild = GuildStore.Create(7001, "Abyss", 165, 8, 16744448, 9476018);
            GuildStore.SpendGuildKamas(guild.Id, -1000);
            var board = GuildRaidBoard.Purchase(7001, Raids.Gigalodon).Raid;
            try
            {
                await GuildRaidManager.LaunchAsync(board);
                var bosses = new (long Map, int Boss, int[] Group)[]
                {
                    (239081223, 8333, [8333, 8324, 8365, 8325]),
                    (239081990, 8332, [8332, 8326, 8326, 8365, 8327, 8325]),
                };
                foreach (var boss in bosses)
                {
                    var group = Assert.Single(maps.SelectMany(map => MobSpawnManager.GetMobsForMap(map)
                        .Where(group => group.Members.Any(member => member.Monster.Id == boss.Boss))
                        .Select(group => (Map: map, Group: group))));
                    Assert.Equal(boss.Map, group.Map);
                    Assert.Equal(boss.Group, group.Group.Members.Select(member => member.Monster.Id));
                }
            }
            finally
            {
                foreach (long map in maps) MobSpawnManager.RestoreMap(map);
            }
        }

        /// <summary>A raid of the Abyss with 7001 and 7002 inside, set up by hand.</summary>
        private static RaidInstance Inside()
        {
            var raid = new RaidInstance(77, Raids.Gigalodon, 1, 7001, DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
            raid.Add(7001);
            raid.Add(7002);
            GuildRaidManager.Remember(raid);
            return raid;
        }

        [Fact]
        public void Marked_abyss_boss_boards_fit_twelve_fighters()
        {
            long[] arenas = [239077639, 239077382, 239077391, GuildRaidManager.GigalodonArena];
            foreach (long arena in arenas)
            {
                if (GuildRaidStagings.PlacementOf(arena) is not { } marked) continue;
                var fight = new FightInstance(1, 1, arena) { PeopleCap = GuildRaidManager.AbyssBossPeopleCap };
                fight.SetPlacementCells(marked.Red, marked.Blue);
                Assert.Equal(12, FightHandler.CapOf(fight));
                for (int i = 0; i < 12; i++)
                {
                    Assert.Equal(FightInstance.JoinRefusal.None, fight.CanJoin(FightInstance.Azules, FightHandler.CapOf(fight)));
                    fight.AddPlayer(new Fighter { Id = 8000 + i, TeamId = FightInstance.Azules, MaxHP = 1, CurrentHP = 1 });
                }
                Assert.Equal(FightInstance.JoinRefusal.TeamFull, fight.CanJoin(FightInstance.Azules, FightHandler.CapOf(fight)));
            }
            Assert.Equal(8, FightHandler.CapOf(new FightInstance(2, 1)));
        }

        /// <summary>A press switches the fish and its neighbours; a shuffled board is never solved already.</summary>
        [Fact]
        public void A_press_switches_the_fish_and_its_neighbours()
        {
            var lit = new bool[16];
            GuildRaidLuminarium.Press(lit, 5);                        // row 1, column 1
            Assert.Equal(new[] { 1, 4, 5, 6, 9 }, Enumerable.Range(0, 16).Where(i => lit[i]));
            GuildRaidLuminarium.Press(lit, 0);                        // a corner switches itself and two neighbours
            Assert.Equal(new[] { 0, 5, 6, 9 }, Enumerable.Range(0, 16).Where(i => lit[i]));
            Assert.False(GuildRaidLuminarium.Shuffled(new Random(3)).All(l => l));
        }

        [Fact]
        public async Task The_Execrabe_statue_room_requires_a_win_on_the_boss_map()
        {
            var raid = Inside();
            raid.Open(4);
            Assert.NotNull(GuildRaidManager.ClosedFloorNotice(7001, 239083016, "fr"));
            var defeated = new Dictionary<int, int> { [GuildRaidExecrabe.Boss] = 1 };
            await GuildRaidManager.AdvanceByFightAsync(raid, 4, defeated, mapId: 239079430);
            Assert.NotNull(GuildRaidManager.ClosedFloorNotice(7001, 239083016, "fr"));
            await GuildRaidManager.AdvanceByFightAsync(raid, 4, defeated, mapId: 239081990);
            Assert.Null(GuildRaidManager.ClosedFloorNotice(7001, 239083016, "fr"));
        }

        /// <summary>
        /// The Mureine gives the second fragment and the Exécrabe the third; the first and the fourth
        /// come by chance. With the four the last floor opens.
        /// </summary>
        [Fact]
        public async Task The_four_fragments_open_the_last_floor()
        {
            var raid = Inside();
            var fighters = new long[] { 7001, 7002 };
            await GuildRaidManager.AwardFragmentsAsync(raid, fighters, new Dictionary<int, int> { [8333] = 1 }, _ => false);
            await GuildRaidManager.AwardFragmentsAsync(raid, fighters, new Dictionary<int, int> { [8332] = 1 }, _ => false);
            Assert.Equal(new[] { 2, 3 }, raid.Fragments.OrderBy(f => f));
            Assert.False(raid.IsOpen(6));

            await GuildRaidManager.AwardFragmentsAsync(raid, fighters, new Dictionary<int, int> { [GuildRaidManager.KrakHaine] = 1 }, _ => true);
            Assert.Equal(new[] { 1, 2, 3, 4 }, raid.Fragments.OrderBy(f => f));
            Assert.True(raid.IsOpen(6));
            Assert.Equal(1, raid.GoalAt(32));

            Assert.Equal(0.01, GuildRaidManager.FirstFragmentChance(4_999));
            Assert.Equal(0.05, GuildRaidManager.FirstFragmentChance(5_000));
            Assert.Equal(0.10, GuildRaidManager.FirstFragmentChance(7_000));
            Assert.Equal(0.20, GuildRaidManager.FirstFragmentChance(10_001));
        }

        [Fact]
        public async Task Only_the_eighteen_underwater_groups_count_for_the_first_lift()
        {
            long[] underwater = [239080206, 239080717, 239080718, 239081229, 239081230];
            var abyss = Raids.Of(Raids.Gigalodon);
            var firstFloor = DatabaseManager.MapsOfSubArea(abyss.Floors[0]);
            if (!underwater.All(firstFloor.Contains)) return;
            if (MapManager.GetMapInfo(underwater[0]) == null) MapManager.Initialize();
            if (MobSpawnManager.GetMonsterData(8324) == null) MobSpawnManager.InitializeAndSpawnAll();
            if (MobSpawnManager.GetMonsterData(8324) == null) return;
            var guild = GuildStore.Create(7001, "Abyss", 165, 8, 16744448, 9476018);
            GuildStore.SpendGuildKamas(guild.Id, -1000);
            var board = GuildRaidBoard.Purchase(7001, Raids.Gigalodon).Raid;
            try
            {
                var raid = await GuildRaidManager.LaunchAsync(board);
                var groups = underwater.SelectMany(map =>
                {
                    var local = MobSpawnManager.GetMobsForMap(map);
                    Assert.InRange(local.Count, 3, 4);
                    return local.Select(group => (Map: map, Group: group));
                }).ToArray();
                Assert.Equal(18, groups.Length);
                Assert.All(groups, row =>
                {
                    Assert.InRange(row.Group.Members.Count, 1, 6);
                    Assert.All(row.Group.Members, member => Assert.Contains(member.Monster.Id, new[] { 8324, 8365 }));
                });
                Assert.All(firstFloor.Except(underwater), map => Assert.Empty(MobSpawnManager.GetMobsForMap(map)));

                var beaten = new Dictionary<int, int> { [8324] = 1 };
                Task Win(int i) => GuildRaidManager.AdvanceByFightAsync(raid, 1, beaten, groups[i].Group.MobId, groups[i].Map);
                for (int i = 0; i < 16; i++) await Win(i);
                await Win(0);
                await GuildRaidManager.AdvanceByFightAsync(raid, 1, beaten, -1234, 239080724);
                Assert.False(raid.IsOpen(2));
                await Task.WhenAll(Task.Run(() => Win(16)), Task.Run(() => Win(17)));
                Assert.True(raid.IsOpen(2));
                Assert.Equal(1, raid.GoalAt(GuildRaidManager.ClearFirstFloorGoal));
            }
            finally
            {
                foreach (long map in abyss.Floors.SelectMany(DatabaseManager.MapsOfSubArea))
                    MobSpawnManager.RestoreMap(map);
            }
        }
    }
}
