using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Sadida temple's Horlemars (5965 and its small ones, «Quatre contre un dofus»): each blow
    /// they take shrinks the glyph around them by one (15021's "792 15057" under D), no more than
    /// twice a turn, and a glyph at radius 0 leaves them in the skull state (1528).
    /// </summary>
    [Collection("MapManager")]
    public class SadidaTempleTests
    {
        private static readonly ConcurrentDictionary<long, FightInstance> Active =
            (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        private static Fighter Character(long id, int cell) => new()
        {
            Id = id, Name = "P" + id, CellId = cell, Level = 200, MaxHP = 3000, CurrentHP = 3000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = 1000,
        };

        private static Fighter Small(long id, int cell) => new()
        {
            Id = id, Name = "M" + id, IsMonster = true, CellId = cell, Level = 150, MaxHP = 2000, CurrentHP = 2000,
            MaxAP = 6, CurrentAP = 6, MaxMP = 0, CurrentMP = 0, MonsterId = 5966, Initiative = 1,
        };

        private static int Radio(Fighter f)
            => Enumerable.Range(1528, 7).Where(f.Buffs.TieneEstado).Select(s => s - 1528).DefaultIfEmpty(-1).Max();

        private static async Task<(FightInstance fight, Fighter player, Fighter a, Fighter b)> SceneAsync()
        {
            const long map = 183768074;
            if (!MapManager.WalkableCells.ContainsKey(map)) MapManager.Initialize();
            var walk = MapManager.WalkableCells[map];
            int pc = walk.OrderBy(c => c).ElementAt(walk.Count / 2);
            int ca = walk.First(c => MapGeometry.Distance(pc, c) == 4);
            int cb = walk.First(c => MapGeometry.Distance(ca, c) == 1 && MapGeometry.Distance(pc, c) >= 3);
            int cm = walk.First(c => MapGeometry.Distance(pc, c) >= 8);
            var player = Character(53000000041, pc);
            var main = Small(-3, cm);
            main.MonsterId = 5965;
            var a = Small(-1, ca);
            var b = Small(-2, cb);
            var fight = new FightInstance(53000000041, map);
            fight.AddPlayer(player);
            fight.AddMonster(main);
            fight.AddMonster(a);
            fight.AddMonster(b);
            player.CellId = pc;
            main.CellId = cm;
            a.CellId = ca;
            b.CellId = cb;
            Active[fight.FightId] = fight;
            fight.StartFight();
            // The big one's starting spell (15010, which casts 15017) hands each of them 15021 and
            // the radius they start at.
            main.Conducta = (15010, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, main);
            return (fight, player, a, b);
        }

        private static Task Hit(FightInstance fight, Fighter player, Fighter who)
            => FightHandler.UnGolpeAsync(null, fight, player, 32445,
                                         SpellEffects.De(32445, 1).First(e => e.EffectId == 99), 2, who, 20, 0, false);

        [Fact]
        public async Task An_area_blow_shrinks_every_glyph_it_reaches()
        {
            var (fight, player, a, b) = await SceneAsync();
            int ra = Radio(a), rb = Radio(b);
            Assert.True(ra > 0, $"radius {ra} attitudes {string.Join(",", a.Buffs.Actitudes)}");

            await Hit(fight, player, a);
            await Hit(fight, player, b);

            Assert.True(a.CurrentHP < a.MaxHP && b.CurrentHP < b.MaxHP);
            Assert.Equal(ra - 1, Radio(a));
            Assert.Equal(rb - 1, Radio(b));
        }

        [Fact]
        public async Task A_real_area_cast_shrinks_every_glyph_it_reaches()
        {
            var (fight, player, a, b) = await SceneAsync();
            int ra = Radio(a), rb = Radio(b);
            Assert.Equal(player, fight.CurrentFighter);
            await using var pipe = await Jondo.Unity.Tests.Economy.ClientPipe.OpenAsync(player.Id, player.Id, fight.MapId, "P");
            pipe.Session.State.CharacterLevel = 200;

            using (SessionContext.Push(pipe.Session))
                await FightHandler.CastAsync(pipe.ToClient, fight, a.CellId, 32445);

            Assert.True(player.CurrentAP < player.MaxAP, "not cast");
            Assert.True(a.CurrentHP < a.MaxHP, "a not hit");
            Assert.True(b.CurrentHP < b.MaxHP, "b not hit");
            Assert.Equal(ra - 1, Radio(a));
            Assert.Equal(rb - 1, Radio(b));
        }

        [Fact]
        public async Task The_shrink_still_works_rounds_later()
        {
            var (fight, player, a, _) = await SceneAsync();
            var hook = a.Buffs.ActiveSpells.First(e => e.Hechizo == 15021);
            Assert.True(hook.CaducaEnRonda < 0, $"15021 falls in round {hook.CaducaEnRonda}");
            int start = fight.RoundNumber;
            while (fight.RoundNumber < start + 3) fight.NextTurn();
            int ra = Radio(a);

            await Hit(fight, player, a);

            Assert.Equal(ra - 1, Radio(a));
        }

        [Fact]
        public async Task At_radius_zero_the_next_blow_kills_a_small_one()
        {
            var (fight, player, a, _) = await SceneAsync();
            for (int turn = 0; turn < 10 && Radio(a) > 0; turn++)
            {
                await Hit(fight, player, a);
                if (Radio(a) > 0) await Hit(fight, player, a);
                fight.NextTurn();
            }
            Assert.Equal(0, Radio(a));
            Assert.True(a.IsAlive);

            await Hit(fight, player, a);

            Assert.False(a.IsAlive);
        }

        [Fact]
        public async Task A_glyph_shrinks_no_more_than_twice_a_turn()
        {
            var (fight, player, a, _) = await SceneAsync();
            int ra = Radio(a);

            for (int i = 0; i < 3; i++) await Hit(fight, player, a);

            Assert.Equal(ra - 2, Radio(a));
        }
    }
}
