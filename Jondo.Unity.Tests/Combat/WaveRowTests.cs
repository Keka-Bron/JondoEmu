using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The rows of content/fights/dimension_dungeons.json that write their own waves over the
    /// rules: La Source's wave dungeons (client 3.8, 209-212) in three waves, three or four a wave
    /// in adventure mode, and the Pozo de las Sombralmas' boss only with the last one. The divine
    /// dimensions' dungeons of the 3.6 client keep every number they had.
    /// </summary>
    [Collection("MapManager")]
    public class WaveRowTests
    {
        /// <summary>The dungeons of the Twelve's dimensions, on the rules: five waves, every five turns, a quarter less life.</summary>
        private static readonly int[] TheTwelve = { 76, 77, 79, 81, 82, 83, 85, 86, 87, 93, 94, 95, 163, 164, 165 };

        /// <summary>The Dragon's dimension, which writes its waves out (Orukam, Imagiro).</summary>
        private static readonly int[] Dragon = { 133, 134 };

        private const int PozoAdventure = 209, Pozo = 210, ArenaAdventure = 211, Arena = 212;
        private const int Psicopompa = 8394, Colera = 8383;
        private static readonly int[] Ombrames = { 8389, 8390, 8391, 8392 };

        private static MobSpawnManager.MobMember Member(int monster, int grade = 0)
            => new() { Monster = new MobSpawnManager.MonsterData { Id = monster }, GradeIndex = grade };

        /// <summary>A monster of La Source with the 3.8.2.5 world's grade levels: five advanced grades and the adventure one.</summary>
        private static MobSpawnManager.MobMember Source(int monster, int grade, params int[] levels)
        {
            var data = new MobSpawnManager.MonsterData
            {
                Id = monster,
                Grades = levels.Select(level => new MobSpawnManager.MonsterGrade { Level = level }).ToList(),
            };
            return new() { Monster = data, GradeIndex = grade, Level = levels[grade] };
        }

        private static MobSpawnManager.MobMember Amargura(int grade) => Source(Psicopompa, grade, 220, 220, 220, 220, 220, 30);
        private static MobSpawnManager.MobMember Ombrame(int monster, int grade) => Source(monster, grade, 200, 203, 206, 209, 212, 25);

        /// <summary>
        /// Every 3.6 dimension dungeon follows what it followed before the rows could write their
        /// own: five waves every five turns at 75 % life for the Twelve's, the Dragon's three
        /// written waves at full life, the same company beside the bosses; no wave size of its
        /// own and no boss kept for a later wave.
        /// </summary>
        [Fact]
        public void Every_dimension_dungeon_keeps_its_numbers()
        {
            DimensionDungeons.Forget();
            var rules = DimensionDungeons.Current;

            Assert.Equal(5, rules.Waves);
            Assert.Equal(5, rules.EveryTurns);
            Assert.Equal(56, rules.ArrivalState);
            Assert.Equal(75, rules.LifePercentFromSecondWave);
            Assert.Equal(TheTwelve.Concat(Dragon).Concat(new[] { PozoAdventure, Pozo, ArenaAdventure, Arena }).OrderBy(d => d),
                         rules.Dungeons.OrderBy(d => d));

            foreach (int dungeon in TheTwelve)
            {
                Assert.Equal(5, rules.WavesFor(dungeon));
                Assert.Equal(5, rules.EveryTurnsFor(dungeon));
                Assert.Equal(75, rules.LifePercentFor(dungeon));
                Assert.Equal(0, rules.BossInWaveFor(dungeon));
                Assert.All(Enumerable.Range(1, 12), fighters => Assert.Null(rules.WaveSizeFor(dungeon, fighters)));
                Assert.False(rules.Owns.ContainsKey(dungeon));
            }
            foreach (int dungeon in Dragon)
            {
                Assert.Equal(3, rules.WavesFor(dungeon));
                Assert.Equal(100, rules.LifePercentFor(dungeon));
                Assert.Equal(0, rules.BossInWaveFor(dungeon));
                Assert.Null(rules.WaveSizeFor(dungeon, 4));
                Assert.Equal(new[] { 4, 5 }, rules.Owns[dungeon].Waves.Select(w => w.Turns));
            }

            Assert.Equal(new[] { 3649 }, DimensionDungeons.BesideTheBoss(76));
            Assert.Equal(new[] { 8041 }, DimensionDungeons.BesideTheBoss(165));
            Assert.Equal(new[] { 6468, 6471, 6470 }, DimensionDungeons.BesideTheBoss(133));
            Assert.Equal(new[] { 6477, 6474, 6476 }, DimensionDungeons.BesideTheBoss(134));
            Assert.All(TheTwelve.Where(d => d is not 76 and not 165).Concat(new[] { PozoAdventure, Pozo, ArenaAdventure, Arena }),
                       dungeon => Assert.Empty(DimensionDungeons.BesideTheBoss(dungeon)));
        }

        /// <summary>
        /// A dungeon of the Twelve draws the very waves it drew before: the rules' four, every five
        /// turns, the same monsters in the same order for the same fight. The draw below is the
        /// engine's for this group and seed, pinned.
        /// </summary>
        [Fact]
        public void A_dimension_dungeon_draws_the_waves_it_drew_before()
        {
            DimensionDungeons.Forget();
            var group = new List<MobSpawnManager.MobMember>
            {
                Member(3753, 2), Member(3730, 1), Member(3731, 3), Member(3732), Member(3730, 1),
            };

            var rules = DimensionDungeons.Plan(group, new[] { 3753 }, 4, seed: 7);
            Assert.Equal(new[] { 5, 5, 5, 5 }, rules.Select(w => w.Turns));
            Assert.Equal(PinnedDraw, string.Join(" ", rules.SelectMany(w => w.Monsters).Select(m => $"{m.Monster}:{m.Grade}")));

            foreach (int dungeon in TheTwelve)
            {
                var waves = DimensionDungeons.Plan(group, new[] { 3753 }, 4, seed: 7, dungeon: dungeon);
                Assert.Equal(rules.Select(w => w.Turns), waves.Select(w => w.Turns));
                Assert.Equal(rules.SelectMany(w => w.Monsters), waves.SelectMany(w => w.Monsters));
            }
        }

        /// <summary>
        /// Four waves of four after the boss's, for seed 7 (see the test above): every kind once in
        /// a shuffled order, then drawn again, at its grade in the group.
        /// </summary>
        private const string PinnedDraw =
            "3730:1 3732:0 3731:3 3730:1 3732:0 3730:1 3731:3 3732:0 3732:0 3730:1 3731:3 3732:0 3731:3 3730:1 3732:0 3731:3";

        /// <summary>
        /// La Source's wave dungeons: three waves on turns 1, 6 and 11; the Arena's later waves
        /// with a quarter less life, the Pozo's whole; three a wave for one or two characters and
        /// four from three in adventure mode; the Pozo's boss only with the third wave.
        /// </summary>
        [Fact]
        public void La_Source_wave_dungeons_are_fought_in_three_waves()
        {
            DimensionDungeons.Forget();
            var rules = DimensionDungeons.Current;

            foreach (int dungeon in new[] { PozoAdventure, Pozo, ArenaAdventure, Arena })
            {
                Assert.Equal(3, rules.WavesFor(dungeon));
                Assert.Equal(5, rules.EveryTurnsFor(dungeon));
                Assert.False(rules.Owns.ContainsKey(dungeon));
            }
            Assert.Equal(75, rules.LifePercentFor(Arena));
            Assert.Equal(75, rules.LifePercentFor(ArenaAdventure));
            Assert.Equal(100, rules.LifePercentFor(Pozo));
            Assert.Equal(100, rules.LifePercentFor(PozoAdventure));

            foreach (int dungeon in new[] { PozoAdventure, ArenaAdventure })
                Assert.Equal(new int?[] { 3, 3, 4, 4, 4, 4, 4, 4, 4 }, Enumerable.Range(1, 9).Select(f => rules.WaveSizeFor(dungeon, f)));
            Assert.Null(rules.WaveSizeFor(Pozo, 1));
            Assert.Null(rules.WaveSizeFor(Arena, 1));

            Assert.Equal(3, rules.BossInWaveFor(Pozo));
            Assert.Equal(3, rules.BossInWaveFor(PozoAdventure));
            Assert.Equal(0, rules.BossInWaveFor(Arena));
            Assert.Equal(0, rules.BossInWaveFor(ArenaAdventure));

            // The Arena draws two more waves, five turns apart, from the room's monsters, never its boss.
            var group = new List<MobSpawnManager.MobMember> { Member(Colera, 4), Member(8379, 4), Member(8380, 4), Member(8381, 4) };
            var waves = DimensionDungeons.Plan(group, new[] { Colera }, 4, seed: 3, dungeon: Arena);
            Assert.Equal(new[] { 5, 5 }, waves.Select(w => w.Turns));
            Assert.All(waves, w => Assert.Equal(4, w.Monsters.Count));
            Assert.All(waves, w => Assert.DoesNotContain(w.Monsters, m => m.Monster == Colera));
        }

        /// <summary>
        /// The Pozo's boss, kept out of the first wave, leads the third on top of its count: three
        /// and her in adventure mode for one character, four and her in the advanced mode.
        /// </summary>
        [Fact]
        public void The_boss_of_the_Pozo_comes_with_the_last_wave()
        {
            DimensionDungeons.Forget();
            var group = new List<MobSpawnManager.MobMember> { Member(Psicopompa, 5) }
                .Concat(Ombrames.Select(m => Member(m, 5))).ToList();

            var adventure = DimensionDungeons.Plan(group, new[] { Psicopompa }, 3, seed: 5, dungeon: PozoAdventure,
                                                   waiting: new[] { (Psicopompa, 5) });
            Assert.Equal(new[] { 5, 5 }, adventure.Select(w => w.Turns));
            Assert.Equal(new[] { 3, 4 }, adventure.Select(w => w.Monsters.Count));
            Assert.DoesNotContain(adventure[0].Monsters, m => m.Monster == Psicopompa);
            Assert.Equal((Psicopompa, 5), adventure[1].Monsters[0]);
            Assert.Single(adventure[1].Monsters, m => m.Monster == Psicopompa);

            var advanced = DimensionDungeons.Plan(group, new[] { Psicopompa }, 4, seed: 5, dungeon: Pozo,
                                                  waiting: new[] { (Psicopompa, 0) });
            Assert.Equal(new[] { 4, 5 }, advanced.Select(w => w.Monsters.Count));
            Assert.Equal((Psicopompa, 0), advanced[1].Monsters[0]);

            // Without her the waves are the same draw: she only comes on top.
            var alone = DimensionDungeons.Plan(group, new[] { Psicopompa }, 4, seed: 5, dungeon: Pozo);
            Assert.Equal(alone[0].Monsters, advanced[0].Monsters);
            Assert.Equal(alone[1].Monsters, advanced[1].Monsters.Skip(1));
        }

        /// <summary>
        /// The advanced Pozo's room keeps its boss for the last wave: its first wave is the room's
        /// count without her, four up to four characters and one more each up to eight, and she
        /// waits at the grade of the party (party_grades.json, from four).
        /// </summary>
        [Theory]
        [InlineData(1, 4, 0)]
        [InlineData(4, 4, 0)]
        [InlineData(5, 5, 1)]
        [InlineData(8, 8, 4)]
        [InlineData(12, 8, 4)]
        public void A_room_that_keeps_its_boss_fights_its_count_without_her(int fighters, int count, int grade)
        {
            Assert.True(File.Exists(Paths.ContentFile(MonsterPartyGrades.File)));
            var room = new MobSpawnManager.MobGroup
            {
                Modular = true,
                Members = new[] { Amargura(4) }
                    .Concat(Enumerable.Range(0, 8).Select(k => Ombrame(Ombrames[k % 4], 4))).ToList(),
                Later = 1,
            };

            var first = MobSpawnManager.MembersFor(room, fighters);
            Assert.Equal(count, first.Count);
            Assert.DoesNotContain(first, m => m.Monster.Id == Psicopompa);
            Assert.All(first, m => Assert.Equal(grade, m.GradeIndex));

            var waiting = Assert.Single(MobSpawnManager.WaitingFor(room, fighters));
            Assert.Equal(Psicopompa, waiting.Monster.Id);
            Assert.Equal(grade, waiting.GradeIndex);
        }

        /// <summary>
        /// The adventure Pozo's room counts its waves beside the boss and keeps her: three for one
        /// or two characters, four from three, every one at the adventure grade, she too.
        /// </summary>
        [Theory]
        [InlineData(1, 3)]
        [InlineData(2, 3)]
        [InlineData(3, 4)]
        [InlineData(8, 4)]
        public void An_adventure_room_that_keeps_its_boss_counts_its_wave_without_her(int fighters, int count)
        {
            var room = new MobSpawnManager.MobGroup
            {
                Modular = true,
                Members = new[] { Amargura(5) }.Concat(Ombrames.Select(m => Ombrame(m, 5))).ToList(),
                Sizes = new[] { 3, 3, 4 },
                Apart = 1,
                Later = 1,
            };

            var first = MobSpawnManager.MembersFor(room, fighters);
            Assert.Equal(count, first.Count);
            Assert.DoesNotContain(first, m => m.Monster.Id == Psicopompa);
            Assert.All(first, m => Assert.Equal(5, m.GradeIndex));
            Assert.Equal(5, Assert.Single(MobSpawnManager.WaitingFor(room, fighters)).GradeIndex);

            // The same room with its boss in the first wave: her and that count (the Arena's adventure room).
            room.Later = 0;
            var arena = MobSpawnManager.MembersFor(room, fighters);
            Assert.Equal(count + 1, arena.Count);
            Assert.Equal(Psicopompa, arena[0].Monster.Id);
            Assert.Empty(MobSpawnManager.WaitingFor(room, fighters));
        }

        /// <summary>
        /// The rows' rooms on the 3.8.2.5 catalogue's dungeons: the adventure rooms count their
        /// waves, the Pozo's keep the boss, the advanced Arena follows the rules; a room that is
        /// not the boss room, or a dungeon with no row, has nothing of its own.
        /// </summary>
        [Fact]
        public void The_rows_compose_La_Source_s_wave_rooms()
        {
            DimensionDungeons.Forget();
            var all = Catalogue("""
                {"209":{"rooms":[246415620],"bosses":[8394]},
                 "210":{"rooms":[246415360],"bosses":[8394]},
                 "211":{"rooms":[245629188],"bosses":[8383]},
                 "212":{"rooms":[245628928],"bosses":[8383]},
                 "216":{"rooms":[246153216,246154240,246155264],"bosses":[8421]}}
                """);
            if (all == null) return;   // no content tree

            var (sizes, wait) = DimensionDungeons.RoomOf(all[PozoAdventure], 246415620);
            Assert.Equal(new[] { 3, 3, 4 }, sizes);
            Assert.True(wait);
            (sizes, wait) = DimensionDungeons.RoomOf(all[Pozo], 246415360);
            Assert.Null(sizes);
            Assert.True(wait);
            (sizes, wait) = DimensionDungeons.RoomOf(all[ArenaAdventure], 245629188);
            Assert.Equal(new[] { 3, 3, 4 }, sizes);
            Assert.False(wait);
            Nothing(DimensionDungeons.RoomOf(all[Arena], 245628928));

            // Not the boss room, and a dungeon of La Source fought in rooms (Archivos de Corteza).
            Nothing(DimensionDungeons.RoomOf(all[PozoAdventure], 246415360));
            var archives = all[216];
            Nothing(DimensionDungeons.RoomOf(archives, archives.LastRoom));
        }

        /// <summary>
        /// The groups these rows compose: the Pozo's nine (the boss and eight to draw a first wave
        /// of up to eight from) with the boss waiting; the adventure rooms the boss and four; the
        /// advanced Arena the usual eight, the boss leading. On a 3.6 world the 3.6 monsters stand
        /// in for La Source's (the composition does not look at who they are).
        /// </summary>
        [Fact]
        public void A_room_fought_in_waves_is_composed_by_its_row()
        {
            DimensionDungeons.Forget();
            MobSpawnManager.EnsureMonsterData();
            bool source = MobSpawnManager.GetMonsterData(Psicopompa) != null && MobSpawnManager.GetMonsterData(8389) != null;
            int boss = source ? Psicopompa : 3753;
            IReadOnlyList<int> crew = source ? Ombrames : new[] { 3730, 3731, 3732 };
            if (MobSpawnManager.GetMonsterData(boss) == null) return;   // no world base to read

            var all = Catalogue($$$"""
                {"209":{"rooms":[246415620],"bosses":[{{{boss}}}]},
                 "210":{"rooms":[246415360],"bosses":[{{{boss}}}]},
                 "211":{"rooms":[245629188],"bosses":[{{{boss}}}]},
                 "212":{"rooms":[245628928],"bosses":[{{{boss}}}]}}
                """);
            if (all == null) return;   // no content tree

            MobSpawnManager.MobGroup Room(int dungeon)
                => MobSpawnManager.ComposeDungeonRoom(all[dungeon], 0, crew, -1, null)!;

            var pozo = Room(Pozo);
            Assert.Equal(9, pozo.Members.Count);
            Assert.Equal(boss, pozo.Members[0].Monster.Id);
            Assert.Equal(1, pozo.Later);
            Assert.Null(pozo.Sizes);
            Assert.Equal(new[] { 4, 4, 5, 8, 8 }, new[] { 1, 4, 5, 8, 9 }.Select(f => MobSpawnManager.MembersFor(pozo, f).Count));
            Assert.All(new[] { 1, 8 }, f => Assert.DoesNotContain(MobSpawnManager.MembersFor(pozo, f), m => m.Monster.Id == boss));
            Assert.Equal(boss, Assert.Single(MobSpawnManager.WaitingFor(pozo, 1)).Monster.Id);

            var pozoAdventure = Room(PozoAdventure);
            Assert.Equal(5, pozoAdventure.Members.Count);
            Assert.Equal(1, pozoAdventure.Later);
            Assert.Equal(new[] { 3, 3, 4 }, pozoAdventure.Sizes);
            Assert.Equal(new[] { 3, 3, 4, 4 }, new[] { 1, 2, 3, 8 }.Select(f => MobSpawnManager.MembersFor(pozoAdventure, f).Count));
            Assert.DoesNotContain(MobSpawnManager.MembersFor(pozoAdventure, 8), m => m.Monster.Id == boss);

            var arenaAdventure = Room(ArenaAdventure);
            Assert.Equal(5, arenaAdventure.Members.Count);
            Assert.Equal(0, arenaAdventure.Later);
            Assert.Equal(new[] { 4, 4, 5, 5 }, new[] { 1, 2, 3, 8 }.Select(f => MobSpawnManager.MembersFor(arenaAdventure, f).Count));
            Assert.Equal(boss, MobSpawnManager.MembersFor(arenaAdventure, 1)[0].Monster.Id);
            Assert.Empty(MobSpawnManager.WaitingFor(arenaAdventure, 1));

            var arena = Room(Arena);
            Assert.Equal(8, arena.Members.Count);
            Assert.Equal(0, arena.Later);
            Assert.Null(arena.Sizes);
            Assert.Equal(new[] { 4, 4, 5, 8 }, new[] { 1, 4, 5, 8 }.Select(f => MobSpawnManager.MembersFor(arena, f).Count));
            Assert.Equal(boss, MobSpawnManager.MembersFor(arena, 1)[0].Monster.Id);
        }

        /// <summary>
        /// A 3.6 dimension dungeon's room is composed as before: the Ring of Captain Eskarlata's
        /// eight, the boss leading, nobody waiting, no count of its own.
        /// </summary>
        [Fact]
        public void A_dimension_dungeon_s_room_is_composed_as_before()
        {
            const long Ring = 136578048;
            DimensionDungeons.Forget();
            DungeonManager.Initialize();
            MobSpawnManager.EnsureMonsterData();
            var ring = DungeonManager.IsLoaded ? DungeonManager.OfRoom(Ring) : null;
            if (ring == null || MobSpawnManager.GetMonsterData(3753) == null) return;   // no world base

            Nothing(DimensionDungeons.RoomOf(ring, Ring));
            var group = MobSpawnManager.ComposeDungeonRoom(ring, ring.Rooms.IndexOf(Ring), new[] { 3730, 3731, 3732 }, -1, null);
            Assert.NotNull(group);
            Assert.Equal(MobSpawnManager.DungeonGroupSize, group!.Members.Count);
            Assert.Equal(3753, group.Members[0].Monster.Id);
            Assert.Equal(0, group.Later);
            Assert.Null(group.Sizes);
            Assert.Equal(4, MobSpawnManager.MembersFor(group, 1).Count);
            Assert.Empty(MobSpawnManager.WaitingFor(group, 1));
        }

        /// <summary>
        /// A fight against a wave room's group, once placement is over (FightHandler.PlanDimensionWaves):
        /// the Ring plans the rules' four waves of the first's size, as before; on a 3.8.2.5 world
        /// the Pozo plans two with its boss at the head of the last, its adventure mode three
        /// a wave for one character and four from three, and the Arena's adventure mode its boss
        /// in the first wave and three a wave after it.
        /// </summary>
        [Fact]
        public void A_fight_in_a_wave_room_plans_its_row_s_waves()
        {
            DimensionDungeons.Forget();
            DungeonManager.Initialize();
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(3753) == null) return;   // no world base

            var ring = Planned(7_000_301, 136578048, 1, new[] { 3730, 3731, 3732 });
            if (ring != null)
            {
                var (fight, group) = ring.Value;
                int first = MobSpawnManager.MembersFor(group, 1).Count;
                Assert.Equal(4, first);
                Assert.Equal(new[] { 5, 5, 5, 5 }, fight.TimedWaves.Select(w => w.Turns));
                Assert.All(fight.TimedWaves, w => Assert.Equal(first, w.Monsters.Count));
                Assert.All(fight.TimedWaves, w => Assert.DoesNotContain(w.Monsters, m => m.Monster == 3753));
                Assert.Equal(1 + 5, fight.NextWaveRound);
                Assert.Equal(56, fight.WaveArrivalState);
                Assert.Equal(75, fight.WaveLifePercent);
            }

            if (MobSpawnManager.GetMonsterData(Psicopompa) == null) return;   // a 3.6 world: La Source is not in it
            foreach (var (room, players, counts, life) in new[]
            {
                (246415360L, 1, new[] { 4, 5 }, 100), (246415360L, 5, new[] { 5, 6 }, 100),
                (246415620L, 1, new[] { 3, 4 }, 100), (246415620L, 3, new[] { 4, 5 }, 100),
            })
            {
                var pozo = Planned(7_000_310 + players, room, players, Ombrames);
                Assert.NotNull(pozo);
                var (fight, group) = pozo!.Value;
                Assert.DoesNotContain(MobSpawnManager.MembersFor(group, players), m => m.Monster.Id == Psicopompa);
                Assert.Equal(new[] { 5, 5 }, fight.TimedWaves.Select(w => w.Turns));
                Assert.Equal(counts, fight.TimedWaves.Select(w => w.Monsters.Count));
                Assert.DoesNotContain(fight.TimedWaves[0].Monsters, m => m.Monster == Psicopompa);
                var waiting = Assert.Single(MobSpawnManager.WaitingFor(group, players));
                Assert.Equal((Psicopompa, waiting.GradeIndex), fight.TimedWaves[1].Monsters[0]);
                Assert.Equal(1 + 5, fight.NextWaveRound);
                Assert.Equal(life, fight.WaveLifePercent);
                // Every wave at the first one's grade, the boss too: the dungeon's level follows the party.
                int grade = MobSpawnManager.MembersFor(group, players)[0].GradeIndex;
                Assert.All(fight.TimedWaves.SelectMany(w => w.Monsters), m => Assert.Equal(grade, m.Grade));
            }

            var arena = Planned(7_000_320, 245629188, 1, new[] { 8379, 8380, 8381, 8382 });
            Assert.NotNull(arena);
            var (arenaFight, arenaGroup) = arena!.Value;
            Assert.Equal(Colera, MobSpawnManager.MembersFor(arenaGroup, 1)[0].Monster.Id);
            Assert.Equal(4, MobSpawnManager.MembersFor(arenaGroup, 1).Count);
            Assert.Equal(new[] { 3, 3 }, arenaFight.TimedWaves.Select(w => w.Monsters.Count));
            Assert.All(arenaFight.TimedWaves, w => Assert.DoesNotContain(w.Monsters, m => m.Monster == Colera));
            Assert.Equal(75, arenaFight.WaveLifePercent);
            Assert.All(arenaFight.TimedWaves.SelectMany(w => w.Monsters),
                       m => Assert.Equal(MobSpawnManager.MembersFor(arenaGroup, 1)[1].GradeIndex, m.Grade));

            // The advanced Arena: its boss and three for one character, then two waves of four,
            // all at the grade of the party (level 200 up to four characters).
            var advanced = Planned(7_000_321, 245628928, 1, new[] { 8379, 8380, 8381, 8382 });
            Assert.NotNull(advanced);
            var (advancedFight, advancedGroup) = advanced!.Value;
            var firstWave = MobSpawnManager.MembersFor(advancedGroup, 1);
            Assert.Equal(Colera, firstWave[0].Monster.Id);
            Assert.Equal(4, firstWave.Count);
            Assert.Equal(new[] { 4, 4 }, advancedFight.TimedWaves.Select(w => w.Monsters.Count));
            Assert.All(advancedFight.TimedWaves.SelectMany(w => w.Monsters), m => Assert.Equal(firstWave[1].GradeIndex, m.Grade));
            Assert.Equal(75, advancedFight.WaveLifePercent);
        }

        /// <summary>
        /// A wave room's later waves come at the grade its first wave fights at: a monster whose
        /// grade follows the party (party_grades.json: La Source's, level 200 up to four characters
        /// and one grade more for each up to eight) is drawn at that grade, not at the room's; one
        /// at its adventure grade keeps it. The Ring's row stands in for La Source's rooms and their
        /// monsters for its own, which a 3.6 world does not have.
        /// </summary>
        [Theory]
        [InlineData(1, 0)]
        [InlineData(4, 0)]
        [InlineData(6, 2)]
        [InlineData(8, 4)]
        public void Later_waves_come_at_the_first_wave_s_grade(int players, int grade)
        {
            const long Ring = 136578048;
            DimensionDungeons.Forget();
            DungeonManager.Initialize();
            if (!DungeonManager.IsLoaded || DungeonManager.OfRoom(Ring) == null) return;   // no world base
            Assert.True(File.Exists(Paths.ContentFile(MonsterPartyGrades.File)));

            var room = new MobSpawnManager.MobGroup
            {
                Modular = true,
                Members = Enumerable.Range(0, 8).Select(k => Ombrame(Ombrames[k % 4], 4)).ToList(),
            };
            var fight = PlannedWith(7_000_330 + players, Ring, players, room);
            Assert.All(MobSpawnManager.MembersFor(room, players), m => Assert.Equal(grade, m.GradeIndex));
            Assert.Equal(4, fight.TimedWaves.Count);
            Assert.All(fight.TimedWaves.SelectMany(w => w.Monsters), m => Assert.Equal(grade, m.Grade));

            var adventure = new MobSpawnManager.MobGroup
            {
                Modular = true,
                Members = Ombrames.Select(m => Ombrame(m, 5)).ToList(),
            };
            var kept = PlannedWith(7_000_340 + players, Ring, players, adventure);
            Assert.Equal(4, kept.TimedWaves.Count);
            Assert.All(kept.TimedWaves.SelectMany(w => w.Monsters), m => Assert.Equal(5, m.Grade));
        }

        /// <summary>
        /// A fight on <paramref name="room"/> against its composed group, with that many players,
        /// planned as at the end of placement. Null when the running catalogue has no such room.
        /// </summary>
        private static (FightInstance Fight, MobSpawnManager.MobGroup Group)? Planned(int id, long room, int players,
                                                                                      IReadOnlyList<int> crew)
        {
            var dungeon = DungeonManager.IsLoaded ? DungeonManager.OfRoom(room) : null;
            if (dungeon == null) return null;
            var group = MobSpawnManager.ComposeDungeonRoom(dungeon, dungeon.Rooms.IndexOf(room), crew, -1, null);
            if (group == null) return null;
            return (PlannedWith(id, room, players, group), group);
        }

        /// <summary>A fight on <paramref name="room"/> against <paramref name="group"/>, planned as at the end of placement.</summary>
        private static FightInstance PlannedWith(int id, long room, int players, MobSpawnManager.MobGroup group)
        {
            var fight = new FightInstance(id, room);
            for (int k = 0; k < players; k++)
                fight.AddPlayer(new Fighter
                {
                    Id = 900_000_000_100 + k, Name = "Retador", Level = 200, MaxHP = 5000, CurrentHP = 5000,
                    MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
                });

            const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
            object ledger = typeof(FightHandler).GetField("_onTheMap", PrivateStatic)!.GetValue(null)!;
            var entryType = ledger.GetType().GetGenericArguments()[1];
            object entry = Activator.CreateInstance(entryType, nonPublic: true)!;
            entryType.GetField("Group")!.SetValue(entry, group);
            ledger.GetType().GetMethod("TryAdd")!.Invoke(ledger, new object[] { fight.FightId, entry });
            try
            {
                FightHandler.PlanDimensionWaves(fight);
            }
            finally
            {
                ledger.GetType().GetMethod("TryRemove", new[] { typeof(long), entryType.MakeByRefType() })!
                      .Invoke(ledger, new object?[] { fight.FightId, null });
            }
            return fight;
        }

        /// <summary>A room with nothing of its own on a row: no wave sizes, nobody waiting.</summary>
        private static void Nothing((IReadOnlyList<int>? Sizes, bool BossesWait) room)
        {
            Assert.Null(room.Sizes);
            Assert.False(room.BossesWait);
        }

        /// <summary>
        /// The dungeons of an inline catalogue (datos/dungeons.json's shape) with the content
        /// tree's patches, each with its last room set. Null when there is no content tree.
        /// </summary>
        private static IReadOnlyDictionary<int, DungeonManager.Dungeon>? Catalogue(string json)
        {
            string authored = Paths.ContentFile(DungeonManager.AuthoredFile);
            if (!File.Exists(authored)) return null;
            string directory = Path.Combine(Environment.CurrentDirectory, "wave-row-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string catalogue = Path.Combine(directory, "dungeons.json");
                File.WriteAllText(catalogue, json);
                var all = DungeonManager.ReadSnapshot(catalogue, authored);
                foreach (var dungeon in all.Values)
                    DungeonManager.OrderRoom(dungeon, new Dictionary<long, string>(),
                        new Dictionary<long, (long, long, long, long)>(), new Dictionary<int, HashSet<long>>());
                return all;
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
