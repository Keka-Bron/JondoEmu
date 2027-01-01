using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Kanojedo's punching bag is placed by hand, in the Kanojedo and the dojo, and nowhere
    /// else. The tables list it among Amakna's subareas, and a group of the level-13 monsters of an
    /// ordinary map came out with it, level 100 and ten thousand life points.
    /// </summary>
    public sealed class PunchingBagRosterTests
    {
        private const int AmaknaSubarea = 10;

        [Fact]
        public void No_subarea_roster_puts_the_punching_bag_in_its_groups()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString + ";Mode=ReadOnly");
            try { connection.Open(); } catch (SqliteException) { return; }   // no data
            var rosters = MobSpawnManager.LoadSubareaRosters(connection);
            if (!rosters.TryGetValue(AmaknaSubarea, out var amakna) || amakna.Count == 0) return;   // no data

            Assert.DoesNotContain(MobSpawnManager.PunchingBag, amakna);
            Assert.All(rosters.Values, roster => Assert.DoesNotContain(MobSpawnManager.PunchingBag, roster));
            Assert.False(MobSpawnManager.Roams(MobSpawnManager.PunchingBag));
        }

        /// <summary>A subarea's pool is made of its maps' groups, so the bags placed by hand in the Kanojedo of Astrub reached its streets.</summary>
        [Theory]
        [InlineData(MobSpawnManager.PunchingBag)]
        [InlineData(3588)]
        public void A_group_drawn_from_the_neighbours_never_has_a_bag(int bag)
        {
            const long astrubStreet = 191105026;
            Assert.Null(MobSpawnManager.BuildRandomGroup(astrubStreet, new List<int> { bag }, new List<int> { 300, 301 }, new HashSet<int>()));
        }

        private const int MilifutaieSubarea = 482;

        [Theory]
        [InlineData(3588)]
        [InlineData(3589)]
        [InlineData(3590)]
        [InlineData(3591)]
        [InlineData(3592)]
        public void The_training_punchbags_of_Milifutaie_never_roam(int bag)
        {
            Assert.True(MobSpawnManager.IsTrainingBag(bag));
            Assert.False(MobSpawnManager.Roams(bag));
            Assert.False(MobSpawnManager.Roams(88081169, bag));
        }

        [Fact]
        public void No_subarea_roster_puts_a_training_punchbag_in_its_groups()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString + ";Mode=ReadOnly");
            try { connection.Open(); } catch (SqliteException) { return; }   // no data
            var rosters = MobSpawnManager.LoadSubareaRosters(connection);
            if (!rosters.TryGetValue(MilifutaieSubarea, out var milifutaie) || milifutaie.Count == 0) return;   // no data

            Assert.DoesNotContain(milifutaie, MobSpawnManager.IsTrainingBag);
            Assert.NotEmpty(milifutaie);   // the zone's piwis and arachnids stay
        }

        [Fact]
        public void A_roster_holding_only_the_punching_bag_is_skipped_not_rebuilt_from_the_unfiltered_list()
        {
            var monsters = new Dictionary<int, MobSpawnManager.MonsterData>
            {
                [MobSpawnManager.PunchingBag] = new() { Id = MobSpawnManager.PunchingBag },
            };

            var eligible = MobSpawnManager.RoamingRoster(
                new[] { MobSpawnManager.PunchingBag }, monsters);

            Assert.Empty(eligible);
        }
    }
}
