using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// «Cambia el comportamiento del monstruo» (2188): the Osavora herds start Apático (31049,
    /// behaviour 5) and cast nothing until they are alerted (Alertado, 31304, takes Apático's
    /// effects off them), as «Dans l'état Apathique, ils ne peuvent pas utiliser leurs sorts»
    /// (Dofus pour les noobs, Breuil du Vénérable).
    /// </summary>
    [Collection("MapManager")]
    public class MonsterBehaviourTests
    {
        private const int Apathetic = 31049, Alerted = 31304;

        private static Fighter Herd(long id, int cell) => new()
        {
            Id = id, TeamId = 1, CellId = cell, MaxHP = 5000, CurrentHP = 5000, Level = 190,
            IsMonster = true, MonsterId = 8042, MaxAP = 10, CurrentAP = 10, MaxMP = 5, CurrentMP = 5,
        };

        [Fact]
        public void An_apathetic_herd_beast_casts_nothing_until_it_is_alerted()
        {
            if (SpellEffects.De(Apathetic, 2).Count == 0 || SpellEffects.De(Alerted, 1).Count == 0) return;
            var fight = new FightInstance(1, 1);
            var beast = Herd(-1, 290);
            var neighbour = Herd(-2, 291);
            fight.AddPlayer(new Fighter { Id = 10, TeamId = 0, CellId = 100, MaxHP = 5000, CurrentHP = 5000, Level = 200 });
            fight.AddMonster(beast); fight.AddMonster(neighbour);
            fight.StartFight();
            int round = fight.RoundNumber;

            Assert.True(MonsterBehaviours.MayCast(beast));
            EffectEngine.Resolver(fight, beast, Apathetic, 2, beast, EffectEngine.AlLanzar, round, celdaApuntada: beast.CellId);
            Assert.Equal(MonsterBehaviours.Apathetic, MonsterBehaviours.Of(beast));
            Assert.False(MonsterBehaviours.MayCast(beast));

            // A herd beast beside it is hurt: the alert spreads and takes the apathy off.
            EffectEngine.Resolver(fight, neighbour, Alerted, 1, neighbour, EffectEngine.AlLanzar, round,
                                                 celdaApuntada: neighbour.CellId);
            Assert.True(MonsterBehaviours.MayCast(beast));
        }

    }
}
