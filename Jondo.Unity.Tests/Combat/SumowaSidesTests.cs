using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Sumowa («De la mano»): his passive (18792) has whoever hits him cast 18794, eight forced
    /// lines of one cell, each behind a state of his own (2188-2195). Each side he is struck from
    /// takes his resistance down by 15 % once (18795) and the striker's MP by 4; the other sides
    /// stay. The lines run one way each, the n-th the n-th way, as do other levels that write the
    /// same forced line four or eight times.
    /// </summary>
    [Collection("MapManager")]
    public class SumowaSidesTests
    {
        private static readonly ConcurrentDictionary<long, FightInstance> Active =
            (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        private static int[] Sides(Fighter f) => Enumerable.Range(2188, 8).Where(f.Buffs.TieneEstado).ToArray();

        private static int Way(int from, int to)
        {
            var (x0, y0) = MapGeometry.CellToPoint(from);
            var (x1, y1) = MapGeometry.CellToPoint(to);
            return Array.IndexOf(Zone.Direcciones, (Math.Sign(x1 - x0), Math.Sign(y1 - y0)));
        }

        private static (FightInstance fight, Fighter player, Fighter sumowa, int straight, int diagonal) Scene()
        {
            const long map = 183768074;
            if (!MapManager.WalkableCells.ContainsKey(map)) MapManager.Initialize();
            var walk = MapManager.WalkableCells[map];
            int cs = walk.First(c =>
                walk.Contains(Step(c, 1)) && walk.Contains(Step(c, 2)) && walk.Contains(Step(c, 5)));
            int straight = Step(cs, 5), diagonal = Step(cs, 2);
            var player = new Fighter
            {
                Id = 53000000042, Name = "P", CellId = straight, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = 1000,
            };
            var sumowa = new Fighter
            {
                Id = -1, Name = "S", IsMonster = true, MonsterId = 6515, CellId = cs, Level = 150,
                MaxHP = 50000, CurrentHP = 50000, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, Initiative = 1,
            };
            var fight = new FightInstance(53000000042, map);
            fight.AddPlayer(player);
            fight.AddMonster(sumowa);
            player.CellId = straight;
            sumowa.CellId = cs;
            Active[fight.FightId] = fight;
            fight.StartFight();
            sumowa.Buffs.PonerActitud(18792);
            return (fight, player, sumowa, straight, diagonal);
        }

        private static int Step(int cell, int way)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            var d = Zone.Direcciones[way];
            return MapGeometry.PointToCell(x + d.Dx, y + d.Dy);
        }

        private static Task Hit(FightInstance fight, Fighter player, Fighter who)
            => FightHandler.UnGolpeAsync(null, fight, player, 32445,
                                         SpellEffects.De(32445, 1).First(e => e.EffectId == 99), 2, who, 20, 0, false);

        [Fact]
        public void A_line_written_eight_or_four_times_runs_one_way_each()
        {
            Assert.Equal(Enumerable.Range(0, 8), SpellEffects.De(18794, 1).Where(e => e.EffectId == 1017).Select(e => e.DireccionFija));
            Assert.Equal(Enumerable.Range(0, 8), SpellEffects.De(18793, 1).Where(e => e.EffectId == 1091).Select(e => e.DireccionFija));
            // Four summons of one creature: the L ones on the four straight ways, the '/' ones
            // on the four diagonal ones.
            Assert.Equal(new[] { 1, 3, 5, 7 }, SpellEffects.De(17100, 1).Where(e => e.EffectId == 181).Select(e => e.DireccionFija));
            Assert.Equal(new[] { 0, 2, 4, 6 }, SpellEffects.De(17100, 2).Where(e => e.EffectId == 181).Select(e => e.DireccionFija));
        }

        [Fact]
        public async Task Each_side_takes_his_resistance_down_once()
        {
            var (fight, player, sumowa, straight, diagonal) = Scene();
            int mp = player.CurrentMP;

            await Hit(fight, player, sumowa);

            Assert.Equal(new[] { 2188 + Way(straight, sumowa.CellId) }, Sides(sumowa));
            Assert.True(player.CurrentMP <= mp - 4, $"MP {mp} -> {player.CurrentMP}");

            await Hit(fight, player, sumowa);
            Assert.Single(Sides(sumowa));

            player.CellId = diagonal;
            await Hit(fight, player, sumowa);
            Assert.Equal(new[] { 2188 + Way(straight, sumowa.CellId), 2188 + Way(diagonal, sumowa.CellId) }.OrderBy(s => s),
                         Sides(sumowa));
        }
    }
}
