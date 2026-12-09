using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    [Collection("MapManager")]
    public class CrocuzkoLunarCycleTests
    {
        [Theory]
        [InlineData(13953, 5806)]
        [InlineData(14056, 5812)]
        public async Task Lunar_cycle_advances_exactly_one_phase(int spell, int monster)
        {
            var rows = EffectEngine.EfectosSorteados(spell, 1, false);
            Assert.NotEmpty(rows);
            var fight = new FightInstance(991, 1);
            var player = new Fighter { Id = 10, TeamId = 0, CellId = 300, MaxHP = 5000, CurrentHP = 5000 };
            var caster = new Fighter { Id = -1, TeamId = 1, CellId = 259, MaxHP = 5000, CurrentHP = 5000, IsMonster = true, MonsterId = monster };
            fight.AddPlayer(player); fight.AddMonster(caster);
            for (int turn = 0; turn < 17; turn++)
            {
                await FightHandler.LanzarPorOrdenAsync(null, fight, caster, spell, 1, caster, caster.CellId, EffectEngine.AlLanzar, rows);
                Assert.Equal(new[] { 1199 + turn % 8 }, caster.Buffs.Estados.Where(x => x >= 1199 && x <= 1206).OrderBy(x => x).ToArray());
            }
        }
        [Fact]
        public async Task Lunorbe_lays_one_rotating_ray_and_player_gets_and_loses_glyph_state()
        {
            Assert.NotEmpty(SpellEffects.De(14061, 2));
            Assert.NotEmpty(SpellEffects.De(14065, 1));
            var fight = new FightInstance(992, 1);
            var player = new Fighter { Id = 10, TeamId = 0, CellId = 300, MaxHP = 5000, CurrentHP = 5000 };
            var orb = new Fighter { Id = -1, TeamId = 1, CellId = 259, MaxHP = 5000, CurrentHP = 5000, IsMonster = true, MonsterId = 5812 };
            fight.AddPlayer(player); fight.AddMonster(orb);
            var shapes = new System.Collections.Generic.HashSet<string>();
            for (int phase = 0; phase < 8; phase++)
            {
                await FightHandler.LanzarPorOrdenAsync(null, fight, orb, 14056, 1, orb, orb.CellId, EffectEngine.AlLanzar,
                    EffectEngine.EfectosSorteados(14056, 1, false));
                await FightHandler.LanzarPorOrdenAsync(null, fight, orb, 14061, 1, orb, orb.CellId, EffectEngine.AlLanzar,
                    EffectEngine.EfectosSorteados(14061, 1, false));
                var glyph = Assert.Single(fight.Glifos, g => g.Dueno == orb.Id && g.Hechizo == 14065 && !g.Gastado);
                shapes.Add(string.Join(",", Enumerable.Range(0, 560).Where(glyph.Cubre)));
                player.CellId = Enumerable.Range(0, 560).First(c => glyph.Cubre(c) && c != orb.CellId);
                await FightHandler.DispararLosGlifosAsync(null, fight, player, alPisar: true);
                Assert.True(player.Buffs.TieneEstado(1279));
                player.CellId = Enumerable.Range(0, 560).First(c => !glyph.Cubre(c));
                await FightHandler.DispararLosGlifosAsync(null, fight, player, alPisar: true);
                Assert.False(player.Buffs.TieneEstado(1279));
            }
            Assert.Equal(8, shapes.Count);
        }
    }
}
