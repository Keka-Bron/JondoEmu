using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public class OsavoraAltarTests
{
    private static Fighter Monster(int id, int cell, int spell) => new()
    {
        Id = -id, MonsterId = id, IsMonster = true, TeamId = 1, CellId = cell, Level = 200,
        MaxHP = 16000, CurrentHP = 16000, Initiative = 100, Conducta = (spell, 1)
    };

    [Fact]
    public async Task Altar_keeps_the_fight_open_between_waves_then_leaves_when_alone()
    {
        if (SpellEffects.De(30934, 1).Count == 0) return;
        var fight = new FightInstance(19933, 236717056, 178524672);
        fight.AddPlayer(new Fighter { Id = 8111, TeamId = 0, CellId = 300,
            MaxHP = 8000, CurrentHP = 8000, Level = 200, Initiative = 1 });
        var altar = Monster(8041, 427, 30933);
        fight.AddMonster(altar);
        fight.StartFight();
        await FightHandler.LanzarLaConductaAsync(null, fight, altar);
        fight.TimedWaves.Add(new FightInstance.TimedWave(5, new[] { (8040, 4) }));
        await FightHandler.DispararAsync(null, fight, altar, EffectEngine.AlEmpezarElTurno);
        Assert.True(altar.IsAlive);
        fight.TimedWaves.Clear();
        await FightHandler.DispararAsync(null, fight, altar, EffectEngine.AlEmpezarElTurno);
        Assert.False(altar.IsAlive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Birth_echo_reaches_only_the_nearest_fighter_and_a_hit_reveals_it(bool bossNearest)
    {
        if (SpellEffects.De(30935, 1).Count == 0) return;
        const long arena = 178524672;
        if (!MapManager.WalkableCells.ContainsKey(arena)) MapManager.Initialize();
        MobSpawnManager.EnsureMonsterData();
        var fight = new FightInstance(19932, 236717056, arena);
        var player = new Fighter { Id = 8111, TeamId = 0, CellId = bossNearest ? 300 : 413,
            MaxHP = 8000, CurrentHP = 8000, Level = 200, Initiative = 1 };
        fight.AddPlayer(player);
        var altar = Monster(8041, 427, 30933);
        var boss = Monster(8037, bossNearest ? 413 : 300, 30919);
        var oracle = Monster(8040, 416, 30900);
        foreach (var m in new[] { altar, boss, oracle }) fight.AddMonster(m);
        fight.SceneStates.Add(OsavoraFights.NaissanceState);
        fight.StartFight();
        foreach (var m in new[] { altar, boss, oracle }) await FightHandler.LanzarLaConductaAsync(null, fight, m);
        Assert.True(boss.Buffs.TieneEstado(56));
        Assert.False(OsavoraFights.LastAltar(fight, altar));
        for (int i = 0; i < 5; i++)
            await FightHandler.DispararAsync(null, fight, oracle, EffectEngine.AlRecibirDano);
        Assert.True(altar.Buffs.TieneEstado(6172));
        await FightHandler.DispararAsync(null, fight, altar, EffectEngine.AlEmpezarElTurno);
        var nearest = bossNearest ? boss : player;
        Assert.Contains(nearest.Buffs.Puestos, b => b.EffectId == 150);
        Assert.DoesNotContain((bossNearest ? player : boss).Buffs.Puestos, b => b.EffectId == 150);
        Assert.False(altar.Buffs.TieneEstado(6172));
        await FightHandler.DispararAsync(null, fight, nearest, EffectEngine.AlRecibirDano);
        Assert.Equal(!bossNearest, boss.Buffs.TieneEstado(56));
        Assert.DoesNotContain(nearest.Buffs.Puestos, b => b.EffectId == 150);
    }
}
