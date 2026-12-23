using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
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
    /// The Tierradala forge's yokai (6570, passive 18789): a threshold of 1 HP with nobody waiting
    /// to see it crossed, so it holds for the whole fight; each blow heals 150 % of the life it
    /// really took (18798, effect 2020) and full life kills it (18790, 141).
    /// </summary>
    [Collection("MapManager")]
    public class YokaiThresholdTests
    {
        private static readonly ConcurrentDictionary<long, FightInstance> Active =
            (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        private static async Task<(FightInstance fight, Fighter player, Fighter yokai)> SceneAsync(int passive = 18789)
        {
            const long map = 183768074;
            if (!MapManager.WalkableCells.ContainsKey(map)) MapManager.Initialize();
            var walk = MapManager.WalkableCells[map].OrderBy(c => c).ToList();
            int pc = walk[walk.Count / 2];
            int yc = walk.First(c => MapGeometry.Distance(pc, c) == 3);
            var player = new Fighter
            {
                Id = 53000000042, Name = "P", CellId = pc, Level = 200, MaxHP = 3000, CurrentHP = 3000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = 1000,
            };
            var yokai = new Fighter
            {
                Id = -1, Name = "Y", IsMonster = true, CellId = yc, Level = 150, MaxHP = 2700, CurrentHP = 2700,
                MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, MonsterId = 6570, Initiative = 1,
            };
            var fight = new FightInstance(53000000042, map);
            fight.AddPlayer(player);
            fight.AddMonster(yokai);
            player.CellId = pc;
            yokai.CellId = yc;
            Active[fight.FightId] = fight;
            fight.StartFight();
            yokai.Buffs.PonerActitud(passive);
            await FightHandler.AplicarEfectosAsync(null, fight, yokai, passive, 1, yokai, EffectEngine.AlLanzar,
                                                   yokai.CellId, armar: false, conducta: true);
            return (fight, player, yokai);
        }

        private static Task Hit(FightInstance fight, Fighter player, Fighter who, int damage)
            => FightHandler.UnGolpeAsync(null, fight, player, 32445,
                                         SpellEffects.De(32445, 1).First(e => e.EffectId == 99), 2, who, damage, 0, false);

        [Fact]
        public async Task It_starts_at_one_life_and_a_blow_does_not_kill_it()
        {
            var (fight, player, yokai) = await SceneAsync();
            Assert.Equal(1, yokai.CurrentHP);

            await Hit(fight, player, yokai, 6753);

            Assert.True(yokai.IsAlive);
            Assert.True(yokai.CurrentHP >= 1);
            Assert.True(yokai.CurrentHP < yokai.MaxHP);
        }

        [Fact]
        public async Task A_blow_heals_half_again_the_life_it_really_took()
        {
            var (fight, player, yokai) = await SceneAsync();
            yokai.CurrentHP = 81;

            await Hit(fight, player, yokai, 20);
            int afterSmall = yokai.CurrentHP;
            Assert.True(afterSmall > 81, $"small blow left {afterSmall}");

            yokai.CurrentHP = 81;
            await Hit(fight, player, yokai, 6753);

            // At most 80 life could go (the floor is 1): 150 % of 80 is 120.
            Assert.True(yokai.IsAlive);
            Assert.Equal(1 + 120, yokai.CurrentHP);
        }

        [Fact]
        public async Task Healed_to_full_life_it_dies()
        {
            var (fight, player, yokai) = await SceneAsync();
            yokai.CurrentHP = yokai.MaxHP - 10;

            await Hit(fight, player, yokai, 20);

            Assert.False(yokai.IsAlive);
        }

        /// <summary>
        /// A horseman of the Eliocalypse (21122: 10 %) stays there weakened, state 2662, blow after
        /// blow: he falls only once the four are neutralised, never to a blow.
        /// </summary>
        [Fact]
        public async Task A_threshold_whose_crossing_leaves_a_state_holds_blow_after_blow()
        {
            var (fight, player, horseman) = await SceneAsync(21117);

            await Hit(fight, player, horseman, 2600);
            Assert.Equal(270, horseman.CurrentHP);
            Assert.True(horseman.Buffs.TieneEstado(2662));

            await Hit(fight, player, horseman, 6753);
            Assert.True(horseman.IsAlive);
            Assert.Equal(270, horseman.CurrentHP);
        }

        /// <summary>
        /// One whose crossing leaves no state is a single stop: Slobberpuss's 5 % (30122) puts his
        /// state out (30121, 951), and the next blow takes the life that was left.
        /// </summary>
        [Fact]
        public async Task A_threshold_whose_crossing_leaves_no_state_goes()
        {
            var (fight, player, guardian) = await SceneAsync(30121);

            await Hit(fight, player, guardian, 6753);
            Assert.True(guardian.IsAlive);
            Assert.Equal(135, guardian.CurrentHP);

            await Hit(fight, player, guardian, 6753);
            Assert.False(guardian.IsAlive);
        }
    }
}
