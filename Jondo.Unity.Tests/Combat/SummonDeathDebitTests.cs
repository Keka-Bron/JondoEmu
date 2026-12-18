using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public sealed class SummonDeathDebitTests
{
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
