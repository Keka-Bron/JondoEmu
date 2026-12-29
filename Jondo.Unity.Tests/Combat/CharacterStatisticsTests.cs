using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;
using Xunit;
using Stats = Jondo.Unity.Server.Managers.CharacterStatistics;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>The lifetime statistics of a character: what a fight, a blow and a visit leave in them.</summary>
    [Collection("MapManager")]
    public sealed class CharacterStatisticsTests : IDisposable
    {
        private const long Hero = 1_900_417, Stranger = 1_900_418;
        private const int Lacerating = 6773, Prey = 494;

        public CharacterStatisticsTests()
        {
            Clean();
            Run("INSERT INTO Characters (Id, AccountId, Name, Breed, Sex) VALUES ($c, 1900417, 'StatisticsHero', 8, 0);");
        }

        public void Dispose() => Clean();

        private static void Clean()
        {
            Stats.Of(Hero);   // makes the table
            Run("DELETE FROM CharacterStatistics WHERE CharacterId = $c; DELETE FROM Characters WHERE Id = $c;");
        }

        private static void Run(string sql)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$c", Hero);
            command.ExecuteNonQuery();
        }

        private static (FightInstance Fight, Fighter Me, Fighter Foe) Fight(FightRules? rules = null)
        {
            var me = new Fighter
            {
                Id = Hero, Name = "StatisticsHero", CellId = 300, Level = 200, MaxHP = 3000, CurrentHP = 3000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            var foe = new Fighter
            {
                Id = -1, Name = "Foe", IsMonster = true, MonsterId = Prey, Level = 50, MaxHP = 9000, CurrentHP = 9000,
                MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3,
            };
            var fight = new FightInstance(1, 1) { Reglas = rules ?? FightRules.ContraMonstruos };
            fight.AddPlayer(me);
            fight.AddMonster(foe);
            me.CellId = 300;
            foe.CellId = Enumerable.Range(0, 560).First(c => MapGeometry.Distance(300, c) == 1);
            fight.StartFight();
            return (fight, me, foe);
        }

        private static long Figure(string kind, long key = 0) => Stats.Of(Hero).GetValueOrDefault((kind, key));

        private static void Ends(Stats.FightOutcome outcome, FightRules? rules = null)
        {
            var (fight, me, _) = Fight(rules);
            FightHandler.RecordLifetimeStatistics(fight, me, outcome);
        }

        [Fact]
        public void Fights_are_counted_by_kind_and_the_best_run_of_wins_is_kept()
        {
            Ends(Stats.FightOutcome.Won);
            Ends(Stats.FightOutcome.Won, FightRules.Koliseo);
            Ends(Stats.FightOutcome.Lost, FightRules.Desafio);   // a duel leaves the run alone
            Assert.Equal(2, Figure(Stats.Streak));
            Ends(Stats.FightOutcome.Abandoned);
            Ends(Stats.FightOutcome.Won);

            Assert.Equal(2, Figure(Stats.Wins, (long)Stats.FightKind.Monsters));
            Assert.Equal(1, Figure(Stats.Wins, (long)Stats.FightKind.Koliseo));
            Assert.Equal(1, Figure(Stats.Losses, (long)Stats.FightKind.Duel));
            Assert.Equal(1, Figure(Stats.Abandons, (long)Stats.FightKind.Monsters));
            Assert.Equal(1, Figure(Stats.Streak));
            Assert.Equal(2, Figure(Stats.BestStreak));
        }

        [Fact]
        public void Who_gave_up_does_not_also_win_with_the_others()
        {
            var (fight, me, _) = Fight();
            FightHandler.RecordLifetimeStatistics(fight, me, Stats.FightOutcome.Abandoned);
            FightHandler.RecordLifetimeStatistics(fight, me, Stats.FightOutcome.Won);
            Assert.Equal(1, Figure(Stats.Abandons, (long)Stats.FightKind.Monsters));
            Assert.Equal(0, Figure(Stats.Wins, (long)Stats.FightKind.Monsters));
        }

        [Fact]
        public void Training_dummies_and_unknown_characters_leave_nothing()
        {
            Ends(Stats.FightOutcome.Won, FightRules.Entrenamiento);
            Assert.Empty(Stats.Of(Hero));
            Stats.Add(Stranger, Stats.Wins, key: 1);
            Assert.Empty(Stats.Of(Stranger));
        }

        [Fact]
        public async Task The_biggest_blow_of_a_spell_and_of_a_weapon_are_kept_apart()
        {
            var (fight, me, foe) = Fight();
            var row = SpellEffects.De(Lacerating, 1).First(e => e.EffectId == 97);

            async Task<int> Strike(int spell, int roll)
            {
                int before = foe.CurrentHP;
                await FightHandler.UnGolpeAsync(null, fight, me, spell, row, 4, foe, roll, 0, false);
                return before - foe.CurrentHP;
            }

            int big = await Strike(Lacerating, 95), small = await Strike(Lacerating, 20), blow = await Strike(0, 60);
            Assert.True(big > small && small > 0 && blow > 0);

            // An inner spell of a cast is put down to the one the player cast.
            const int Cast = 12737;
            fight.CastLanded = new FightInstance.CastSnapshot(me.Id, Cast, new Dictionary<long, int>());
            int inner = await Strike(Lacerating, 200);
            fight.CastLanded = null;

            FightHandler.RecordLifetimeStatistics(fight, me, Stats.FightOutcome.Won);
            Assert.Equal(big, Figure(Stats.SpellHit, Lacerating));
            Assert.Equal(inner, Figure(Stats.SpellHit, Cast));
            Assert.Equal(blow, Figure(Stats.WeaponHit));   // no weapon in hand
            Assert.Equal(big + small + blow + inner, Figure(Stats.DamageDealt));

            // A smaller blow in another fight does not take the record down.
            (fight, me, foe) = Fight();
            await Strike(Lacerating, 20);
            FightHandler.RecordLifetimeStatistics(fight, me, Stats.FightOutcome.Won);
            Assert.Equal(big, Figure(Stats.SpellHit, Lacerating));
        }

        [Fact]
        public async Task A_knock_out_is_put_down_to_the_monster_that_did_it()
        {
            var (fight, me, foe) = Fight();
            me.CurrentHP = 1;
            var row = SpellEffects.De(Lacerating, 1).First(e => e.EffectId == 97);
            await FightHandler.UnGolpeAsync(null, fight, foe, Lacerating, row, 4, me, 95, 0, false);
            Assert.False(me.IsAlive);

            FightHandler.RecordLifetimeStatistics(fight, me, Stats.FightOutcome.Lost);
            Assert.Equal(1, Figure(Stats.KnockOuts));
            Assert.Equal(1, Figure(Stats.KnockedOutBy, Prey));
        }

        [Fact]
        public void Time_and_maps_are_written_without_losing_the_fractions()
        {
            var real = PlayTime.Now;
            var session = Guid.NewGuid();
            long now = 1_000_000;
            try
            {
                PlayTime.Now = () => now;
                PlayTime.Entered(session, Hero);
                PlayTime.OnMap(session, 10);   // where he came in
                PlayTime.OnMap(session, 11);
                PlayTime.OnMap(session, 11);
                now += 1_500;
                PlayTime.WriteNow(session);
                now += 1_500;
                PlayTime.Left(session);
                PlayTime.Left(session);
            }
            finally { PlayTime.Now = real; }
            Assert.Equal(3, Figure(Stats.SecondsPlayed));
            Assert.Equal(1, Figure(Stats.MapsEntered));
        }

        [Theory]
        [InlineData("fr", ".statistiques")]
        [InlineData("en", ".statistics")]
        [InlineData("es", ".estadisticas")]
        public void The_command_is_everybody_s_and_names_the_spell_and_the_weapon(string language, string command)
        {
            Assert.Equal(Roles.Jugador, CommandHandler.RequiredRole(command));
            Assert.Contains(command, CommandHandler.CommandGroups(language).SelectMany(g => g.Commands));

            var figures = new Dictionary<(string, long), long>
            {
                [(Stats.Wins, 1)] = 3, [(Stats.Losses, 1)] = 1, [(Stats.SpellHit, Lacerating)] = 1234,
                [(Stats.SpellHit, 12737)] = 12, [(Stats.WeaponHit, 44)] = 987, [(Stats.SecondsPlayed, 0)] = 7_260,
            };
            var counters = new Dictionary<(string, long), long> { [("EM", Prey)] = 7, [("Xc", 0)] = 5 };
            string text = CommandHandler.StatisticsText(language, "Hero", figures, counters);
            Assert.Contains("75", text);
            Assert.Contains("2 h 01 min", text);
            Assert.Contains($"1 234 ({Stats.SpellName(Lacerating)})", text);
            Assert.Contains($"987 ({Stats.ItemName(44)})", text);
            Assert.DoesNotContain("#", text);   // every id found its name
            Assert.Contains(Stats.SpellName(12737), CommandHandler.RecordsText(language, figures));
        }
    }
}
