using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// La Source's dungeons (client 3.8) on the rules every client shares: the adventure grade,
    /// the rooms whose guide counts the monsters beside the boss, and the one content tree, whose
    /// patches for La Source a 3.6 catalogue leaves out.
    /// </summary>
    /// <remarks>
    /// The monsters are built with the 3.8.2.5 world's grade levels, so these run on a 3.6 world:
    /// Anguira (8374) 200, 203, 206, 209, 212 and 25; the Amargura de la Psicopompa (8394) 220 on
    /// five grades and 30; Zuhul (8427) 20, 25, 30, 35, 40 and 1600.
    /// </remarks>
    [Collection("MapManager")]
    public class DungeonCompositionTests
    {
        private static MobSpawnManager.MonsterData Monster(int id, params int[] levels)
            => new() { Id = id, Grades = levels.Select(level => new MobSpawnManager.MonsterGrade { Level = level }).ToList() };

        private static MobSpawnManager.MonsterData Anguira() => Monster(8374, 200, 203, 206, 209, 212, 25);
        private static MobSpawnManager.MonsterData Psicopompa() => Monster(8394, 220, 220, 220, 220, 220, 30);
        private static MobSpawnManager.MonsterData Zuhul() => Monster(8427, 20, 25, 30, 35, 40, 1600);

        private static MobSpawnManager.MobMember At(MobSpawnManager.MonsterData data, int grade)
            => new() { Monster = data, GradeIndex = grade, Level = data.Grades[grade].Level };

        /// <summary>A boss room of La Source: the boss first, then eight, every one at <paramref name="grade"/>.</summary>
        private static MobSpawnManager.MobGroup BossRoom(int grade, int[] sizes)
            => new()
            {
                Modular = true,
                Members = new[] { At(Psicopompa(), grade) }
                    .Concat(Enumerable.Range(0, sizes.Max()).Select(_ => At(Anguira(), grade))).ToList(),
                Sizes = sizes,
                Apart = 1,
            };

        /// <summary>
        /// The adventure grade is a sixth and last grade below the first. Zuhul's sixth is his
        /// level-1600 final, above his first: he has none, by his own data. Ilyzaelle's six are
        /// all 220, and a monster of five grades has none.
        /// </summary>
        [Fact]
        public void The_adventure_grade_is_a_sixth_grade_below_the_first()
        {
            Assert.Equal(5, AdventureMode.AdventureGradeIndex(Anguira()));
            Assert.Equal(5, AdventureMode.AdventureGradeIndex(Psicopompa()));
            Assert.Null(AdventureMode.AdventureGradeIndex(Zuhul()));
            Assert.Null(AdventureMode.AdventureGradeIndex(Monster(4967, 220, 220, 220, 220, 220, 220)));
            Assert.Null(AdventureMode.AdventureGradeIndex(Monster(101, 1, 2, 3, 4, 5)));
            Assert.Null(AdventureMode.AdventureGradeIndex((MobSpawnManager.MonsterData?)null));

            Assert.Equal(5, AdventureMode.PartyGrades(Anguira()));
            Assert.Equal(6, AdventureMode.PartyGrades(Zuhul()));
        }

        /// <summary>
        /// The evolutive subareas are the client's <c>isEvolutive</c>, 1 or true; a world without
        /// the key or the table, as a 3.6 one, has none and does not fail.
        /// </summary>
        [Fact]
        public void Evolutive_subareas_come_from_the_client_data_and_a_3_6_world_has_none()
        {
            using var world = new SqliteConnection("Data Source=:memory:");
            world.Open();
            using (var command = world.CreateCommand())
            {
                command.CommandText = "CREATE TABLE SubAreaTemplates (Id INTEGER PRIMARY KEY, Data TEXT);" +
                    "INSERT INTO SubAreaTemplates VALUES (82, '{\"areaId\":8}'), (1138, '{\"isEvolutive\":1}'), " +
                    "(1139, '{\"isEvolutive\":0}'), (1164, '{\"isEvolutive\":true}'), (5, NULL), (6, 'not json');";
                command.ExecuteNonQuery();
            }
            Assert.Equal(new[] { 1138, 1164 }, AdventureMode.ReadEvolutive(world).OrderBy(id => id));

            using var empty = new SqliteConnection("Data Source=:memory:");
            empty.Open();
            Assert.Empty(AdventureMode.ReadEvolutive(empty));
        }

        /// <summary>
        /// An adventure room's members move to their adventure grade, the ones that have one.
        /// </summary>
        [Fact]
        public void An_adventure_room_stands_at_the_adventure_grade()
        {
            var moved = MobSpawnManager.AtAdventureGrade(new[] { At(Psicopompa(), 4), At(Anguira(), 2), At(Zuhul(), 4) });

            Assert.Equal(new[] { 5, 5, 4 }, moved.Select(m => m.GradeIndex));
            Assert.Equal(new[] { 30, 25, 40 }, moved.Select(m => m.Level));
        }

        /// <summary>
        /// An adventure boss room: «3 ennemis (le boss + 2 monstres)» for one or two characters,
        /// boss + 3 for three, boss + 4 for four or more (Dofus pour les noobs, the Source
        /// dungeons' adventure pages). The party grades of party_grades.json never take a member
        /// off its adventure grade.
        /// </summary>
        [Theory]
        [InlineData(1, 3)]
        [InlineData(2, 3)]
        [InlineData(3, 4)]
        [InlineData(4, 5)]
        [InlineData(8, 5)]
        public void An_adventure_boss_room_counts_its_monsters_beside_the_boss(int fighters, int enemies)
        {
            var room = BossRoom(5, new[] { 2, 2, 3, 4 });

            var fighting = MobSpawnManager.MembersFor(room, fighters);

            Assert.Equal(enemies, fighting.Count);
            Assert.Equal(8394, fighting[0].Monster.Id);
            Assert.All(fighting, member => Assert.Equal(5, member.GradeIndex));
        }

        /// <summary>
        /// An advanced boss room: «Si vous faites le combat avec 1 à 4 personnages : il y aura le
        /// boss + 4 monstres» up to boss + 8 for eight, nine enemies (Dofus pour les noobs,
        /// «Archives d'Écorce»), every one at the grade of the party: 200 up to four, 212 for
        /// eight, and never the adventure grade.
        /// </summary>
        [Theory]
        [InlineData(1, 5, 0)]
        [InlineData(4, 5, 0)]
        [InlineData(5, 6, 1)]
        [InlineData(7, 8, 3)]
        [InlineData(8, 9, 4)]
        [InlineData(12, 9, 4)]
        public void An_advanced_boss_room_brings_the_boss_and_up_to_eight_more(int fighters, int enemies, int grade)
        {
            Assert.True(File.Exists(Paths.ContentFile(MonsterPartyGrades.File)));
            var room = BossRoom(4, new[] { 4, 4, 4, 4, 5, 6, 7, 8 });

            var fighting = MobSpawnManager.MembersFor(room, fighters);

            Assert.Equal(enemies, fighting.Count);
            Assert.Equal(8394, fighting[0].Monster.Id);
            Assert.All(fighting, member => Assert.Equal(grade, member.GradeIndex));
        }

        /// <summary>A room counted beside its boss is composed with room for its bosses and its largest count.</summary>
        [Fact]
        public void A_room_counted_beside_its_boss_is_composed_with_room_for_nine()
        {
            MobSpawnManager.EnsureMonsterData();
            int[] jalatos = { 101, 134, 148, 149, 4822 };

            var nine = MobSpawnManager.ComposeRoom(jalatos, new[] { 147 }, 4, 5, 121373185, capacity: 9);
            var eight = MobSpawnManager.ComposeRoom(jalatos, new[] { 147 }, 4, 5, 121373185);

            Assert.Equal(9, nine.Count);
            Assert.Equal(147, nine[0].Monster.Id);
            Assert.Equal(8, eight.Count);
            Assert.Equal(eight.Select(m => m.Monster.Id), nine.Take(8).Select(m => m.Monster.Id));
        }

        /// <summary>
        /// Its alternatives are one per count it reaches, each for the fewest fighters that meet
        /// it: boss + 2 for one, boss + 3 for three, boss + 4 for four.
        /// </summary>
        [Fact]
        public void A_room_counted_beside_its_boss_shows_one_alternative_per_count()
        {
            MobSpawnManager.EnsureMonsterData();
            var group = MobSpawnManager.ComposeOffMap(new[] { 147, 149, 134, 101, 148 }.Select(m => (m, 0)))!;
            group.Modular = true;
            group.Sizes = new[] { 2, 2, 3, 4 };
            group.Apart = 1;

            var actor = MapActorMessages.MonsterGroup(group, false);
            var roleplay = Assert.IsType<ActorInformationCaseRolePlayActor>(actor.ActorInformation!.ActorCase).Value;
            var alternatives = Assert.IsType<RolePlayActorCaseMonsterGroupActor>(roleplay.ActorCase).Value.Identification.Alternatives;

            Assert.Equal(new[] { 1, 3, 4 }, alternatives.Select(a => a.PlayerCount));
            Assert.Equal(new[] { 3, 4, 5 }, alternatives.Select(a => a.Monsters.Count()));
            Assert.All(alternatives, a => Assert.Equal(147, a.Monsters[0].Gid));
        }

        /// <summary>
        /// A party size that keeps the count but moves the party grades has its own alternative:
        /// the Escondite's boss room brings boss + 6 up to six characters, and a boss of
        /// party_grades.json (Ilyzaelle, 4967, from four) stands a grade higher for five and six.
        /// </summary>
        [Fact]
        public void A_party_size_that_moves_the_grades_keeps_its_alternative()
        {
            MobSpawnManager.EnsureMonsterData();
            Assert.True(File.Exists(Paths.ContentFile(MonsterPartyGrades.File)));
            var group = MobSpawnManager.ComposeOffMap(new[] { 4967, 147, 149, 134, 101, 148, 147, 149, 134 }.Select(m => (m, 0)))!;
            group.Modular = true;
            group.Sizes = new[] { 6, 6, 6, 6, 6, 6, 7, 8 };
            group.Apart = 1;

            var actor = MapActorMessages.MonsterGroup(group, false);
            var roleplay = Assert.IsType<ActorInformationCaseRolePlayActor>(actor.ActorInformation!.ActorCase).Value;
            var alternatives = Assert.IsType<RolePlayActorCaseMonsterGroupActor>(roleplay.ActorCase).Value.Identification.Alternatives;

            Assert.Equal(new[] { 1, 5, 6, 7, 8 }, alternatives.Select(a => a.PlayerCount));
            Assert.Equal(new[] { 7, 7, 7, 8, 9 }, alternatives.Select(a => a.Monsters.Count()));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, alternatives.Select(a => a.Monsters[0].Grade));
        }

        /// <summary>
        /// The content tree's La Source patches on the 3.8.2.5 catalogue's rooms: Ecos Hieráticos
        /// (220) ends in the Templo de Tiama, the Zuhul terraces keep nobody, the boss rooms count
        /// beside their boss.
        /// </summary>
        [Fact]
        public void La_Source_patches_apply_on_a_3_8_catalogue()
        {
            string authored = Paths.ContentFile(DungeonManager.AuthoredFile);
            Assert.True(File.Exists(authored));
            string directory = Path.Combine(Environment.CurrentDirectory, "dungeon-composition-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                // The rooms of datos/dungeons.json of client 3.8.2.5, in its order.
                string catalogue = Path.Combine(directory, "dungeons.json");
                File.WriteAllText(catalogue, """
                    {"208":{"rooms":[243139584],"bosses":[8427]},
                     "213":{"rooms":[245891332,245892356,245893380],"bosses":[8426]},
                     "214":{"rooms":[245891072,245892096,245893120],"bosses":[8426]},
                     "216":{"rooms":[246153216,246154240,246155264],"bosses":[8421]},
                     "219":{"rooms":[246939908,246940932,246942980,246944004],"bosses":[8378]},
                     "220":{"rooms":[246943744,246939648,246940672,246942720],"bosses":[8378]},
                     "221":{"rooms":[243013126]},"222":{"rooms":[243014150]},"223":{"rooms":[243015174]},
                     "224":{"rooms":[243016198]},"225":{"rooms":[243017222]}}
                    """);

                var all = DungeonManager.ReadSnapshot(catalogue, authored);

                var echoes = all[220];
                Assert.False(echoes.Authored);
                Assert.Equal(new long[] { 246939648, 246940672, 246942720, 246943744 }, echoes.Rooms);
                DungeonManager.OrderRoom(echoes, new Dictionary<long, string>(),
                    new Dictionary<long, (long, long, long, long)>(), new Dictionary<int, HashSet<long>>());
                Assert.Equal(246943744, echoes.LastRoom);
                Assert.Equal(new[] { 4, 4, 4, 4, 5, 6, 7, 8 }, echoes.Sizes[246943744]);

                foreach (var (id, terrace) in new[] { (208, 243139584L), (221, 243013126L), (222, 243014150L),
                                                      (223, 243015174L), (224, 243016198L), (225, 243017222L) })
                    Assert.Contains(terrace, all[id].EmptyRooms);

                Assert.Equal(new[] { 2, 2, 3, 4 }, all[213].Sizes[245893380]);
                Assert.Equal(new[] { 3, 3, 4, 4 }, all[213].Sizes[245892356]);
                Assert.Equal(new[] { 6, 6, 6, 6, 6, 6, 7, 8 }, all[214].Sizes[245893120]);
                Assert.Equal(new[] { 4, 4, 4, 4, 5, 6, 7, 8 }, all[216].Sizes[246155264]);
                Assert.False(all[219].Sizes.ContainsKey(246942980));
                Assert.All(all.Values.SelectMany(d => d.Sizes.Values).SelectMany(s => s),
                           count => Assert.InRange(count, 1, DungeonOverrideContent.MaxRoomSize));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// The same content on a 3.6 catalogue, which ends at 205: La Source's patches are left
        /// out, nothing is thrown, and the dungeons it has are as before.
        /// </summary>
        [Fact]
        public void La_Source_patches_are_left_out_on_a_3_6_catalogue()
        {
            string authored = Paths.ContentFile(DungeonManager.AuthoredFile);
            if (!File.Exists(Paths.DungeonsJson) || !File.Exists(authored)) return;
            var catalogue = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Paths.DungeonsJson))!;
            if (catalogue.ContainsKey("220")) return; // a 3.8 catalogue: the test above covers it

            var overrides = DungeonOverrideContent.Overrides(
                (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(authored))!);
            var missing = DungeonOverrideContent.ValidateTargets(catalogue, overrides);
            var all = DungeonManager.ReadSnapshot(Paths.DungeonsJson, authored);

            foreach (string id in new[] { "208", "213", "214", "215", "216", "217", "218", "219", "220", "221", "225" })
                Assert.Contains(id, missing);
            Assert.DoesNotContain("83", missing);
            Assert.False(all.ContainsKey(220));
            Assert.True(all.ContainsKey(83));
            // The two Nowel boss rooms and Skeunk's Hideout specify party counts.
            Assert.Equal(new long[] { 66326528, 66850816, 107481088, 107482112, 107483136, 107484160, 107485184 },
                all.Values.Where(d => !d.Authored).SelectMany(d => d.Sizes.Keys).OrderBy(map => map));
            Assert.Equal(872, Assert.Single(all[37].Bosses));
            Assert.Equal(1194, Assert.Single(all[38].Bosses));
            Assert.Equal(new[] { 872, 2622, 840, 845 }, all[37].Lineups[66850816].Take(4).Select(m => m.Monster));
            Assert.Equal(new[] { 1194, 3108, 3109, 3107, 906 }, all[38].Lineups[66326528].Take(5).Select(m => m.Monster));
            foreach (var (id, map) in new[] { (37, 66850816L), (38, 66326528L) })
            {
                Assert.Equal(8, all[id].Lineups[map].Count);
                Assert.Equal(new[] { 4, 4, 4, 4, 5, 6, 7, 8 }, all[id].Sizes[map]);
            }
        }
    }
}
