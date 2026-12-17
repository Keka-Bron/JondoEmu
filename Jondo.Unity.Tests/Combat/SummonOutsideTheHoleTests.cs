using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

/// <summary>A monster's summon whose zone has a hole in the middle comes out beyond it.</summary>
[Collection("MapManager")]
public sealed class SummonOutsideTheHoleTests
{
    private const int Arena = 195303942;

    public SummonOutsideTheHoleTests()
    {
        if (!MapManager.WalkableCells.ContainsKey(Arena)) MapManager.Initialize();
    }

    private static Fighter At(long id, int cell, bool monster = true) => new()
    {
        Id = id, TeamId = monster ? 1 : 0, CellId = cell, MaxHP = 10000, CurrentHP = 10000, Level = 200, IsMonster = monster, MonsterId = monster ? 5394 : 0,
    };

    [Theory]
    [InlineData(10800)]
    [InlineData(10801)]
    [InlineData(10802)]
    public void Crocoburio_s_Forces_come_out_fifteen_cells_away(int spell)
    {
        var row = SpellEffects.De(spell, 1).First(e => e.EffectId == 181);
        Assert.Equal((63, 15), (row.Tamano, row.TamanoMinimo));
        var fight = new FightInstance(1, Arena) { ArenaMapId = Arena };
        var board = MapManager.GetFightWalkable(Arena)!;
        foreach (int start in new[] { 144, 202, 188 })
        {
            Assert.Contains(start, board);
            var boss = At(-1, start);
            int cell = FightHandler.OutsideTheHole(fight, boss, row, boss.CellId);
            Assert.Contains(cell, board);
            Assert.True(MapGeometry.Distance(boss.CellId, cell) >= 15, $"from {start} to {cell}: {MapGeometry.Distance(boss.CellId, cell)}");
        }
    }

    /// <summary>
    /// «Si l'épée meurt, son intervalle de relance est fixé à 3 tours, il est donc fortement conseillé
    /// de la récupérer à chaque fois avec le second sort» (Dofus pour les noobs).
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 3)]
    public async Task Crocobur_taken_back_is_ready_sooner_than_destroyed(bool takenBack, int cooldown)
    {
        const int Plant = 10820, TakeBack = 10821, Sword = 5396, Bearer = 727;
        var fight = new FightInstance(1, Arena) { ArenaMapId = Arena };
        var me = At(5, 202, monster: false);
        var boss = At(-1, 300);
        fight.AddPlayer(me);
        fight.AddMonster(boss);
        int beside = MapGeometry.GetNeighbors(me.CellId).First(MapManager.GetFightWalkable(Arena)!.Contains);

        await FightHandler.AplicarEfectosAsync(null, fight, me, Plant, 1, null, EffectEngine.AlLanzar, beside);
        var sword = fight.Todos.Single(f => f.MonsterId == Sword);
        Assert.Equal((beside, 63), (sword.CellId, me.Recarga[Plant]));

        if (takenBack) await FightHandler.AplicarEfectosAsync(null, fight, me, TakeBack, 1, sword, EffectEngine.AlLanzar, beside);
        else await FightHandler.TestKillAsync(null, fight, sword, boss);

        Assert.False(sword.IsAlive);
        Assert.True(me.Buffs.TieneEstado(Bearer));
        Assert.Equal(cooldown, me.Recarga[Plant]);
    }

    [Fact]
    public void Without_a_hole_or_from_a_character_the_aimed_cell_stays()
    {
        var solid = SpellEffects.De(3328, 1).First(e => e.EffectId == 181);     // C3, no hole
        var warriors = SpellEffects.De(10804, 1).First(e => e.EffectId == 181);  // C3 from 2
        var force = SpellEffects.De(10800, 1).First(e => e.EffectId == 181);
        var fight = new FightInstance(1, Arena) { ArenaMapId = Arena };
        Assert.Equal(202, FightHandler.OutsideTheHole(fight, At(-1, 202), solid, 202));
        Assert.Equal(2, MapGeometry.Distance(202, FightHandler.OutsideTheHole(fight, At(-1, 202), warriors, 202)));
        Assert.Equal(202, FightHandler.OutsideTheHole(fight, At(5, 202, monster: false), force, 202));
    }
}
