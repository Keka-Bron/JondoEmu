using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Esprit de contagion of quests 1621 and 2408 (6661) is invulnerable until two Germildiou
    /// (6660) fall within a turn: «quand vous éliminez un Germildiou, il applique l'état Bouillie
    /// bordelaise pour 1 tour à l'Esprit de Contagion. Si un autre Germildiou est éliminé alors que
    /// l'Esprit de Contagion possède l'état Bouillie Bordelaise, il devient vulnérable pour 2 tours»
    /// (Dofus pour les noobs).
    /// </summary>
    [Collection("MapManager")]
    public class ContagionSpiritTests
    {
        private const int Spirit = 6661, Germ = 6660, SpiritsOwn = 19924, GermsOwn = 19932, Slurry = 2385, Invulnerable = 56;

        private static Fighter Monster(long id, int monsterId, int cell) => new()
        {
            Id = id, Name = "M", IsMonster = true, CellId = cell, Level = 190, MaxHP = 8200, CurrentHP = 8200,
            TeamId = 1, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, MonsterId = monsterId,
        };

        private static async Task<(FightInstance Fight, Fighter Person, Fighter Boss, Fighter[] Germs)> StandAsync(int germs)
        {
            var person = new Fighter
            {
                Id = 9_970_921, Name = "P", CellId = 200, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var boss = Monster(-1, Spirit, 300);
            var others = Enumerable.Range(0, germs).Select(i => Monster(-2 - i, Germ, 400 + 2 * i)).ToArray();
            var fight = new FightInstance(Spirit, 990_006_661);
            fight.AddPlayer(person);
            fight.AddMonster(boss);
            foreach (var germ in others) fight.AddMonster(germ);
            ExpeditionModifiers.Give(fight, new ExpeditionModifiers.Modifier(1, Spirit, SpiritsOwn, "spirit"), new[] { Spirit });
            ExpeditionModifiers.Give(fight, new ExpeditionModifiers.Modifier(2, Germ, GermsOwn, "germ"), new[] { Germ });
            fight.StartFight();
            await FightHandler.AplicarEfectosAsync(null, fight, boss, SpiritsOwn, 1, boss, EffectEngine.AlLanzar, boss.CellId, armar: false);
            return (fight, person, boss, others);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(4)]
        public async Task Two_germs_in_a_turn_lay_him_open_and_one_does_not(int germs)
        {
            if (!SpellEffects.De(GermsOwn, 2).Any(row => row.Value == Slurry)) return;   // no spell data
            var (fight, person, boss, others) = await StandAsync(germs);
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));

            await FightHandler.TestKillAsync(null, fight, others[0], person);
            Assert.True(boss.Buffs.TieneEstado(Slurry));
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));

            await FightHandler.TestKillAsync(null, fight, others[1], person);
            Assert.False(boss.Buffs.TieneEstado(Invulnerable));
            // Bouillie bordelaise still holds when his own turn comes, so it does not close him again.
            await FightHandler.TurnStartHooksAsync(null, fight, boss, null);
            Assert.False(boss.Buffs.TieneEstado(Invulnerable));
        }

        [Fact]
        public async Task A_germ_that_falls_too_late_starts_the_count_again()
        {
            if (!SpellEffects.De(GermsOwn, 2).Any(row => row.Value == Slurry)) return;   // no spell data
            var (fight, person, boss, others) = await StandAsync(4);
            await FightHandler.TestKillAsync(null, fight, others[0], person);
            boss.Buffs.QuitarEstado(Slurry);   // its turn is over
            await FightHandler.TestKillAsync(null, fight, others[1], person);
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));
            Assert.True(boss.Buffs.TieneEstado(Slurry));
        }
    }
}
