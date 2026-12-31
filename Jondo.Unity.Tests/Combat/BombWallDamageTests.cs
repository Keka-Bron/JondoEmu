using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// What a bomb wall hits for, against the class sheet: «Los muros se benefician de la mitad
    /// del combo para infligir sus daños. Asimismo, los daños de los muros se han reducido
    /// considerablemente fuera del turno del tymador y de sus invocaciones.»
    /// </summary>
    /// <remarks>
    /// The reduction is the wall spells' own: each carries its blow twice, 21 to 24 (Muro de
    /// Fuego) on «the caster holds state 2483» -- which «La Astucia del Tymador» puts on him at his
    /// turn start and takes away at its end -- and 11 to 12 on «he does not».
    /// </remarks>
    public class BombWallDamageTests
    {
        private const int MuroDeFuego = 13458;
        private const int SuTurno = 2483;
        private readonly ITestOutputHelper _out;
        public BombWallDamageTests(ITestOutputHelper output) => _out = output;

        private static (FightInstance Fight, Fighter Rogue, Fighter Foe, Fighter A, Fighter B) Board()
        {
            var fight = new FightInstance(54000000131, 1);
            var rogue = new Fighter { Id = 54000000131, Breed = 13, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6 };
            var foe = new Fighter { Id = 54000000132, Breed = 8, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6 };
            fight.AddPlayer(rogue); fight.AddOpponent(foe);
            var (x, y) = MapGeometry.CellToPoint(300);
            rogue.CellId = MapGeometry.PointToCell(x - 4, y);
            foe.CellId = 300;
            // Two fire bombs, the foe on the middle of the three cells between them.
            Fighter Bomb(long id, int cell) => new()
            {
                Id = id, TeamId = rogue.TeamId, CellId = cell, MaxHP = 90, CurrentHP = 90, IsMonster = true, MonsterId = 3112,
                GradeIndex = 3, Invocador = rogue.Id, SummonCost = 0, JuegaTurno = false,
            };
            var a = Bomb(-2, MapGeometry.PointToCell(x, y - 2));
            var b = Bomb(-3, MapGeometry.PointToCell(x, y + 2));
            fight.AddPlayer(a); fight.AddPlayer(b);
            return (fight, rogue, foe, a, b);
        }

        private static async Task<int> WallBlow(FightInstance fight, Fighter rogue, Fighter foe)
        {
            int life = foe.CurrentHP;
            await FightHandler.CastEffectsAsync(null, fight, rogue, MuroDeFuego, 1, foe, foe.CellId, false,
                                                EffectEngine.EfectosSorteados(MuroDeFuego, 1, false));
            int lost = life - foe.CurrentHP;
            foe.CurrentHP = life;
            return lost;
        }

        private static void Climb(FightInstance fight, Fighter bomb, int level)
        {
            while (Combo.LevelOf(bomb) < level)
                EffectEngine.Resolver(fight, bomb, Combo.LadderSpell, 1, bomb, EffectEngine.AlLanzar, fight.RoundNumber, celdaApuntada: bomb.CellId);
        }

        [Fact]
        public async Task In_the_rogue_s_turn_a_fire_wall_burns_21_to_24_and_outside_it_11_to_12()
        {
            var (fight, rogue, foe, _, _) = Board();
            Assert.NotNull(BombWalls.Covering(fight.Todos, rogue, foe.CellId));
            rogue.Buffs.PonerEstado(SuTurno);
            var inTurn = Enumerable.Range(0, 30).Select(_ => WallBlow(fight, rogue, foe).Result).ToList();
            rogue.Buffs.QuitarEstado(SuTurno);
            var outside = Enumerable.Range(0, 30).Select(_ => WallBlow(fight, rogue, foe).Result).ToList();
            _out.WriteLine($"in his turn {inTurn.Min()}-{inTurn.Max()}, outside {outside.Min()}-{outside.Max()}");
            Assert.All(inTurn, d => Assert.InRange(d, 21, 24));
            Assert.All(outside, d => Assert.InRange(d, 11, 12));
        }

        /// <summary>
        /// Half of the combos of the bombs holding it up, added up. The official blows, on dice of 24
        /// to 27 (30 to 33 the fire one) and 100 % of characteristics: III + III + I burn for 92 and 89,
        /// V + III + I for 86, XV + XV for 248.
        /// </summary>
        [Theory]
        [InlineData(1, 1, 0, 100)]
        [InlineData(2, 1, 0, 110)]
        [InlineData(5, 1, 0, 140)]
        [InlineData(3, 3, 1, 140)]
        [InlineData(5, 3, 1, 160)]
        [InlineData(10, 10, 0, 290)]
        [InlineData(15, 1, 0, 280)]
        [InlineData(15, 15, 0, 460)]
        [InlineData(15, 15, 15, 640)]
        public async Task A_wall_hits_with_half_of_all_its_bombs_combos(int first, int second, int third, int percent)
        {
            var (fight, rogue, foe, a, b) = Board();
            Climb(fight, a, first);
            Climb(fight, b, second);
            if (third > 0)
            {
                var (x, y) = MapGeometry.CellToPoint(b.CellId);
                var c = new Fighter
                {
                    Id = -4, TeamId = rogue.TeamId, CellId = MapGeometry.PointToCell(x, y + 3), MaxHP = 90, CurrentHP = 90, IsMonster = true,
                    MonsterId = 3112, GradeIndex = 3, Invocador = rogue.Id, SummonCost = 0, JuegaTurno = false,
                };
                fight.AddPlayer(c); c.CellId = MapGeometry.PointToCell(x, y + 3);
                Climb(fight, c, third);
            }
            rogue.Buffs.PonerEstado(SuTurno);
            var possible = Enumerable.Range(21, 4).Select(die => die * percent / 100).ToHashSet();
            for (int i = 0; i < 30; i++) Assert.Contains(await WallBlow(fight, rogue, foe), possible);
        }

        /// <summary>
        /// A corner: two walls sharing a bomb are one set to the client (FightState.bmjj), and a blow
        /// of either takes the combos of the three.
        /// </summary>
        [Fact]
        public async Task Two_walls_sharing_a_bomb_add_all_their_combos()
        {
            var (fight, rogue, foe, a, b) = Board();
            var (x, y) = MapGeometry.CellToPoint(b.CellId);
            int corner = MapGeometry.PointToCell(x + 3, y);
            var c = new Fighter
            {
                Id = -4, TeamId = rogue.TeamId, CellId = corner, MaxHP = 90, CurrentHP = 90, IsMonster = true,
                MonsterId = 3112, GradeIndex = 3, Invocador = rogue.Id, SummonCost = 0, JuegaTurno = false,
            };
            fight.AddPlayer(c); c.CellId = corner;
            Assert.Equal(2, BombWalls.Of(fight.Todos, rogue).Count);
            Climb(fight, a, 1); Climb(fight, b, 1); Climb(fight, c, 6);
            rogue.Buffs.PonerEstado(SuTurno);
            var possible = Enumerable.Range(21, 4).Select(die => die * 150 / 100).ToHashSet();
            for (int i = 0; i < 30; i++) Assert.Contains(await WallBlow(fight, rogue, foe), possible);
        }
    }
}
