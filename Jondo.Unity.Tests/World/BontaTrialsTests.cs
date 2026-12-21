using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class BontaTrialsTests
{
    [Fact]
    public void Skull_opens_only_the_local_gate_until_timeout()
    {
        var engine = InteractiveTriggers.Engine.Parse("""{"triggers":[]}""",
            """{"gates":[{"map":137371652,"element":511196,"cells":[319,305]}]}""");
        Assert.Null(engine.GateOpening(137371651, 511196));
        Assert.Null(engine.GateOpening(137371652, 511197));
        Assert.True(engine.IsBlocked(137371652, 305));
        var opening = engine.GateOpening(137371652, 511196);
        Assert.NotNull(opening);
        var change = Assert.Single(engine.Apply(opening));
        Assert.False(engine.IsBlocked(137371652, 319));
        Assert.False(engine.IsBlocked(137371652, 305));
        Assert.Equal(60, change.TimeoutSeconds);
        Assert.NotNull(engine.Expire(change));
        Assert.True(engine.IsBlocked(137371652, 319));
    }

    [Fact]
    public async System.Threading.Tasks.Task Ilyzaelle_can_retreat_again_after_the_immunity_expires()
    {
        if (SpellEffects.De(9047, 1).Count == 0) return;
        var fight = new FightInstance(7, 184686337);
        var player = new Fighter { Id = 1, CellId = 214, Level = 191, MaxHP = 10000, CurrentHP = 10000 };
        var boss = new Fighter { Id = -1, CellId = 437, MonsterId = 4967, Level = 220,
            IsMonster = true, MaxHP = 42000, CurrentHP = 30837, Conducta = (9052, 1) };
        fight.AddPlayer(player);
        fight.AddMonster(boss);
        fight.StartFight();
        await FightHandler.AplicarEfectosAsync(null, fight, boss, 9047, 1, boss,
            EffectEngine.AlLanzar, boss.CellId);
        var hook = Assert.Single(boss.Buffs.ActiveSpells, h => h.Hechizo == 25127 && h.Grado == 2);
        Assert.True(hook.Vivo(fight.RoundNumber + 4));
        boss.Buffs.BarrerEnganches(fight.RoundNumber + 4);
        boss.CurrentHP = 19562;
        await FightHandler.DispararAsync(null, fight, boss, "TR25124");
        Assert.True(boss.Buffs.TieneEstado(555));
        Assert.Contains(boss.Buffs.ActiveSpells, h => h.Hechizo == 9048 && h.Grado == 2);
    }

    [Fact]
    public void Lacame_needs_the_expired_blood_state_before_spending_it()
    {
        var fight = new FightInstance(7, 178520066);
        var player = new Fighter { Id = 1, CellId = 410, MaxHP = 1000, CurrentHP = 1000 };
        var vampire = new Fighter { Id = -1, CellId = 424, MonsterId = 4954, IsMonster = true, MaxHP = 5300, CurrentHP = 5300 };
        fight.AddPlayer(player);
        fight.AddMonster(vampire);
        Assert.Equal(553, MonsterSpellGates.StateFor(8951));
        Assert.False(MonsterSpellGates.Open(fight, vampire, 8951));
        player.Buffs.PonerEstado(552);
        Assert.False(MonsterSpellGates.Open(fight, vampire, 8951));
        Assert.True(MonsterSpellGates.Open(fight, vampire, 8954));
        player.Buffs.PonerEstado(553);
        Assert.True(MonsterSpellGates.Open(fight, vampire, 8951));
        Assert.False(MonsterSpellGates.Open(fight, vampire, 8954));
    }

    [Fact]
    public void The_egg_draws_one_family_and_renews_a_live_brood_every_eight_turns()
    {
        for (int round = 1; round <= 17; round++)
            Assert.Equal(round is 1 or 9 or 17, FightHandler.EggHatches(round));
        foreach (var (monster, grade) in new[] { (4404, 1), (4408, 2), (4412, 3), (4416, 4) })
            for (int g = 1; g <= 4; g++)
                Assert.Equal(g == grade, FightHandler.ArakneFamily(monster, g));
    }

    [Theory]
    [InlineData(278)]
    [InlineData(277)]
    [InlineData(276)]
    [InlineData(341)]
    public void The_tomb_needs_all_four_distinct_steles(int last)
    {
        var fight = new FightInstance(7, 163840002);
        var tomb = new Fighter { Id = -1, MonsterId = 4383, IsMonster = true, CurrentHP = 4800, CellId = 342 };
        fight.AddMonster(tomb);
        foreach (var state in new[] { 278, 277, 276, 341 })
            if (state != last) tomb.Buffs.PonerEstado(state);
        Assert.False(FightHandler.RoyalTombReleased(fight));
        tomb.Buffs.PonerEstado(last);
        Assert.True(FightHandler.RoyalTombReleased(fight));
        fight.RoleplayMapId = 163841026;
        Assert.False(FightHandler.RoyalTombReleased(fight));
    }
}
