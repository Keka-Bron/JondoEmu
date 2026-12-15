using System;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    public class RareMonsterTests
    {
        [Fact]
        public void The_file_reads_percentages_and_reason_and_skips_invalid_rows()
        {
            var rows = RareMonsters.Parse("""
                { "rare_monsters": [
                  { "monster": 823, "spawn_chances": 12.5, "why": "rare encounter" },
                  { "monster": 824, "spawn_chances": 101, "why": "invalid chance" },
                  { "monster": 825, "spawn_chances": -1, "why": "invalid chance" },
                  { "monster": 823, "spawn_chances": 90, "why": "duplicate monster" }
                ] }
                """);

            var rare = Assert.Single(rows);
            Assert.Equal(823, rare.Monster);
            Assert.Equal(12.5, rare.SpawnChances);
            Assert.Equal("rare encounter", rare.Why);
        }

        [Fact]
        public void A_rare_member_is_kept_only_on_its_group_roll_and_only_once()
        {
            var original = RareMonsters.All.ToArray();
            RareMonsters.Use(RareMonsters.Parse("""
                { "rare_monsters": [
                  { "monster": 823, "spawn_chances": 25 },
                  { "monster": 824, "spawn_chances": 100 },
                  { "monster": 825, "spawn_chances": 0 }
                ] }
                """));
            try
            {
                    int[] monsterIds = { 31, 823, 823, 824, 825, 32 };
                    double[] draws = { 0.249, 0.99, 0 };
                int draw = 0;
                    Assert.Equal(new[] { 0, 1, 3, 5 },
                        RareMonsters.FilterGroupMemberIndices(monsterIds, () => draws[draw++]));
                    Assert.Equal(3, draw);
            }
            finally
            {
                RareMonsters.Use(original);
                Restore();
            }
        }

        [Fact]
        public void The_content_file_has_the_declared_schema()
        {
            string path = Paths.ContentFile(RareMonsters.File);
            Assert.True(File.Exists(path));
            var rare = Assert.Single(RareMonsters.Parse(File.ReadAllText(path)));
            Assert.Equal(1057, rare.Monster);
            Assert.Equal(2, rare.SpawnChances);
        }

        private static void Restore()
        {
            string path = Paths.ContentFile(RareMonsters.File);
            RareMonsters.Use(File.Exists(path)
                ? RareMonsters.Parse(File.ReadAllText(path))
                : Array.Empty<RareMonsters.Rare>());
        }
    }
}
