using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A summon whose zone is wider than the creatures it raises comes out on the nearest free cells,
    /// clockwise: the Malters' double «suit, comme d'habitude, la règle de la priorité horaire» (Dofus
    /// pour les noobs, Tertre du long sommeil). In the order of the cells' numbers it was born at the
    /// top of the board. The two Misses' black bow wow (7328 grade 2, quest 1792) is the same row.
    /// </summary>
    [Collection("MapManager")]
    public class SummonOverZoneTests
    {
        private const long Board = 121374214;

        [Theory]
        [InlineData(21476, 1, 6864, 6869)]   // Appel du Malterego, cast by Malzerb on himself
        [InlineData(7328, 2, 0, 4716)]       // Rapprochement félin, cast by the player on himself
        public void One_creature_over_the_whole_board_is_born_beside_its_caster(int spell, int grade, int monster, int born)
        {
            if (SpellEffects.De(spell, grade).Count == 0) return;   // no spell data
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            var walkable = MapManager.GetFightWalkable(Board);
            if (walkable == null || !walkable.Contains(315)) return;   // no map data

            var fight = new FightInstance(1, Board, Board);
            var me = new Fighter { Id = 10, TeamId = 0, CellId = monster == 0 ? 315 : 229, MaxHP = 5000, CurrentHP = 5000, Level = 200 };
            var foe = new Fighter { Id = -1, TeamId = 1, CellId = monster == 0 ? 229 : 315, MaxHP = 3000, CurrentHP = 3000, Level = 200,
                                    IsMonster = true, MonsterId = monster == 0 ? 4556 : monster };
            fight.AddPlayer(me); fight.AddMonster(foe);
            fight.StartFight();
            me.CellId = monster == 0 ? 315 : 229; foe.CellId = monster == 0 ? 229 : 315;
            var caster = monster == 0 ? me : foe;

            var summon = Assert.Single(EffectEngine.Resolver(fight, caster, spell, grade, caster, EffectEngine.AlLanzar,
                                                             fight.RoundNumber, celdaApuntada: caster.CellId),
                                       o => o.Invoca == born);

            int nearest = walkable.Where(c => c != caster.CellId).Min(c => MapGeometry.Distance(caster.CellId, c));
            Assert.Equal(nearest, MapGeometry.Distance(caster.CellId, summon.CasillaDeLaInvocacion));
            Assert.Contains(summon.CasillaDeLaInvocacion, walkable);
        }

        [Fact]
        public void The_clock_takes_the_nearest_band_first_and_starts_on_the_right()
        {
            // Row 22 (even), column 7: its neighbours on the screen are down-right 329, down-left 328,
            // up-left 300 and up-right 301; 316 is the cell on its right, two steps away.
            const int centre = 315;
            var around = MapGeometry.GetNeighbors(centre).Append(316).Append(centre).ToArray();

            var order = FightHandler.PorPrioridadHoraria(around, centre).ToArray();

            Assert.Equal(centre, order[0]);
            Assert.Equal(316, order[^1]);
            Assert.Equal(new[] { 329, 328, 300, 301 }, order.Skip(1).Take(4));
        }
    }
}
