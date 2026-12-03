using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Jondo.Unity.World.Combat;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The quest Krobes (Ventre de la Baleine) are invulnerable and fall by themselves: their
    /// behaviour spell arms a 141 on themselves with a delay of 5, and a condition broken at the
    /// wrong time casts the behaviour again (406 of it, then 792 of it), which takes the waiting 141
    /// off and arms a new one. All of it is in the data; these tests hold the engine to it.
    /// <list type="bullet">
    /// <item>5969 (15224): at its turn start 15228 gives it state 215 for each player in melee
    /// (1160 4944 on 'L,*F5969', cross 1), and 15225 casts the behaviour again on 'c,*e215'. A
    /// player who is not beside it when its turn starts resets the count.</item>
    /// <item>5970 (15226): no reset in the data. The range branch for it (15227 on 'L,*F5970',
    /// circle 5) sits in 15228, which only 5969's behaviour casts; INFERRED a data gap, so it
    /// falls after the delay wherever the player stands.</item>
    /// <item>5971 (15229): 1160 15230 under 'M|MPA|EON8' casts the behaviour again when it is
    /// moved, loses MP or is put in state 8.</item>
    /// </list>
    /// The Malamibe is left out: state 214 is put on the Krobe by hand, which is what her
    /// behaviour gives her allies, so 15223 does not summon one.
    /// </summary>
    [Collection("MapManager")]
    public class KrobeSelfKillTests
    {
        private const int InMelee = 5969, KeptAway = 5970, LeftUnmoved = 5971;
        private const int InMeleeBehaviour = 15224, KeptAwayBehaviour = 15226, LeftUnmovedBehaviour = 15229;
        private const int LinkedToTheMalamibe = 214;
        private const int PlayerInMelee = 215;
        private const int KrobeCell = 300;
        private const int FarCell = KrobeCell - 14 * 10;

        /// <summary>Behaviour cast in round 1, delay 5: the 141 fires at the Krobe's turn in round 6.</summary>
        private const int FallsUntouched = 6;

        private static bool NoSpellData(int behaviour)
            => !SpellEffects.De(behaviour, 1).Any(row => row.EffectId == EffectSupport.Kill);

        private static int MeleeCell => MapGeometry.GetNeighbors(KrobeCell).First(MapGeometry.IsValid);

        private static async Task<(FightInstance fight, Fighter player, Fighter krobe)> StartAsync(int monster, int behaviour, int playerCell)
        {
            var player = new Fighter
            {
                Id = 9_970_801, Name = "P", TeamId = 0, Level = 200, MaxHP = 50000, CurrentHP = 50000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8, Initiative = 5000,
            };
            var krobe = new Fighter
            {
                Id = -1, Name = "Krobe", IsMonster = true, TeamId = 1, Level = 200, MaxHP = 4000, CurrentHP = 4000,
                MaxAP = 10, CurrentAP = 10, MaxMP = 3, CurrentMP = 3, MonsterId = monster, Initiative = 1000,
            };
            var fight = new FightInstance(1, 1);
            fight.AddPlayer(player);
            fight.AddMonster(krobe);
            fight.StartFight();
            krobe.CellId = KrobeCell;
            player.CellId = playerCell;
            krobe.Buffs.PonerEstado(LinkedToTheMalamibe);
            krobe.Conducta = (behaviour, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, krobe);
            fight.CloseTheStart();
            return (fight, player, krobe);
        }

        /// <summary>One fighter's turn as ConfirmAsync and PassTurnAsync run it, without a client.</summary>
        private static async Task TurnAsync(FightInstance fight)
        {
            var who = fight.CurrentFighter;
            await FightHandler.ApplyDuePendingAsync(null, fight);
            FightHandler.TurnStartSweep(fight, who);
            await FightHandler.DispararAsync(null, fight, who, EffectEngine.AlEmpezarElTurno);
            await FightHandler.DispararAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
            fight.CloseTheTurn();
            fight.NextTurn();
        }

        /// <summary>
        /// Plays turns until the Krobe falls or <paramref name="lastRound"/> is over; the player's
        /// turns go through <paramref name="playerTurn"/> first (round number in). The round it fell
        /// in, or -1.
        /// </summary>
        private static async Task<int> RoundItFallsAsync(FightInstance fight, Fighter player, Fighter krobe,
                                                         int lastRound = 14, Func<int, Task> playerTurn = null)
        {
            for (int i = 0; i < 4 * lastRound && fight.RoundNumber <= lastRound; i++)
            {
                int round = fight.RoundNumber;
                if (fight.CurrentFighter == player && playerTurn != null) await playerTurn(round);
                await TurnAsync(fight);
                if (!krobe.IsAlive) return round;
            }
            return -1;
        }

        [Fact]
        public async Task The_melee_Krobe_falls_after_its_delay_with_a_player_beside_it()
        {
            if (NoSpellData(InMeleeBehaviour)) return;
            var (fight, player, krobe) = await StartAsync(InMelee, InMeleeBehaviour, MeleeCell);

            Assert.Equal(FallsUntouched, await RoundItFallsAsync(fight, player, krobe));
        }

        [Fact]
        public async Task The_melee_Krobe_starts_over_at_each_turn_start_with_nobody_beside_it()
        {
            if (NoSpellData(InMeleeBehaviour)) return;
            var (fight, player, krobe) = await StartAsync(InMelee, InMeleeBehaviour, FarCell);

            // Away for rounds 1 to 3: the Krobe's turn in round 3 is the last reset, 3 + 5 = 8.
            Task Play(int round)
            {
                player.CellId = round <= 3 ? FarCell : MeleeCell;
                return Task.CompletedTask;
            }

            Assert.Equal(8, await RoundItFallsAsync(fight, player, krobe, playerTurn: Play));
        }

        [Fact]
        public async Task The_melee_Krobe_never_falls_to_a_player_who_steps_away_before_its_turn()
        {
            if (NoSpellData(InMeleeBehaviour)) return;
            var (fight, player, krobe) = await StartAsync(InMelee, InMeleeBehaviour, MeleeCell);

            // The player hits it from beside it, then leaves (a portal, a step back) before its turn.
            Task Play(int round)
            {
                player.CellId = FarCell;
                return Task.CompletedTask;
            }

            Assert.Equal(-1, await RoundItFallsAsync(fight, player, krobe, playerTurn: Play));
            Assert.True(krobe.Buffs.Puestos.Any(b => b.Pendiente && b.EffectId == EffectSupport.Kill && b.EmpiezaEnRonda > fight.RoundNumber));
        }

        [Fact]
        public async Task A_player_beside_the_melee_Krobe_puts_it_in_state_215_at_its_turn_start()
        {
            if (NoSpellData(InMeleeBehaviour)) return;
            var (fight, player, krobe) = await StartAsync(InMelee, InMeleeBehaviour, MeleeCell);

            await TurnAsync(fight);                                  // the player's
            Assert.Same(krobe, fight.CurrentFighter);
            await FightHandler.ApplyDuePendingAsync(null, fight);
            FightHandler.TurnStartSweep(fight, krobe);
            await FightHandler.DispararAsync(null, fight, krobe, EffectEngine.AlEmpezarElTurno);
            Assert.True(krobe.Buffs.TieneEstado(PlayerInMelee));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task The_kept_away_Krobe_falls_after_its_delay_wherever_the_player_stands(bool beside)
        {
            if (NoSpellData(KeptAwayBehaviour)) return;
            var (fight, player, krobe) = await StartAsync(KeptAway, KeptAwayBehaviour, beside ? MeleeCell : FarCell);

            Assert.Equal(FallsUntouched, await RoundItFallsAsync(fight, player, krobe));
        }

        [Fact]
        public async Task The_unmoved_Krobe_falls_after_its_delay_when_left_alone()
        {
            if (NoSpellData(LeftUnmovedBehaviour)) return;
            var (fight, player, krobe) = await StartAsync(LeftUnmoved, LeftUnmovedBehaviour, MeleeCell);

            Assert.Equal(FallsUntouched, await RoundItFallsAsync(fight, player, krobe));
        }

        [Theory]
        [InlineData(3, true)]    // pushed in round 3: 3 + 5 = 8
        [InlineData(4, false)]   // one MP taken in round 4: 4 + 5 = 9
        public async Task Moving_the_unmoved_Krobe_or_taking_its_MP_starts_it_over(int round, bool push)
        {
            if (NoSpellData(LeftUnmovedBehaviour)) return;
            var (fight, player, krobe) = await StartAsync(LeftUnmoved, LeftUnmovedBehaviour, MeleeCell);

            async Task Play(int now)
            {
                if (now != round) return;
                player.CellId = MeleeCell;
                krobe.CellId = KrobeCell;
                var row = push
                    ? new SpellEffect { EffectId = 5, DiceNum = 2, TargetMask = "a,A", Triggers = "I" }
                    : new SpellEffect { EffectId = 169, DiceNum = 1, TargetMask = "a,A", Triggers = "I" };
                await FightHandler.AplicarEfectosAsync(null, fight, player, 1, 1, krobe, EffectEngine.AlLanzar,
                                                       krobe.CellId, tirada: new[] { row });
                if (push) Assert.NotEqual(KrobeCell, krobe.CellId);
            }

            Assert.Equal(round + 5, await RoundItFallsAsync(fight, player, krobe, playerTurn: Play));
        }
    }
}
