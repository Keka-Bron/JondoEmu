using System.Collections.Generic;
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
    /// The curse of Crâ (4614) of «Le destin de Kalisthe» (1793), by Dofus pour les noobs: 96 elementals
    /// in eight columns, the last row on a red glyph; «Contrôle élémentaire» (7208) swaps the aimed one
    /// with the one facing the curse, costs 1 HP and gives 1 range; «Flèche élémentaire» (7267) fires a
    /// row of one element that runs from the player to the glyph, and gives 5 HP back.
    /// </summary>
    [Collection("MapManager")]
    public class CurseOfCraTests
    {
        private const int Curse = 4614, Archer = 4623, Arena = 171185154;
        private const int Swap = 7208, Arrow = 7267, OnTheGlyph = 445, Spent = 454;
        private const int West = 15, NearRow = -11, GlyphRow = 0;

        private static int Cell(int x, int y) => MapGeometry.PointToCell(x, y);

        private static async Task<(FightInstance Fight, Fighter Player, Fighter Curse)?> BoardAsync()
        {
            if (!SpellEffects.De(7205, 1).Any(row => row.EffectId == 181)) return null;   // no spell data
            MobSpawnManager.EnsureMonsterData();
            var player = new Fighter
            {
                Id = 9_947_931, Name = "P", Level = 200, MaxHP = 10, CurrentHP = 5, MaxAP = 10, CurrentAP = 10,
                MaxMP = 10, CurrentMP = 10, IncarnatedMonster = Archer, CellId = Cell(West, NearRow - 2),
            };
            var curse = new Fighter
            {
                Id = -1, Name = "C", IsMonster = true, MonsterId = Curse, TeamId = 1, Level = 1, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 6, CurrentAP = 6, MaxMP = 1, CurrentMP = 1, Conducta = (7205, 1), CellId = Cell(West, GlyphRow + 2),
            };
            var fight = new FightInstance(1793, Arena);
            fight.AddPlayer(player);
            fight.AddMonster(curse);
            player.CellId = Cell(West, NearRow - 2);
            curse.CellId = Cell(West, GlyphRow + 2);
            fight.StartFight();
            await FightHandler.LanzarLaConductaAsync(null, fight, curse);
            return (fight, player, curse);
        }

        private static Fighter At(FightInstance fight, int x, int y)
            => fight.Todos.Single(f => f.IsAlive && f.CellId == Cell(x, y));

        private static Task CastAsync(FightInstance fight, Fighter caster, int spell, Fighter target)
            => FightHandler.LanzarPorOrdenAsync(null, fight, caster, spell, 1, target, target.CellId, EffectEngine.AlLanzar,
                                                EffectEngine.EfectosSorteados(spell, 1, false));

        [Fact]
        public async Task Every_elemental_of_the_last_row_stands_on_the_glyph()
        {
            if (await BoardAsync() is not var (fight, _, _)) return;
            Assert.Equal(96, fight.Todos.Count(f => f.IsAlive && f.MonsterId is >= 4610 and <= 4613));
            for (int x = West; x < West + 8; x++)
            {
                Assert.True(At(fight, x, GlyphRow).Buffs.TieneEstado(OnTheGlyph), $"column {x}");
                Assert.False(At(fight, x, GlyphRow - 1).Buffs.TieneEstado(OnTheGlyph), $"column {x}");
            }
        }

        [Fact]
        public async Task The_swap_costs_a_life_and_hands_the_glyph_over()
        {
            if (await BoardAsync() is not var (fight, player, curse)) return;
            var (column, _) = MapGeometry.CellToPoint(curse.CellId);
            var facing = At(fight, column, GlyphRow);
            var aimed = At(fight, West, NearRow);
            await CastAsync(fight, player, Swap, aimed);
            Assert.Equal(Cell(column, GlyphRow), aimed.CellId);
            Assert.Equal(Cell(West, NearRow), facing.CellId);
            Assert.True(aimed.Buffs.TieneEstado(OnTheGlyph));
            Assert.False(facing.Buffs.TieneEstado(OnTheGlyph));
            Assert.Equal(4, player.CurrentHP);
        }

        /// <param name="rounds">Rounds passed before the arrow: the guide lets the player think as long as they like.</param>
        [Theory]
        [InlineData(0)]
        [InlineData(5)]
        public async Task The_arrow_runs_the_whole_row_and_only_that_row(int rounds)
        {
            if (await BoardAsync() is not var (fight, player, curse)) return;
            for (int round = fight.RoundNumber; fight.RoundNumber < round + rounds;)
            {
                fight.NextTurn();
                foreach (var e in fight.Todos) e.Buffs.BarrerEnganches(fight.RoundNumber);
            }
            // A zigzag of earth from the player to the glyph, twelve long: more links than the
            // engine lets an ordinary chain of sub-casts have.
            var row = new List<Fighter>();
            foreach (var e in fight.Todos.Where(f => f.MonsterId is >= 4610 and <= 4613)) e.MonsterId = 4611;
            for (int y = NearRow; y <= GlyphRow; y++)
            {
                var e = At(fight, West + (y & 1), y);
                e.MonsterId = 4610;
                row.Add(e);
            }
            await CastAsync(fight, player, Arrow, row[0]);
            Assert.All(row, e => Assert.True(e.Buffs.TieneEstado(Spent), $"cell {e.CellId}"));
            Assert.DoesNotContain(fight.Todos, f => f.MonsterId == 4611 && f.Buffs.TieneEstado(Spent));
            Assert.True(curse.Buffs.TieneEstado(480));
            Assert.Equal(10, player.CurrentHP);
        }

        [Fact]
        public async Task An_arrow_into_a_row_that_stops_short_does_nothing()
        {
            if (await BoardAsync() is not var (fight, player, curse)) return;
            foreach (var e in fight.Todos.Where(f => f.MonsterId is >= 4610 and <= 4613)) e.MonsterId = 4611;
            for (int y = NearRow; y < GlyphRow; y++) At(fight, West + (y & 1), y).MonsterId = 4610;
            await CastAsync(fight, player, Arrow, At(fight, West + 1, NearRow));
            Assert.DoesNotContain(fight.Todos, f => f.Buffs.TieneEstado(Spent));
            Assert.False(curse.Buffs.TieneEstado(480));
            Assert.Equal(5, player.CurrentHP);
        }

        /// <summary>
        /// The fourth row strikes down every bearer of the four states, the player among them: the curse
        /// falls first, and with it the fight is won.
        /// </summary>
        [Fact]
        public async Task The_fourth_row_wins_the_fight()
        {
            if (await BoardAsync() is not var (fight, player, curse)) return;
            for (int x = West; x < West + 8; x++)
                for (int y = NearRow; y <= GlyphRow; y++) At(fight, x, y).MonsterId = 4610 + (x - West) / 2;
            for (int element = 0; element < 4; element++)
            {
                Assert.True(curse.IsAlive, $"before row {element}");
                await CastAsync(fight, player, Arrow, At(fight, West + 2 * element, NearRow));
            }
            Assert.False(curse.IsAlive);
            Assert.True(player.IsAlive);
        }

        /// <summary>«Passer un ou plusieurs tours dans ce combat sans jouer n'a aucune influence.»</summary>
        [Fact]
        public void The_curse_takes_no_turn_of_its_own() => Assert.True(MonsterStillness.Is(Curse));
    }
}
