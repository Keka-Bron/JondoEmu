using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Pathogerm (3829, Frigost) behaves by 4959: state 56 (invulnerable), a reaction to each element
    /// of blow that gives it the state 479-482 of that element (4957, which also gives 215 once all
    /// four are held), and a "792 under TB" that casts 4956 at the start of its turn. 4956 is the
    /// check: with 215 it takes 4959's rows off (406) and so state 56 with them. The four element
    /// states are a round long, cast by the Pathogerm itself, so they must still stand when its own
    /// turn starts and the hook looks.
    /// </summary>
    [Collection("MapManager")]
    public class PathogermTurnStartTests
    {
        private const int Pathogerm = 3829, Behaviour = 4959, Check = 4956, React = 4957;
        private const int Invulnerable = 56, AllFour = 215, Kill = 141;

        private static Fighter Monster(long id, int cell) =>
            FightHandler.BuildMonsterFighter(new MobSpawnManager.MobMember
            { Monster = MobSpawnManager.GetMonsterData(Pathogerm), GradeIndex = 0 }, id, cell);

        private static async Task<(FightInstance Fight, Fighter Player, Fighter Boss)> StartAsync(bool bossFirst)
        {
            if (SpellEffects.De(Check, 1).Count == 0) return default;   // no spell data
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(Pathogerm) == null) return default;

            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = 250, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
                Initiative = bossFirst ? 10 : 5000,
            };
            var boss = Monster(-1, 251);
            boss.Initiative = bossFirst ? 5000 : 10;
            var fight = new FightInstance(990_003_829, 191105026);
            fight.AddPlayer(player);
            fight.AddMonster(boss);
            fight.StartFight();
            // Linked to its Malamoeba (214) as the real one is, so 4934 does not summon another.
            boss.Buffs.PonerEstado(214);
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            fight.CloseTheStart();
            return (fight, player, boss);
        }

        private static async Task HitWithAllFourAsync(FightInstance fight, Fighter boss)
        {
            // The four reactions each element of blow sets off (4957 grades 2 to 5).
            for (int grade = 2; grade <= 5; grade++)
                await FightHandler.AplicarEfectosAsync(null, fight, boss, React, grade, boss, EffectEngine.AlLanzar, boss.CellId);
        }

        /// <summary>The part of FightHandler's turn start these hooks go through.</summary>
        private static async Task StartTurnAsync(FightInstance fight)
        {
            var who = fight.CurrentFighter;
            await FightHandler.ApplyDuePendingAsync(null, fight);
            FightHandler.TurnStartSweep(fight, who);
            who.StartTurn(fight.RoundNumber);
            await FightHandler.DispararAsync(null, fight, who, EffectEngine.AlEmpezarElTurno);
        }

        private static async Task EndTurnAsync(FightInstance fight)
        {
            await FightHandler.DispararAsync(null, fight, fight.CurrentFighter, EffectEngine.AlAcabarElTurno);
            fight.CloseTheTurn();
            fight.NextTurn();
        }

        private static int KillRow(Fighter boss)
            => boss.Buffs.Puestos.Where(b => b.EffectId == Kill && b.HechizoOrigen == Behaviour).Select(b => b.Numero).DefaultIfEmpty(0).Max();

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Without_all_four_elements_the_check_casts_the_behaviour_again_at_his_turn(bool bossFirst)
        {
            var (fight, player, boss) = await StartAsync(bossFirst);
            if (fight == null) return;
            int before = KillRow(boss);
            Assert.True(before > 0);
            while (fight.CurrentFighter != boss) { await StartTurnAsync(fight); await EndTurnAsync(fight); }
            await StartTurnAsync(fight);
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));
            Assert.True(KillRow(boss) > before, "4956 did not cast the behaviour again: the waiting 141 was not re-armed");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Hit_by_all_four_elements_in_his_round_the_check_leaves_the_waiting_141_alone(bool bossFirst)
        {
            var (fight, player, boss) = await StartAsync(bossFirst);
            if (fight == null) return;
            // Round 1 up to the player's turn, where he lands the four blows.
            while (fight.CurrentFighter != player) { await StartTurnAsync(fight); await EndTurnAsync(fight); }
            await StartTurnAsync(fight);
            await HitWithAllFourAsync(fight, boss);
            Assert.True(boss.Buffs.TieneEstado(AllFour));
            int before = KillRow(boss);
            await EndTurnAsync(fight);
            if (bossFirst) { while (fight.CurrentFighter != boss) { await StartTurnAsync(fight); await EndTurnAsync(fight); } }
            await StartTurnAsync(fight);
            Assert.Same(boss, fight.CurrentFighter);
            Assert.True(boss.Buffs.TieneEstado(AllFour), "the four-element mark was swept before the check could read it");
            Assert.Equal(before, KillRow(boss));
        }

        [Fact]
        public async Task Hit_by_all_four_elements_every_round_the_waiting_141_is_never_reset_and_he_falls()
        {
            var (fight, player, boss) = await StartAsync(bossFirst: false);
            if (fight == null) return;
            int armed = KillRow(boss);
            int fell = -1;
            for (int i = 0; i < 60 && fight.RoundNumber <= 8; i++)
            {
                var who = fight.CurrentFighter;
                int round = fight.RoundNumber;
                await StartTurnAsync(fight);
                if (who == player) await HitWithAllFourAsync(fight, boss);
                else if (who == boss && boss.IsAlive) Assert.Equal(armed, KillRow(boss));
                await FightHandler.PendingDeathsAsync(null, fight);
                if (!boss.IsAlive) { fell = round; break; }
                await EndTurnAsync(fight);
            }
            Assert.Equal(6, fell);
        }
    }
}
