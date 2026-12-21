using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Menace Creciente (19791), cast by every Ritual de Kabaal monster: it lays the arm's rune (19793)
    /// on the aimed cell, and a turn later its delayed 19792 sets off the runes round that cell,
    /// so the arm (6655) comes out of an empty rune at the caster's next turn. Cast on the
    /// caster's own cell, 19792 found no rune, and the arms came out only when someone stepped on one.
    /// </summary>
    [Collection("MapManager")]
    public class RuneArmTests
    {
        [Theory]
        [InlineData(1, 1, 2357)]
        [InlineData(4, 1, 2357)]
        [InlineData(5, 2, 2358)]
        [InlineData(6, 3, 2359)]
        [InlineData(8, 3, 2359)]
        public async Task Ritual_reinforcements_follow_party_size(int size, int grade, int state)
        {
            var fight = new FightInstance(4108, 990_004_108);
            var boss = Aninferal(100);
            boss.MonsterId = 6654;
            for (int i = 0; i < size; i++)
            {
                var player = Player(250 + i);
                player.Id = i + 1;
                fight.AddPlayer(player);
            }
            fight.AddMonster(boss);
            Assert.Equal(grade, FightHandler.RitualGrade(size));
            await FightHandler.LanzarLaConductaAsync(null, fight, boss, (19797, 3));
            Assert.Contains(state, boss.Buffs.Estados);
        }

        [Fact]
        public void Ritual_alternates_summoning_spells()
        {
            for (int round = 1; round <= 8; ++round)
            {
                Assert.Equal(round % 2 == 1, MonsterSpellGates.RitualTurn(19802, round));
                Assert.Equal(round % 2 == 0, MonsterSpellGates.RitualTurn(19809, round));
            }
        }

        private const int MenaceCreciente = 19791;
        private const int Arm = 6655;
        private const int RuneCell = 300;

        private static Fighter Player(int cell) => new()
        {
            Id = 9_970_301, Name = "P", CellId = cell, Level = 200, MaxHP = 5000, CurrentHP = 5000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
        };

        private static Fighter Aninferal(int cell) => new()
        {
            Id = -1, Name = "Aninferal", IsMonster = true, CellId = cell, Level = 200, MaxHP = 4000,
            CurrentHP = 4000, MaxAP = 10, CurrentAP = 10, MaxMP = 4, CurrentMP = 4, MonsterId = 6656,
        };

        [Fact]
        public async Task The_golem_only_spends_the_rune_under_its_target()
        {
            var fight = new FightInstance(4109, 990_004_109);
            var boss = Aninferal(100);
            boss.MonsterId = 6702;
            var player = Player(250);
            fight.AddPlayer(player);
            fight.AddMonster(boss);
            boss.CellId = 100;
            await FightHandler.AplicarEfectosAsync(null, fight, boss, 20147, 1, boss,
                                                   EffectEngine.AlLanzar, boss.CellId);
            var runes = fight.Glifos.Where(g => g.Dueno == boss.Id && g.Tipo == 2022).ToList();
            Assert.Equal(10, runes.Count);
            Assert.All(runes, g => Assert.Equal(Disparo.AlActivarse, g.Cuando));
            player.CellId = runes.First().Casillas.Single();
            for (int i = 0; i < 2; ++i)
            {
                await FightHandler.AplicarEfectosAsync(null, fight, boss, 20155, 1, player,
                                                       EffectEngine.AlLanzar, player.CellId);
                Assert.Equal(9, fight.Glifos.Count(g => g.Dueno == boss.Id && g.Tipo == 2022));
            }
        }

        [Fact]
        public async Task The_ritual_spends_each_arm_rune_once_and_respects_occupied_cells()
        {
            var fight = new FightInstance(4107, 990_004_107);
            var boss = Aninferal(100);
            boss.MonsterId = 6654;
            var player = Player(250);
            fight.AddPlayer(player);
            fight.AddMonster(boss);
            boss.CellId = 100;
            boss.Buffs.PonerEstado(2359);
            await FightHandler.AplicarEfectosAsync(null, fight, boss, 19812, 1, null,
                                                   EffectEngine.AlLanzar, RuneCell);
            var runes = fight.Glifos.Where(g => g.Dueno == boss.Id && g.Tipo == 2022).ToList();
            Assert.Equal(2, runes.Count);
            Assert.All(runes, g => Assert.Equal(Disparo.AlActivarse, g.Cuando));
            player.CellId = runes[0].Casillas.Single();
            int empty = runes[1].Casillas.Single();
            await FightHandler.AplicarEfectosAsync(null, fight, boss, 19802, 2, boss,
                                                   EffectEngine.AlLanzar, boss.CellId);
            Assert.Empty(fight.Glifos.Where(g => g.Dueno == boss.Id && g.Tipo == 2022));
            Assert.Equal(empty, Assert.Single(fight.Todos, f => f.IsAlive && f.MonsterId == 6689).CellId);
        }

        [Fact]
        public async Task The_arm_comes_out_of_the_empty_rune_at_the_caster_s_next_turn()
        {
            var player = Player(250);
            var caster = Aninferal(100);
            var fight = new FightInstance(4106, 990_004_106);
            fight.AddPlayer(player);
            player.CellId = 250;
            fight.AddMonster(caster);
            caster.CellId = 100;

            await FightHandler.AplicarEfectosAsync(null, fight, caster, MenaceCreciente, 1, null,
                                                   EffectEngine.AlLanzar, RuneCell);
            Assert.Contains(fight.Glifos, g => g.Dueno == caster.Id && g.Casillas.Contains(RuneCell));
            var waiting = Assert.Single(caster.Buffs.Puestos, b => b.Pendiente);
            Assert.Equal(RuneCell, waiting.PendingCastCell);

            for (int turn = 0; turn < 6 && !(fight.RoundNumber >= 2 && fight.CurrentFighter == caster); turn++)
                fight.NextTurn();
            Assert.Equal(caster, fight.CurrentFighter);
            await FightHandler.ApplyDuePendingAsync(null, fight);

            var arm = Assert.Single(fight.Todos, f => f.IsAlive && f.MonsterId == Arm);
            Assert.Equal(RuneCell, arm.CellId);
        }
    }
}
