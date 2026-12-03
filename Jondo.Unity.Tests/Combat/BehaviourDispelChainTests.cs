using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Peki Garou (6382) behaves by 17280, which chains 17298: its grade 1 makes him
    /// invulnerable (56) and arms a TB hook on grade 2 and an EON2077 hook on grade 4. Grade 2's
    /// 1017 under "H" is a ring, C63 from 9: only an enemy character 9 cells away or more casts
    /// grade 3 back at him -- state 2022 and invisibility. Grade 4 (406 on 17298, "c,E2022") then
    /// takes all of that off once the Kitsunebi flame (17527) gives him 2077. «Il possède un sort
    /// pour se rendre invisible si vous êtes trop loin de lui» and «la flamme n'avait aucun effet
    /// lorsque le Péki était visible» (Dofus pour les noobs, «Requiem pour un Yokai»).
    /// </summary>
    [Collection("MapManager")]
    public class BehaviourDispelChainTests
    {
        private const int Peki = 6382, Behaviour = 17280, Chained = 17298, Flame = 6461, FlameSpell = 17527;
        private const int Invulnerable = 56, FarState = 2022, FlameState = 2077, Invisibility = 150;
        private const long Map = 209458186;
        private const int PekiCell = 366;

        private static async Task<(FightInstance Fight, Fighter Boss, Fighter Player)> StartAsync(int playerCell)
        {
            var boss = new Fighter
            {
                Id = -1, TeamId = 1, CellId = PekiCell, IsMonster = true, MonsterId = Peki, Level = 170,
                MaxHP = 8400, CurrentHP = 8400, MaxAP = 11, CurrentAP = 11, MaxMP = 10, CurrentMP = 10,
            };
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = playerCell, MaxHP = 5000, CurrentHP = 5000, Level = 200,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var fight = new FightInstance(990_006_382, Map);
            fight.AddPlayer(player);
            fight.AddOpponent(boss);
            fight.StartFight();

            boss.Conducta = (Behaviour, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            while (fight.CurrentFighter != boss) fight.NextTurn();
            await FightHandler.EngancheAsync(null, fight, boss, EffectEngine.AlEmpezarElTurno);
            return (fight, boss, player);
        }

        /// <summary>The flame summoned two cells from him, casting its grade 2 as its TB hook does.</summary>
        private static async Task FlameNextToHimAsync(FightInstance fight, Fighter boss, Fighter player)
        {
            int cell = MapGeometry.GetNeighbors(boss.CellId)
                .SelectMany(MapGeometry.GetNeighbors)
                .First(c => MapGeometry.Distance(c, boss.CellId) == 2 && c != player.CellId);
            var flame = new Fighter
            {
                Id = -2, CellId = cell, IsMonster = true, MonsterId = Flame, Level = 1,
                MaxHP = 1, CurrentHP = 1, MaxAP = 0, MaxMP = 0,
            };
            fight.Invocar(flame, player);
            await FightHandler.AplicarEfectosAsync(null, fight, flame, FlameSpell, 2, flame,
                                                   EffectEngine.AlLanzar, flame.CellId);
        }

        private static bool HasEffect(Fighter f, int effect) => f.Buffs.Puestos.Any(b => b.EffectId == effect);

        private static int CellAtLeast(int from, int distance)
            => Enumerable.Range(0, 560).First(c => MapGeometry.Distance(from, c) >= distance
                                                   && MapGeometry.Distance(from, c) <= distance + 2);

        [Fact]
        public async Task Close_to_him_he_stays_visible_and_the_flame_lifts_nothing()
        {
            if (!SpellEffects.De(Chained, 2).Any(row => row.EffectId == 1017)) return;   // no spell data
            var (fight, boss, player) = await StartAsync(MapGeometry.GetNeighbors(PekiCell).First());

            Assert.False(boss.Buffs.TieneEstado(FarState));
            Assert.False(HasEffect(boss, Invisibility));

            await FlameNextToHimAsync(fight, boss, player);
            Assert.True(boss.Buffs.TieneEstado(FlameState));
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));
        }

        [Fact]
        public async Task Far_from_him_he_turns_invisible_and_the_flame_makes_him_vulnerable()
        {
            if (!SpellEffects.De(Chained, 2).Any(row => row.EffectId == 1017)) return;   // no spell data
            var (fight, boss, player) = await StartAsync(CellAtLeast(PekiCell, 9));

            Assert.True(boss.Buffs.TieneEstado(FarState));
            Assert.True(HasEffect(boss, Invisibility));
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));

            await FlameNextToHimAsync(fight, boss, player);
            Assert.False(boss.Buffs.TieneEstado(Invulnerable));
            Assert.False(boss.Buffs.TieneEstado(FarState));
            Assert.False(HasEffect(boss, Invisibility));
            Assert.DoesNotContain(boss.Buffs.Puestos, b => b.HechizoOrigen == Chained);
        }
    }
}
