using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Tower of Bethel's Aquazomb (9450), every monster's behaviour there: «à partir du tour 2,
    /// chaque personnage doit finir son tour à 6PO ou moins d'un monstre (les invocations ne
    /// comptent pas). Si aucun monstre est à 6PO ou moins à la fin du tour de votre personnage, tous
    /// les monstres gagnent 2PM et 1PO pour 1 tour», plus each family's own penalty (Dofus pour les
    /// noobs). In the data: 9450 hooks "792 9451-1 under TE, delay 1, on L" on every enemy player;
    /// at his turn end the player casts 9451 grade 1 (state 278 on himself, then "2792 9451-2 on
    /// M,e279, value 1": the nearest monster not under 279 casts the 6-cell check back); within 6
    /// he casts grade 3 (278 off), from 7 on grade 4 (278 off, +2 MP and +1 range to every monster,
    /// and grade 6, the per-family rows on "C,F&lt;family&gt;,e279").
    /// </summary>
    [Collection("MapManager")]
    public class BethelAquazombTests
    {
        private const int Aquazomb = 9450, AquazombCheck = 9451;
        private const int Mp = 23, Range = 19, MpDodge = 28;
        private const int Unshakeable = 157, OutOfTheCount = 279, Checking = 278;
        private const int Zombruto = 5111, Mortisparo = 5114;
        private const int PlayerCell = 300, NearCell = 302, FarCell = 500;

        private static Fighter Player() => new()
        {
            Id = 9_970_901, Name = "P", CellId = PlayerCell, Level = 200, MaxHP = 5000, CurrentHP = 5000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
        };

        private static Fighter Monster(long id, int monsterId, int cell) => new()
        {
            Id = id, Name = "M", IsMonster = true, CellId = cell, Level = 200, MaxHP = 6000, CurrentHP = 6000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 5, CurrentMP = 5, MonsterId = monsterId,
        };

        private static bool NoData()
            => SpellEffects.De(Aquazomb, 1).Count == 0 || SpellEffects.De(AquazombCheck, 6).Count == 0;

        /// <summary>
        /// A fight with the player first in the turn order and two monsters -- a Zombruto then a
        /// Mortisparo, in the fight's order -- each casting its behaviour as the fight starts.
        /// </summary>
        private static async Task<(FightInstance Fight, Fighter Player, Fighter First, Fighter Second)> Start(
            int firstCell, int secondCell)
        {
            var player = Player();
            var first = Monster(-1, Zombruto, firstCell);
            var second = Monster(-2, Mortisparo, secondCell);
            var fight = new FightInstance(Zombruto, 990_009_450);
            fight.AddPlayer(player);
            fight.AddMonster(first);
            fight.AddMonster(second);
            player.CellId = PlayerCell; first.CellId = firstCell; second.CellId = secondCell;
            fight.StartFight();
            foreach (var monster in new[] { first, second })
            {
                monster.Conducta = (Aquazomb, 1);
                await FightHandler.LanzarLaConductaAsync(null, fight, monster);
            }
            Assert.Equal(player, fight.CurrentFighter);
            return (fight, player, first, second);
        }

        /// <summary>The player's turn end in the current round, then on to his turn in the next.</summary>
        private static async Task EndThePlayersTurn(FightInstance fight, Fighter player)
        {
            Assert.Equal(player, fight.CurrentFighter);
            await FightHandler.EngancheAsync(null, fight, player, EffectEngine.AlAcabarElTurno);
        }

        private static void ToHisNextTurn(FightInstance fight, Fighter player)
        {
            int round = fight.RoundNumber;
            do fight.NextTurn(); while (fight.CurrentFighter != player || fight.RoundNumber == round);
        }

        [Fact]
        public async Task Every_monster_hooks_the_turn_end_check_on_the_player_at_the_start()
        {
            if (NoData()) return;
            Assert.True(MapGeometry.Distance(PlayerCell, NearCell) <= 6);
            Assert.True(MapGeometry.Distance(PlayerCell, FarCell) >= 7);
            var (_, player, first, second) = await Start(FarCell, FarCell + 2);

            Assert.Contains(player.Buffs.ActiveSpells, h => h.Hechizo == Aquazomb && h.Lanzador == first.Id);
            Assert.Contains(player.Buffs.ActiveSpells, h => h.Hechizo == Aquazomb && h.Lanzador == second.Id);
            // And each monster its own death and turn-start rows (the revival through 9353/9350).
            Assert.Contains(first.Buffs.ActiveSpells, h => h.Hechizo == Aquazomb && h.Lanzador == first.Id);
            Assert.Contains(second.Buffs.ActiveSpells, h => h.Hechizo == Aquazomb && h.Lanzador == second.Id);
        }

        [Fact]
        public async Task Ending_far_from_every_monster_from_round_two_gives_them_two_mp_and_one_range_once()
        {
            if (NoData()) return;
            var (fight, player, zombruto, mortisparo) = await Start(FarCell, FarCell + 2);

            // Round 1: the rule is not on yet (delay 1).
            await EndThePlayersTurn(fight, player);
            Assert.Equal(0, zombruto.Buffs.De(Mp, fight.RoundNumber));

            // Round 2, the player first in the order, ending 7 or more from both: once, not once per
            // monster that hooked it.
            ToHisNextTurn(fight, player);
            Assert.Equal(2, fight.RoundNumber);
            await EndThePlayersTurn(fight, player);
            int round = fight.RoundNumber;
            Assert.Equal(2, zombruto.Buffs.De(Mp, round));
            Assert.Equal(2, mortisparo.Buffs.De(Mp, round));
            Assert.Equal(1, zombruto.Buffs.De(Range, round));
            Assert.False(player.Buffs.TieneEstado(Checking));

            // Each family's own: the Zombruto Inébranlable and 40 MP dodge, the Mortisparo one
            // more range (and its +20% ranged damage).
            Assert.True(zombruto.Buffs.TieneEstado(Unshakeable));
            Assert.Equal(40, zombruto.Buffs.De(MpDodge, round));
            Assert.Equal(2, mortisparo.Buffs.De(Range, round));
            Assert.False(mortisparo.Buffs.TieneEstado(Unshakeable));
        }

        [Fact]
        public async Task Ending_within_six_of_any_monster_gives_them_nothing()
        {
            if (NoData()) return;
            // The near one is the SECOND in the fight's order: the check is made from the nearest.
            var (fight, player, far, near) = await Start(FarCell, NearCell);
            await EndThePlayersTurn(fight, player);
            ToHisNextTurn(fight, player);
            await EndThePlayersTurn(fight, player);

            int round = fight.RoundNumber;
            Assert.Equal(0, far.Buffs.De(Mp, round));
            Assert.Equal(0, near.Buffs.De(Mp, round));
            Assert.Equal(0, near.Buffs.De(Range, round));
            Assert.False(player.Buffs.TieneEstado(Checking));
        }

        [Fact]
        public async Task A_monster_out_of_the_count_does_not_keep_the_player_safe()
        {
            if (NoData()) return;
            // 279 is what a monster that died under Nécronyx (571) comes back in (9353): the check
            // is cast back by a monster not in it ("M,e279"), and no penalty row reaches it.
            var (fight, player, far, near) = await Start(FarCell, NearCell);
            await EndThePlayersTurn(fight, player);
            ToHisNextTurn(fight, player);
            near.Buffs.PonerEstado(OutOfTheCount);
            await EndThePlayersTurn(fight, player);

            int round = fight.RoundNumber;
            Assert.Equal(2, far.Buffs.De(Mp, round));
            Assert.True(far.Buffs.TieneEstado(Unshakeable));
            Assert.Equal(1, near.Buffs.De(Range, round));   // grade 4 reaches every monster; its family row does not
        }
    }
}
