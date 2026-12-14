using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Dominio de Invocaciones: on from the fight's start (its initial spell 21976), it hands the
    /// owner's «maîtrisable» summons to him; cast, it lets them play on their own; cast again, it
    /// takes them back. Every summon was its owner's whatever the spell said.
    /// </summary>
    [Collection("MapManager")]
    public class SummonMasteryTests
    {
        private const int Initial = 21976, Mastery = 18646, Bouftou = 31116;

        [Theory]
        [InlineData(Mastery, false)]
        [InlineData(Summons.SummonFreedom, true)]
        public async Task The_spell_switches_who_plays_the_bouftou(int spell, bool autonomousAtStart)
        {
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            MobSpawnManager.EnsureMonsterData();
            var fight = new FightInstance(9_999_802, 0);
            var osamodas = new Fighter
            {
                Id = 7501, Breed = 2, TeamId = 0, CellId = 300, MaxHP = 2000, CurrentHP = 2000, Level = 200,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, MastersSummons = true,
            };
            var foe = new Fighter { Id = -1, TeamId = 1, CellId = 400, MaxHP = 2000, CurrentHP = 2000, Level = 200, IsMonster = true };
            fight.AddPlayer(osamodas);
            fight.AddMonster(foe);
            fight.StartFight();

            var initialSpells = ClassPassives.ForFight(osamodas.Breed, new[] { (spell, 1) }, osamodas.Level);
            Assert.Equal(!autonomousAtStart, initialSpells.Any(s => s.Item1 == Initial));
            if (!autonomousAtStart)
            {
                osamodas.Buffs.PonerActitud(Initial);
                await FightHandler.AplicarEfectosAsync(null, fight, osamodas, Initial, 1, osamodas,
                                                       EffectEngine.AlLanzar, osamodas.CellId, armar: false);
            }

            int cell = MapGeometry.GetNeighbors(osamodas.CellId).First();
            await Cast(fight, osamodas, Bouftou, 3, cell);
            var bouftou = fight.Azul.Concat(fight.Rojo).Single(f => f != null && f.EsInvocado && f.IsAlive);
            Assert.True(bouftou.Dominable);
            Assert.Equal(autonomousAtStart, bouftou.PlaysOnItsOwn);
            if (autonomousAtStart)
                await Cast(fight, osamodas, spell, 1, osamodas.CellId);
            Assert.False(bouftou.PlaysOnItsOwn);

            // The summon must receive its spell bar as soon as the owner takes control.
            await using (var wire = await PortalTests.Wire.Open(osamodas.Id))
            {
                await FightHandler.HandOverWhatBecameHisAsync(fight);
                Assert.Contains(await wire.Drain(), f => f.Op == "jyy");
            }

            await Cast(fight, osamodas, spell, 1, osamodas.CellId);
            Assert.True(bouftou.PlaysOnItsOwn);
            await Cast(fight, osamodas, spell, 1, osamodas.CellId);
            Assert.False(bouftou.PlaysOnItsOwn);
        }

        [Theory]
        [InlineData(8019, FightInstance.Azules)]
        [InlineData(8020, FightInstance.Rojos)]
        public async Task The_trial_ends_when_either_trainers_fish_dies(int monsterId, int winner)
        {
            var fight = new FightInstance(9_999_803, 190055682);
            var player = new Fighter { Id = 7501, TeamId = FightInstance.Azules, IncarnatedMonster = 8022 };
            var marissa = new Fighter { Id = -1, TeamId = FightInstance.Rojos, MonsterId = 8021, IsMonster = true };
            fight.AddPlayer(player);
            fight.AddMonster(marissa);

            var owner = monsterId == 8019 ? marissa : player;
            var fish = new Fighter { Id = -2, TeamId = owner.TeamId, Invocador = owner.Id, MonsterId = monsterId };
            await FightHandler.CaenSusInvocadosAsync(null, fight, fish);

            Assert.Equal(winner, fight.WonByEffect);
        }

        private static Task Cast(FightInstance fight, Fighter caster, int spell, int grade, int cell)
        {
            var target = fight.Azul.Concat(fight.Rojo).FirstOrDefault(f => f != null && f.IsAlive && f.CellId == cell);
            return FightHandler.CastEffectsAsync(null, fight, caster, spell, grade, target, cell, false,
                                                 EffectEngine.EfectosSorteados(spell, grade, false));
        }
    }
}
