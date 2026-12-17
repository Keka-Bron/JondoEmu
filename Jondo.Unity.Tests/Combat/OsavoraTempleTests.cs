using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public class OsavoraTempleTests
{
    [Theory]
    [InlineData(6245, 8103)]
    [InlineData(6246, 8093)]
    [InlineData(6247, 8099)]
    public void Seasonal_temple_groups(int season, int guardian)
    {
        Assert.Equal(new[] { 3, 4, 5, 1, 6 }, Enumerable.Range(1, 5).Select(w => FightHandler.TitanGroup(season, w).Length));
        Assert.Equal(8119, Assert.Single(FightHandler.TitanGroup(season, 4)));
        Assert.Equal(guardian, FightHandler.TitanGroup(season, 5)[0]);
    }

    [Fact]
    public async Task Temple_requires_each_wave_before_the_next_threshold()
    {
        MobSpawnManager.EnsureMonsterData();
        if (MobSpawnManager.GetMonsterData(8100) == null || SpellEffects.De(31097, 1).Count == 0) return;
        if (!MapManager.WalkableCells.ContainsKey(Gargandias.Arena)) MapManager.Initialize();
        var fight = new FightInstance(19938, Gargandias.GraogarmRoom, Gargandias.Arena);
        fight.SetPlacementCells(new[] { 393 }, new[] { 316, 330, 331, 332, 333, 334, 335, 336 });
        fight.AddPlayer(new Fighter { Id = 8111, TeamId = 0, CellId = 393,
            MaxHP = 8000, CurrentHP = 8000, Level = 200, Initiative = 1 });
        var titan = new Fighter { Id = -1, MonsterId = 8062, TeamId = 1, CellId = 316,
            MaxHP = 100000, CurrentHP = 100000, Level = 200, IsMonster = true, Conducta = (31097, 1) };
        fight.AddMonster(titan);
        fight.StartFight();
        fight.SceneStates.Add(6246);
        await FightHandler.LanzarLaConductaAsync(null, fight, titan);
        async Task Advance() => await FightHandler.AdvanceTempleAsync(null, fight);
        await Advance();
        for (int wave = 1; wave <= 4; wave++)
        {
            await Advance();
            Assert.Equal(wave, fight.WaveNumber);
            var pack = fight.Rojo.Where(x => x.Wave == wave && !x.EsInvocado).ToList();
            Assert.Equal(FightHandler.TitanGroup(6246, wave).Length, pack.Count);
            foreach (var member in pack) member.CurrentHP = 0;
            await Advance();
            if (wave <= 2)
            {
                Assert.False(titan.Buffs.TieneEstado(56));
                titan.CurrentHP = wave == 1 ? 50000 : 1000;
                await Advance();
                Assert.True(titan.Buffs.TieneEstado(56));
            }
        }
        Assert.Contains(titan, fight.Azul);
        Assert.Equal(5, fight.WaveNumber);
        Assert.Contains(fight.Rojo, x => x.MonsterId == 8093 && x.IsAlive);
    }
}
