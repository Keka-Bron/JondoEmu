using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Effect 2877, FightInvalidateChallenge: the challenge in the row's value fails, if the fight
    /// has it fixed and it still stands. Every row of the loaded data is resolved once, and the
    /// challenges that already have a rule of their own keep it.
    /// </summary>
    [Collection("Challenges table")]   // Challenges.Initialize reloads a static table
    public class ChallengeInvalidationTests
    {
        private static bool Available => File.Exists(Paths.Resolve("retos_3.6.10.10.json"));

        private static readonly object _once = new object();
        private static bool _loaded;

        private static void Load()
        {
            lock (_once)
            {
                if (_loaded) return;
                Challenges.Initialize();
                Challenges.OnlyOffer(ChallengeWatcher.Watched);
                _loaded = true;
            }
        }

        private static Fighter Fighter(long id, int team, int cell, int monster = 0) => new()
        {
            Id = id, TeamId = team, CellId = cell, MaxHP = 5000, CurrentHP = 5000, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 3, CurrentMP = 3, Name = monster > 0 ? "Bicho" : "Uno",
            IsMonster = monster > 0, MonsterId = monster,
        };

        private static (FightInstance Fight, Fighter Boss, Fighter Player) Fight(long id)
        {
            var fight = new FightInstance(id, 1);
            var boss = Fighter(-1, 1, 300, 1);
            var player = Fighter(id + 1, 0, 400);
            fight.AddMonster(boss);
            fight.AddPlayer(player);
            return (fight, boss, player);
        }

        private static SpellEffect Invalidates(int challenge, string mask = "a,A", int duration = 0) => new()
        {
            EffectId = EffectSupport.InvalidateChallenge, EffectUid = 900877, Value = challenge,
            TargetMask = mask, Duration = duration,
        };

        private static List<Outcome> Resolve(FightInstance fight, Fighter caster, Fighter target, SpellEffect row,
                                             int spell = 18863, int grade = 5)
            => EffectEngine.ResolveEffects(fight, caster, spell, grade, target, EffectEngine.AlLanzar, fight.RoundNumber,
                                           new[] { row }, aimedCell: target.CellId);

        [Fact]
        public void A_2877_row_fails_the_challenge_in_its_value_and_leaves_no_row()
        {
            var (fight, boss, player) = Fight(8_960_877_000);

            // 17032 grade 9 and 17613 grade 2 carry a duration of 1: no less an event.
            foreach (int duration in new[] { 0, 1 })
            {
                var failed = Assert.Single(Resolve(fight, boss, player, Invalidates(526, duration: duration)));
                Assert.Equal(526, failed.InvalidatesChallenge);
                Assert.Null(failed.Buff);
            }
            Assert.DoesNotContain(player.Buffs.Puestos, row => row.EffectId == EffectSupport.InvalidateChallenge);
            Assert.DoesNotContain(boss.Buffs.Puestos, row => row.EffectId == EffectSupport.InvalidateChallenge);

            // A row naming nothing fails nothing.
            Assert.Empty(Resolve(fight, boss, player, Invalidates(0)));
        }

        [Fact]
        public void The_casters_conditions_in_the_mask_decide()
        {
            // Zuhul's 33698 fails 2165 "a,A,*e7407,...,*e7412": only while he holds none of his upgrades.
            var (fight, boss, player) = Fight(8_960_877_010);
            var row = Invalidates(2165, "a,A,*e7407,*e7408,*e7409,*e7410,*e7411,*e7412");

            Assert.Equal(2165, Assert.Single(Resolve(fight, boss, player, row, 33698, 1)).InvalidatesChallenge);
            boss.Buffs.PonerEstado(7409);
            Assert.Empty(Resolve(fight, boss, player, row, 33698, 1));
        }

        [Fact]
        public async Task A_script_breaks_a_fixed_challenge_once_and_no_other()
        {
            if (Available) Load();
            var (fight, _, player) = Fight(8_960_877_020);
            fight.ChallengesFixed.Add((526, 0));
            await using var client = await ClientPipe.OpenAsync(player.Id, player.Id, fight.MapId, player.Name);
            try
            {
                using (SessionContext.Push(client.Session))
                {
                    await ChallengeWatcher.FailAsync(client.ToClient, fight, 527, "not this fight's");
                    await ChallengeWatcher.FailAsync(client.ToClient, fight, 526, "the script fails it");
                    await ChallengeWatcher.FailAsync(client.ToClient, fight, 526, "and fails it again");
                }

                var verdict = await client.NextEvent<ChallengeResultEvent>();
                Assert.Equal((526, false), (verdict.ChallengeId, verdict.Success));
                await client.NextEvent<TextInformationEvent>();
                await client.Quiet();
                Assert.Contains(526, fight.ChallengesBroken);
                Assert.DoesNotContain(527, fight.ChallengesBroken);
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Fact]
        public async Task A_challenge_with_a_rule_of_its_own_is_left_to_it()
        {
            if (!Available) return;
            Load();

            // Domakuroptimización: "ningún enemigo debe ser eliminado antes del inicio del turno 6".
            // The yokianzhis' 18867 fails it on any death of its bearer; the rule stops at round 6.
            Assert.Equal(Challenges.BossRule.NoEnemyKilledBeforeRound6, Challenges.Get(525)!.Rule);
            var (fight, _, player) = Fight(8_960_877_030);
            fight.ChallengesFixed.Add((525, 0));
            await using var client = await ClientPipe.OpenAsync(player.Id, player.Id, fight.MapId, player.Name);
            try
            {
                using (SessionContext.Push(client.Session))
                    await ChallengeWatcher.FailAsync(client.ToClient, fight, 525, "a yokianzhi falls in round 7");
                await client.Quiet();
                Assert.DoesNotContain(525, fight.ChallengesBroken);
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Fact]
        public async Task A_2877_cast_in_a_fight_breaks_its_challenge()
        {
            if (Available) Load();
            var (fight, boss, player) = Fight(8_960_877_040);
            fight.ChallengesFixed.Add((526, 0));
            await using var client = await ClientPipe.OpenAsync(player.Id, player.Id, fight.MapId, player.Name);
            try
            {
                using (SessionContext.Push(client.Session))
                    await FightHandler.AplicarEfectosAsync(client.ToClient, fight, boss, 18863, 5, player,
                                                           EffectEngine.AlLanzar, player.CellId,
                                                           tirada: new[] { Invalidates(526) });
                Assert.Contains(526, fight.ChallengesBroken);
                Assert.DoesNotContain(player.Buffs.Puestos, row => row.EffectId == EffectSupport.InvalidateChallenge);
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        /// <summary>The ones no script may break: the yokianzhis' round-6 pair, and the ones a rule judges word for word.</summary>
        [Theory]
        [InlineData(485)]   // Combate cercano: the Firefux's 17127 fails it when it takes ranged damage (DR|XDR)
        [InlineData(525)]   // Domakuroptimización: 18867 on any death; the rule before round 6 alone
        [InlineData(528)]   // Dorigamisericordia: the same
        [InlineData(1014)]  // De trankileo: the Soplido del Trankitronko's 25972 on whom it reaches
        [InlineData(1034)]  // Guerrilla
        [InlineData(1048)]  // Tofubia
        [InlineData(1057)]  // La luz nunca se hizo: the Farol's 25998, once its bearer is in state 4278
        public void A_ruled_challenge_with_a_script_keeps_its_rule(int id)
        {
            if (!Available) return;
            Load();
            var reto = Challenges.Get(id)!;
            Assert.NotEqual(Challenges.BossRule.None, reto.Rule);
            Assert.True(reto.Judged);
        }

        /// <summary>
        /// Every 2877 row of the loaded data, resolved once from a monster on a player: it names a
        /// challenge of the table -- but for Zuhul's six, which 3.8.2.5's table lacks --, fails
        /// that one alone, on whom its zone and mask reach, and leaves no row on anybody. Before,
        /// each went to the panel as an effect "not known how to apply yet".
        /// </summary>
        [Fact]
        public void Every_2877_row_of_the_data_fails_the_challenge_it_names()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            if (Available) Load();

            var grades = new List<(int Spell, int Grade)>();
            using (var db = new SqliteConnection($"Data Source={Paths.WorldDb};Mode=ReadOnly"))
            {
                db.Open();
                using var query = db.CreateCommand();
                query.CommandText = "SELECT SpellId, Grade FROM SpellLevels WHERE EffectsJson LIKE '%\"effectId\":2877%' " +
                                    "OR CriticalEffectsJson LIKE '%\"effectId\":2877%'";
                using var reader = query.ExecuteReader();
                while (reader.Read()) grades.Add((reader.GetInt32(0), reader.GetInt32(1)));
            }
            if (grades.Count == 0) return;

            var notInTheTable = new SortedSet<int>();
            int rows = 0;
            foreach (var (spell, grade) in grades)
            {
                foreach (var row in SpellEffects.De(spell, grade).Concat(SpellEffects.Criticos(spell, grade))
                                                .Where(row => row.EffectId == EffectSupport.InvalidateChallenge))
                {
                    rows++;
                    Assert.True(row.Value > 0, $"{spell}-{grade} names no challenge");
                    if (Available && Challenges.Get(row.Value) == null) notInTheTable.Add(row.Value);

                    var (fight, boss, player) = Fight(8_960_877_100);
                    var outcomes = EffectEngine.ResolveEffects(fight, boss, spell, grade, player, EffectEngine.AlLanzar, 1,
                                                               new[] { row }, aimedCell: player.CellId);
                    Assert.All(outcomes, outcome =>
                    {
                        Assert.Equal(row.Value, outcome.InvalidatesChallenge);
                        Assert.Null(outcome.Buff);
                    });
                    // Sides and the caster alone: "O" (who set it off) has nobody in a cast of its own.
                    bool plain = row.TargetMask.Split(',').All(letter => letter is "a" or "A" or "C" || letter.StartsWith('*'));
                    if (plain && EffectEngine.CasterQualifies(boss, row.TargetMask))
                        Assert.True(outcomes.Count > 0, $"{spell}-{grade} ({row.TargetMask}) reaches nobody");
                    Assert.DoesNotContain(fight.Rojo.Concat(fight.Azul).SelectMany(f => f.Buffs.Puestos),
                                          buff => buff.EffectId == EffectSupport.InvalidateChallenge);
                }
            }
            Assert.True(rows >= grades.Count, $"{rows} rows read for {grades.Count} grades");
            // Zuhul's: client 3.8.2.5's table has no 2152 nor 2160-2166.
            Assert.Subset(new SortedSet<int> { 2152, 2161, 2162, 2163, 2164, 2165 }, notInTheTable);
        }
    }
}
