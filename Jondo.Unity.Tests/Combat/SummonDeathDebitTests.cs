using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public sealed class SummonDeathDebitTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Arm_damage_sees_the_state_at_the_blow_before_its_own_cleanup(bool disable)
    {
        const int spell = 19835;
        var boss = new Fighter { Id = -1, MonsterId = 6654, TeamId = 1, CellId = 330, MaxHP = 10000, CurrentHP = 10000, IsMonster = true };
        var arm = new Fighter { Id = -2, MonsterId = 6689, TeamId = 1, CellId = 331, MaxHP = 300, CurrentHP = 300, IsMonster = true, Invocador = boss.Id };
        var fight = new FightInstance(1, 1);
        fight.AddPlayer(new Fighter { Id = 1, TeamId = 0, CellId = 315, MaxHP = 1000, CurrentHP = 1000 });
        fight.AddMonster(boss);
        fight.AddMonster(arm);
        boss.Buffs.PonerEstado(56);

        var rows = new List<SpellEffect>();
        if (disable)
            rows.Add(new SpellEffect { EffectId = EffectSupport.DisableState, Value = 56, Duration = 1, TargetMask = "a,F6654" });
        rows.Add(new SpellEffect { EffectId = 100, DiceNum = 136, TargetMask = "a,A,F6654" });
        rows.Add(new SpellEffect { EffectId = EffectSupport.RemoveSpellEffects, Value = spell, TargetMask = "a,F6654" });
        var blow = Assert.Single(EffectEngine.Resolver(fight, arm, spell, 1, boss,
            EffectEngine.AlLanzar, 1, hondo: 1, celdaApuntada: boss.CellId,
            efectosSorteados: rows, soloAlObjetivo: true), result => result.NestedDamage);
        Assert.Equal(disable, blow.IgnoreReappliedShield);
        Assert.True(SpellStates.IsInvulnerable(boss));
        await FightHandler.UnGolpeAsync(null, fight, arm, spell, blow.Efecto, blow.DamageElement,
            boss, 136, 0, false, ignoreReappliedShield: blow.IgnoreReappliedShield);
        Assert.Equal(disable, boss.CurrentHP < boss.MaxHP);
        Assert.True(SpellStates.IsInvulnerable(boss));
    }

    [Theory]
    [InlineData(true, 700)]
    [InlineData(false, 1000)]
    public async Task Scripted_death_debit_uses_full_summon_health_only_during_its_shield_gap(
        bool removesShield, int expectedHealth)
    {
        const int invulnerability = 56;
        var player = new Fighter { Id = 1, TeamId = 0, CellId = 315, MaxHP = 1000, CurrentHP = 1000 };
        var owner = new Fighter { Id = -1, TeamId = 1, CellId = 330, MaxHP = 1000, CurrentHP = 1000, IsMonster = true };
        var summon = new Fighter
        {
            Id = -2, TeamId = 1, CellId = 331, MaxHP = 300, CurrentHP = 300,
            IsMonster = true, Invocador = owner.Id, Muriendo = true,
        };
        var fight = new FightInstance(1, 1);
        fight.AddPlayer(player);
        fight.AddMonster(owner);
        fight.AddMonster(summon);
        owner.Buffs.PonerEstado(invulnerability);

        var effects = new List<SpellEffect>();
        if (removesShield)
            effects.Add(new SpellEffect { EffectId = EffectSupport.RemoveState, Value = invulnerability, TargetMask = "a" });
        effects.Add(new SpellEffect { EffectId = 275, DiceNum = 100, TargetMask = "a" });
        effects.Add(new SpellEffect { EffectId = EffectSupport.AddState, Value = invulnerability, Duration = -1, TargetMask = "a" });

        var debit = Assert.Single(EffectEngine.Resolver(fight, summon, 1, 1, owner,
            EffectEngine.AlLanzar, 1, hondo: 1, celdaApuntada: owner.CellId,
            efectosSorteados: effects, soloAlObjetivo: true), result => result.NestedDamage);
        Assert.Equal(removesShield, debit.IgnoreReappliedShield);
        Assert.True(SpellStates.IsInvulnerable(owner));

        await FightHandler.UnGolpeAsync(null, fight, summon, 1, debit.Efecto, debit.DamageElement,
            owner, 100, 0, false, ignoreReappliedShield: debit.IgnoreReappliedShield);
        Assert.Equal(expectedHealth, owner.CurrentHP);
        Assert.True(SpellStates.IsInvulnerable(owner));

        await FightHandler.UnGolpeAsync(null, fight, player, 1, new SpellEffect { EffectId = 144 },
            0, owner, 100, 0, false);
        Assert.Equal(expectedHealth, owner.CurrentHP);
    }
}
