using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A state a 952 holds off sets off nothing on being put, and counts again when the 952 falls:
    /// the Sadida temple's Horlemar of «Quatre contre un», vulnerable (1552) only while no glyph
    /// switches that off.
    /// </summary>
    public sealed class DisabledStateTriggerTests
    {
        private const int Vulnerable = 1552;

        private static Fighter Boss() => new()
        {
            Id = -1, TeamId = 1, CellId = 300, MaxHP = 5000, CurrentHP = 5000, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        private static Buff SwitchOff(int until) =>
            new Buff { EffectId = EffectSupport.DisableState, Estado = Vulnerable, CaducaEnRonda = until };

        [Fact]
        public void A_state_held_off_sets_off_nothing_on_being_put()
        {
            var boss = Boss();
            boss.Buffs.PonerEstado(Vulnerable);
            Assert.False(FightHandler.EstadoApagado(boss, EffectEngine.AlPonerseElEstado(Vulnerable)));

            boss.Buffs.Poner(SwitchOff(3), () => 1);

            Assert.True(boss.Buffs.EstaPuesto(Vulnerable));
            Assert.True(FightHandler.EstadoApagado(boss, EffectEngine.AlPonerseElEstado(Vulnerable)));
            Assert.True(FightHandler.EstadoApagado(boss, EffectEngine.AlActivarseElEstado(Vulnerable)));
            // Its going, and any other state's triggers, are not held back.
            Assert.False(FightHandler.EstadoApagado(boss, EffectEngine.AlQuitarseElEstado(Vulnerable)));
            Assert.False(FightHandler.EstadoApagado(boss, EffectEngine.AlPonerseElEstado(1527)));
        }

        [Fact]
        public void The_fallen_switch_gives_the_state_back()
        {
            var boss = Boss();
            boss.Buffs.PonerEstado(Vulnerable);
            boss.Buffs.Poner(SwitchOff(3), () => 1);

            var fallen = boss.Buffs.Barrer(3);

            Assert.Equal(new[] { EffectEngine.AlPonerseElEstado(Vulnerable), EffectEngine.AlActivarseElEstado(Vulnerable) },
                         FightHandler.EstadosQueVuelven(boss, fallen));
            Assert.False(FightHandler.EstadoApagado(boss, EffectEngine.AlPonerseElEstado(Vulnerable)));
        }

        [Fact]
        public void Nothing_comes_back_while_another_switch_holds_it_or_when_it_is_not_put()
        {
            var boss = Boss();
            boss.Buffs.PonerEstado(Vulnerable);
            boss.Buffs.Poner(SwitchOff(3), () => 1);
            boss.Buffs.Poner(SwitchOff(5), () => 1);

            Assert.Empty(FightHandler.EstadosQueVuelven(boss, boss.Buffs.Barrer(3)));

            var notPut = Boss();
            notPut.Buffs.Poner(SwitchOff(3), () => 1);
            Assert.Empty(FightHandler.EstadosQueVuelven(notPut, notPut.Buffs.Barrer(3)));
        }
    }
}
