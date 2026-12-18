using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// La Source's adventure fights (client 3.8) at the level of the strongest character: the
    /// client's scale formulas (luaformulas 2, 3, 4 and 5 with the monster's characRatios), who
    /// counts for the level, and when a fight is brought to it. The worked examples are the ones of
    /// wave1-adventure-formula.md, section 5, at levels 1, 50 and 200.
    /// </summary>
    [Collection("MapManager")]
    public class AdventureScalingTests
    {
        private const int Hidrada = 8374, Sepulcraneo = 8389, Psicopompa = 8394, Zuhul = 8427, Joris = 8435;

        /// <summary>The Pozo de las Sombralmas' boss room: adventure (subarea 1159) and advanced (1147).</summary>
        private const long PozoAdventure = 246415620, PozoAdvanced = 246415360;

        /// <summary>The first of Zuhul's quest terraces, subarea 1164.</summary>
        private const long Terrace = 243013126;

        /// <summary>
        /// The characRatios of the Pozo's monsters (8389-8392, 8394) as the 3.8.2.5 world keeps
        /// them in MonsterTemplates.Data: life 1, vitality 0, the four characteristics 1.041032,
        /// wisdom 0.887939, range and movement points 1, damage percent 0.001531.
        /// </summary>
        private const string PozoRatios =
            "{\"characRatios\": {\"Array\": [{\"values\": {\"Array\": [19.0, 1.0]}}, " +
            "{\"values\": {\"Array\": [15.0, 1.0410319566726685]}}, {\"values\": {\"Array\": [14.0, 1.0410319566726685]}}, " +
            "{\"values\": {\"Array\": [10.0, 1.0410319566726685]}}, {\"values\": {\"Array\": [11.0, 0.0]}}, " +
            "{\"values\": {\"Array\": [0.0, 1.0]}}, {\"values\": {\"Array\": [23.0, 1.0]}}, " +
            "{\"values\": {\"Array\": [13.0, 1.0410319566726685]}}, {\"values\": {\"Array\": [25.0, 0.0015310000162571669]}}, " +
            "{\"values\": {\"Array\": [12.0, 0.8879389762878418]}}]}, \"scaleGradeRef\": 5}";

        /// <summary>
        /// A monster's adventure grade (the sixth) as the 3.8.2.5 world has it: 8374 level 25, 46 life,
        /// 6 AP, 2 MP; 8389 level 25, 50 life, 6 AP, 3 MP; the boss 8394 level 30, 110 life, 9 AP, 3 MP.
        /// </summary>
        private static MonsterGradeStats AdventureGrade(int monster) => monster switch
        {
            Hidrada => new MonsterGradeStats { Level = 25, LifePoints = 46, ActionPoints = 6, MovementPoints = 2,
                                               Strength = 25, Intelligence = 25, Chance = 25, Agility = 25, Wisdom = 20, GradeXp = 300 },
            Sepulcraneo => new MonsterGradeStats { Level = 25, LifePoints = 50, ActionPoints = 6, MovementPoints = 3,
                                                   Strength = 25, Intelligence = 25, Chance = 25, Agility = 25, Wisdom = 20, GradeXp = 300 },
            _ => new MonsterGradeStats { Level = 30, LifePoints = 110, ActionPoints = 9, MovementPoints = 3,
                                         Strength = 40, Intelligence = 40, Chance = 40, Agility = 40, Wisdom = 30, GradeXp = 1200 },
        };

        private static IReadOnlyDictionary<int, double> RatiosOf(int monster)
            => monster == Hidrada ? AdventureScaling.ReadRatios("{\"characRatios\": {\"Array\": []}}") : AdventureScaling.ReadRatios(PozoRatios);

        /// <summary>
        /// The report's table, column by column: the level shown, the experience each pays, life,
        /// the four characteristics, wisdom, movement and action points.
        /// </summary>
        [Theory]
        [InlineData(Hidrada, 1, 25, 102, 190, 64, 64, 2, 6)]
        [InlineData(Hidrada, 50, 50, 10000, 580, 145, 145, 2, 6)]
        [InlineData(Hidrada, 200, 200, 100000, 5500, 800, 800, 4, 6)]
        [InlineData(Sepulcraneo, 1, 25, 102, 190, 67, 58, 3, 6)]
        [InlineData(Sepulcraneo, 50, 50, 10000, 580, 150, 129, 3, 6)]
        [InlineData(Sepulcraneo, 200, 200, 100000, 5500, 832, 711, 5, 6)]
        [InlineData(Psicopompa, 1, 30, 6, 250, 82, 71, 3, 9)]
        [InlineData(Psicopompa, 50, 50, 20640, 580, 150, 129, 3, 9)]
        [InlineData(Psicopompa, 200, 200, 500000, 5500, 832, 711, 4, 9)]
        public void An_adventure_grade_scales_as_the_report_works_it_out(int monster, int strongest, int level, int xp,
                                                                         int life, int characteristic, int wisdom,
                                                                         int movement, int action)
        {
            var scaled = AdventureScaling.ScaleGrade(AdventureGrade(monster), RatiosOf(monster), monster == Psicopompa, strongest);

            Assert.Equal(level, scaled.Level);
            Assert.Equal(xp, scaled.GradeXp);
            Assert.Equal(life, scaled.LifePoints);
            Assert.Equal(new[] { characteristic, characteristic, characteristic, characteristic },
                         new[] { scaled.Strength, scaled.Intelligence, scaled.Chance, scaled.Agility });
            Assert.Equal(wisdom, scaled.Wisdom);
            Assert.Equal(movement, scaled.MovementPoints);
            Assert.Equal(action, scaled.ActionPoints);
        }

        /// <summary>
        /// The report's other columns, which the client's formulas give and the engine does not read
        /// off a monster's grade: vitality (formula 4), damage percent (5) and range (12, as 3).
        /// </summary>
        [Theory]
        [InlineData(Hidrada, 25, 190, 64, 0)]
        [InlineData(Hidrada, 50, 580, 145, 0)]
        [InlineData(Hidrada, 200, 5500, 800, 2)]
        [InlineData(Sepulcraneo, 25, 1, 7, 0)]
        [InlineData(Sepulcraneo, 200, 1, 8, 2)]
        [InlineData(Psicopompa, 30, 1, 7, 0)]
        [InlineData(Psicopompa, 200, 1, 8, 1)]
        public void The_columns_left_out_follow_the_same_formulas(int monster, int level, int vitality, int damage, int range)
        {
            var ratios = RatiosOf(monster);
            int gradeLevel = AdventureGrade(monster).Level;

            Assert.Equal(vitality, AdventureScaling.Life(level, AdventureScaling.Ratio(ratios, 11)));
            Assert.Equal(damage, AdventureScaling.Characteristic(level, AdventureScaling.Ratio(ratios, 25)));
            Assert.Equal(range, AdventureScaling.Points(level, 0, gradeLevel));
        }

        /// <summary>
        /// The formulas' edges, as their Lua reads: two significant figures rounded half up, at
        /// least one life; a base of -1 or 0 movement points kept, a range of 0 scaled; never below
        /// the grade's level, where formula 3 is no number; the level capped at 200, and the 200
        /// branch of getEXP.
        /// </summary>
        [Fact]
        public void The_formulas_keep_their_edges()
        {
            Assert.Equal(1, AdventureScaling.Life(1, 1.0));
            Assert.Equal(1, AdventureScaling.Life(200, 0.0));
            Assert.Equal(13, AdventureScaling.Life(5, 1.0));             // floor(5^1.625) = 13, two figures already
            Assert.Equal(250, AdventureScaling.Life(30, 1.0));           // 251 -> 250
            Assert.Equal(-1, AdventureScaling.MovementPoints(200, -1, 25));
            Assert.Equal(0, AdventureScaling.MovementPoints(200, 0, 30));   // the bosses 8383 and 8421 do not walk
            Assert.Equal(4, AdventureScaling.MovementPoints(200, 3, 30));
            Assert.Equal(1, AdventureScaling.Points(200, 0, 30));           // range, formula 12, has no bypass
            Assert.Equal(3, AdventureScaling.Points(10, 3, 25));
            Assert.Equal(1.0, AdventureScaling.Ratio(new Dictionary<int, double>(), 10));
            Assert.Equal(102, AdventureScaling.Experience(1, false));
            Assert.Equal(6, AdventureScaling.Experience(1, true));
            Assert.Equal(100000, AdventureScaling.Experience(200, false));
            Assert.Equal(500000, AdventureScaling.Experience(200, true));
            Assert.Equal(110000, AdventureScaling.Experience(210, false));

            var omega = AdventureScaling.ScaleGrade(AdventureGrade(Hidrada), RatiosOf(Hidrada), false, 250);
            Assert.Equal(200, omega.Level);
            Assert.Equal(100000, omega.GradeXp);
        }

        [Fact]
        public void The_ratios_are_read_off_the_template_and_default_to_one()
        {
            var pozo = AdventureScaling.ReadRatios(PozoRatios);
            Assert.Equal(10, pozo.Count);
            Assert.Equal(0.0, pozo[11]);
            Assert.Equal(0.8879389762878418, pozo[12]);

            Assert.Empty(AdventureScaling.ReadRatios("{\"m_flags\": 4}"));
            Assert.Empty(AdventureScaling.ReadRatios("not json"));
            Assert.Equal(1.0, AdventureScaling.Ratio(AdventureScaling.ReadRatios("{}"), 0));
        }

        /// <summary>
        /// The strongest character: the players' characters on the blue side, capped at 200. Not an
        /// ally monster, even one a player plays (Joris in Zuhul's quest fights), a companion, a
        /// summon or a double.
        /// </summary>
        [Fact]
        public void The_strongest_character_is_a_character_of_the_blue_side()
        {
            var fight = new FightInstance(7_100_001, PozoAdventure);
            Assert.Equal(0, AdventureScaling.StrongestLevel(fight));

            fight.AddPlayer(Person(1, 37));
            fight.AddPlayer(Person(2, 180));
            fight.AddPlayer(new Fighter { Id = -10, IsMonster = true, MonsterId = Joris, IsPlayedAlly = true, DrivenBy = 1, Level = 199 });
            fight.AddPlayer(new Fighter { Id = -11, IsMonster = true, CompanionId = 1, DrivenBy = 1, Level = 199 });
            fight.AddPlayer(new Fighter { Id = -12, Invocador = 1, Level = 199 });
            fight.AddPlayer(new Fighter { Id = -13, EsIlusion = true, Level = 199 });
            Assert.Equal(180, AdventureScaling.StrongestLevel(fight));

            fight.AddPlayer(Person(3, 230));
            Assert.Equal(200, AdventureScaling.StrongestLevel(fight));
        }

        /// <summary>
        /// A 3.6 world has no evolutive subarea: no fight is an adventure fight, nothing is scaled,
        /// a wave comes as it is, and a monster with no adventure grade is never touched.
        /// </summary>
        [Fact]
        public void A_world_without_adventure_mode_scales_nothing()
        {
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(Psicopompa) != null) return;   // the 3.8 world: see the next test
            var jalato = MobSpawnManager.GetMonsterData(101);
            if (jalato == null) return;   // no world base
            LoadAdventureMode();
            Assert.Equal(0, AdventureMode.EvolutiveCount);

            var fight = new FightInstance(7_100_002, 121373185);
            fight.AddPlayer(Person(1, 200));
            var member = new MobSpawnManager.MobMember { Monster = jalato, GradeIndex = 0, Level = jalato.Grades[0].Level };
            var monster = FightHandler.BuildMonsterFighter(member, -1, 0);
            fight.AddMonster(monster);
            var before = Sheet(monster);

            Assert.Equal(0, AdventureScaling.Apply(fight));
            Assert.Equal(0, AdventureScaling.LevelOf(fight));
            AdventureScaling.OnArrival(fight, monster);
            Assert.Equal(200, AdventureScaling.ScaleMonsters(fight));   // the map's check left out: still no adventure grade
            Assert.Equal(before, Sheet(monster));
        }

        /// <summary>
        /// On the 3.8.2.5 world: the Pozo's adventure room brings its monsters to the strongest
        /// character's level, as the report works them out, rebuilt again when the level goes up or
        /// down, and a wave's newcomer comes at the fight's level. The advanced room and Zuhul's
        /// terrace keep their grades: the first is not evolutive, Zuhul and his ally Joris have no
        /// adventure grade.
        /// </summary>
        [Fact]
        public void The_Source_s_adventure_fights_follow_the_strongest_character()
        {
            if (!SourceWorld()) return;
            Assert.True(AdventureMode.IsAdventureMap(PozoAdventure));
            Assert.False(AdventureMode.IsAdventureMap(PozoAdvanced));
            Assert.True(AdventureMode.IsAdventureMap(Terrace));

            foreach (var (strongest, life, wisdom, xp) in new[] { (1, 250, 71, 6), (50, 580, 129, 20640), (200, 5500, 711, 500000) })
            {
                var fight = new FightInstance(7_100_010 + strongest, PozoAdventure);
                fight.AddPlayer(Person(1, strongest));
                var boss = Built(Psicopompa, 5, -1);
                var ombrame = Built(Sepulcraneo, 5, -2);
                fight.AddMonster(boss);
                fight.AddMonster(ombrame);

                Assert.Equal(strongest, AdventureScaling.Apply(fight));
                Assert.Equal(System.Math.Max(strongest, 30), boss.Level);
                Assert.Equal(life, boss.MaxHP);
                Assert.Equal(life, boss.CurrentHP);
                Assert.Equal(wisdom / 10, boss.Otra(EffectEngine.RetiraPA));   // a tenth of its wisdom
                Assert.Equal(xp, boss.XpReward);
                Assert.Equal(9, boss.MaxAP);
                Assert.Equal(System.Math.Max(strongest, 25), ombrame.Level);
                Assert.Equal(AdventureScaling.Experience(strongest, false), ombrame.XpReward);
                Assert.Equal(Sheet(Rebuilt(Psicopompa, strongest)), Sheet(boss));
                Assert.Equal(Sheet(Rebuilt(Sepulcraneo, strongest)), Sheet(ombrame));

                // A wave's newcomer at the fight's level.
                var newcomer = Built(Sepulcraneo, 5, -3);
                AdventureScaling.OnArrival(fight, newcomer);
                Assert.Equal(Sheet(ombrame), Sheet(newcomer) with { Id = ombrame.Id });
            }

            // Up when a stronger one joins, and down again when that one leaves: rebuilt from the grade.
            var growing = new FightInstance(7_100_020, PozoAdventure);
            growing.AddPlayer(Person(1, 1));
            var psicopompa = Built(Psicopompa, 5, -1);
            growing.AddMonster(psicopompa);
            AdventureScaling.Apply(growing);
            var strong = Person(2, 200);
            growing.AddPlayer(strong);
            Assert.Equal(200, AdventureScaling.Apply(growing));
            Assert.Equal(5500, psicopompa.MaxHP);
            growing.Azul.Remove(strong);
            Assert.Equal(1, AdventureScaling.Apply(growing));
            Assert.Equal(250, psicopompa.MaxHP);
            Assert.Equal(30, psicopompa.Level);

            // The advanced room: grade 1 as it is.
            var advanced = new FightInstance(7_100_021, PozoAdvanced);
            advanced.AddPlayer(Person(1, 1));
            var amargura = Built(Psicopompa, 0, -1);
            advanced.AddMonster(amargura);
            var asItIs = Sheet(amargura);
            Assert.Equal(0, AdventureScaling.Apply(advanced));
            Assert.Equal(asItIs, Sheet(amargura));

            // Zuhul's first quest version with Joris played beside: both as their rows write them.
            var terrace = new FightInstance(7_100_022, Terrace);
            terrace.AddPlayer(Person(1, 200));
            var joris = Built(Joris, 0, -2);
            joris.TeamId = FightInstance.Azules;
            joris.IsPlayedAlly = true;
            joris.DrivenBy = 1;
            terrace.AddPlayer(joris);
            var zuhul = Built(Zuhul, 0, -1);
            terrace.AddMonster(zuhul);
            var (zuhulBefore, jorisBefore) = (Sheet(zuhul), Sheet(joris));
            Assert.Equal(200, AdventureScaling.Apply(terrace));
            Assert.Equal(zuhulBefore, Sheet(zuhul));
            Assert.Equal(jorisBefore, Sheet(joris));
            Assert.Equal(20, zuhul.Level);
        }

        /// <summary>
        /// A dungeon room rebuilt for a join (FightHandler.RegrowMonsters) is rebuilt at the new
        /// strongest level; the advanced room the same join leaves at its grades.
        /// </summary>
        [Fact]
        public void A_join_rebuilds_an_adventure_room_at_the_new_level()
        {
            if (!SourceWorld()) return;
            var room = new MobSpawnManager.MobGroup
            {
                Modular = true,
                Members = new[] { Psicopompa, Sepulcraneo, 8390, 8391, 8392 }.Select(m => Member(m, 5)).ToList(),
            };
            var fight = new FightInstance(7_100_030, PozoAdventure, PozoAdventure);
            fight.SetPlacementCells(Enumerable.Range(200, 8), Enumerable.Range(400, 8));
            fight.AddPlayer(Person(1, 1));

            var (_, added) = FightHandler.RegrowMonsters(fight, room);
            var boss = Assert.Single(added, m => m.MonsterId == Psicopompa);
            Assert.Equal((30, 250), (boss.Level, boss.MaxHP));

            // 500 initiative: above the adventure grades' (190 at most), below theirs at 50 (729).
            var joiner = Person(2, 50);
            joiner.Initiative = 500;
            fight.JoinTeam(joiner, FightInstance.Azules, FightHandler.MaxPeoplePerTeam);
            (_, added) = FightHandler.RegrowMonsters(fight, room);
            boss = Assert.Single(added, m => m.MonsterId == Psicopompa);
            Assert.Equal((50, 580, 20640), (boss.Level, boss.MaxHP, boss.XpReward));
            Assert.All(added, m => Assert.Equal(50, m.Level));
            Assert.True(fight.TurnOrder[0].IsMonster);   // the turn list shown follows the new sheets
        }

        /// <summary>
        /// The turn list follows the scaled initiatives. It is built as each fighter comes in,
        /// before the scaling, and a fight starts with the one it has: a level-200 character with
        /// 1,000 initiative would open against the Pozo's monsters at their adventure grade (190 and
        /// 120), and does not against them at 200 (4,039 each).
        /// </summary>
        [Fact]
        public void The_turn_list_follows_the_scaled_initiatives()
        {
            if (!SourceWorld()) return;
            var fight = new FightInstance(7_100_040, PozoAdventure);
            var hero = Person(1, 200);
            hero.Initiative = 1000;
            fight.AddPlayer(hero);
            fight.AddMonster(Built(Psicopompa, 5, -1));
            fight.AddMonster(Built(Sepulcraneo, 5, -2));
            Assert.Same(hero, fight.TurnOrder[0]);

            AdventureScaling.OnFightCreated(fight);
            Assert.True(fight.TurnOrder[0].IsMonster);

            fight.StartFight();
            Assert.True(fight.TurnOrder[0].IsMonster);
        }

        /// <summary>
        /// The Escondite's boss (8383) has 0 movement points in every grade, its level-220 ones
        /// included: brought to 200 it still does not walk, as formula 3's comment says, while its
        /// life and characteristics scale.
        /// </summary>
        [Fact]
        public void A_boss_that_never_walks_does_not_walk_at_200()
        {
            if (!SourceWorld()) return;
            var boss = Built(8383, 5, -1);
            Assert.Equal((30, 0), (boss.Level, boss.MaxMP));

            Assert.True(AdventureScaling.ScaleFighter(boss, 200));
            Assert.Equal((200, 0, 5500), (boss.Level, boss.MaxMP, boss.MaxHP));
        }

        private static Fighter Person(long id, int level)
            => new() { Id = id, Name = "Retador", Level = level, Breed = 1, MaxHP = 1000, CurrentHP = 1000,
                       MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, TeamId = FightInstance.Azules };

        private static MobSpawnManager.MobMember Member(int monster, int grade)
        {
            var data = MobSpawnManager.GetMonsterData(monster)!;
            return new MobSpawnManager.MobMember { Monster = data, GradeIndex = grade, Level = data.Grades[grade].Level };
        }

        private static Fighter Built(int monster, int grade, long id) => FightHandler.BuildMonsterFighter(Member(monster, grade), id, 0);

        /// <summary>A monster built straight from its adventure grade scaled to that level: what the fight's must equal.</summary>
        private static Fighter Rebuilt(int monster, int strongest)
        {
            var grade = AdventureScaling.ScaleGrade(DatabaseManager.GetMonsterGradeStats(monster, 5)!,
                                                    AdventureScaling.RatiosOf(monster), Dreams.IsBoss(monster), strongest);
            return FightHandler.BuildMonsterFighter(Member(monster, 5), monster == Psicopompa ? -1 : -2, 0, grade);
        }

        private record SheetOf(long Id, int Level, int MaxHP, int CurrentHP, int MaxAP, int MaxMP, int Initiative, int Strength,
                               int Intelligence, int Chance, int Agility, int XpReward, int DodgeAP, int DodgeMP,
                               int RemoveAP, int RemoveMP, int Escape, int Tackle);

        private static SheetOf Sheet(Fighter f)
            => new(f.Id, f.Level, f.MaxHP, f.CurrentHP, f.MaxAP, f.MaxMP, f.Initiative, f.Strength, f.Intelligence, f.Chance,
                   f.Agility, f.XpReward, f.Otra(EffectEngine.EsquivaPA), f.Otra(EffectEngine.EsquivaPM),
                   f.Otra(EffectEngine.RetiraPA), f.Otra(EffectEngine.RetiraPM),
                   f.Otra(Jondo.Unity.World.Fights.Tackle.EscapeCharacteristic), f.Otra(Jondo.Unity.World.Fights.Tackle.TackleCharacteristic));

        /// <summary>The 3.8.2.5 world, its maps and its adventure subareas loaded; false on a world without La Source.</summary>
        private static bool SourceWorld()
        {
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(Psicopompa) == null) return false;   // a 3.6 world: La Source is not in it
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            LoadAdventureMode();
            return true;
        }

        private static void LoadAdventureMode()
        {
            using var world = new SqliteConnection(DatabaseManager.WorldConnectionString);
            world.Open();
            AdventureMode.Load(world);
        }
    }
}
