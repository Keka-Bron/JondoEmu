using System.Collections.Generic;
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
    /// The Glass Crackler (5414) of «The Sword in the Rock» (2035). Dofus pour les noobs («L'épée du
    /// rocher»): he boosts himself with 666 shield points a turn, taking them off him raises his
    /// number, and he splits; once every one of them is at the last number they kill each other.
    /// His numbers are the states 903 to 907 of his behaviour (11703).
    /// </summary>
    [Collection("MapManager")]
    public class GlassCracklerTests
    {
        private const int Crackler = 5414, Behaviour = 11703, MendTheLast = 11805, Shield = 666, FirstNumber = 903, LastNumber = 907;

        private static async Task<(FightInstance Fight, Fighter Player, Fighter Crackler)> Begin()
        {
            var fight = new FightInstance(1, 990_005_414);
            var crackler = new Fighter
            {
                Id = -1, Name = "Crackler", IsMonster = true, TeamId = 1, CellId = 300, Level = 120, MonsterId = Crackler,
                MaxHP = 100000, CurrentHP = 100000, MaxAP = 10, CurrentAP = 10, MaxMP = 5, CurrentMP = 5,
            };
            var player = new Fighter
            {
                Id = 9_975_414, Name = "P", TeamId = 0, Level = 200, MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12,
                MaxMP = 6, CurrentMP = 6, Breed = 8,
                CellId = Enumerable.Range(0, MapGeometry.MaxCells).First(c => MapGeometry.Distance(300, c) == 5),
            };
            fight.AddPlayer(player); fight.AddMonster(crackler);
            fight.StartFight();
            crackler.Conducta = (Behaviour, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, crackler);
            return (fight, player, crackler);
        }

        private static List<int> Numbers(Fighter crackler)
            => Enumerable.Range(FirstNumber, LastNumber - FirstNumber + 1).Where(s => crackler.Buffs.TieneEstado(s)).ToList();

        private static List<Fighter> Standing(FightInstance fight)
            => fight.Bando(FightInstance.Rojos).Where(f => f.IsAlive && f.MonsterId == Crackler).ToList();

        /// <summary>A blow of so much and no more, whatever he resists.</summary>
        private static Task Strike(FightInstance fight, Fighter player, Fighter crackler, int damage)
            => FightHandler.CastEffectsAsync(null, fight, player, 31110, 1, crackler, crackler.CellId, false, new List<SpellEffect>
            {
                new SpellEffect { EffectId = 144, EffectUid = 900_144, DiceNum = damage, TargetMask = "A", Triggers = "I" },
            });

        [Fact]
        public async Task He_begins_with_the_first_number_and_his_shield()
        {
            var (_, _, crackler) = await Begin();
            Assert.Equal(new[] { FirstNumber }, Numbers(crackler));
            Assert.Equal(Shield, crackler.PuntosDeEscudo);
        }

        [Fact]
        public async Task A_blow_the_shield_stops_changes_nothing()
        {
            var (fight, player, crackler) = await Begin();
            await Strike(fight, player, crackler, Shield - 66);
            Assert.Equal(new[] { FirstNumber }, Numbers(crackler));
            Assert.Single(Standing(fight));
        }

        /// <summary>Four shields broken on him: 5, and a copy left behind at each number, as the guide's picture shows them.</summary>
        [Fact]
        public async Task Each_broken_shield_raises_him_and_leaves_one_copy_with_one_number()
        {
            var (fight, player, crackler) = await Begin();
            for (int number = FirstNumber + 1; number <= LastNumber - 1; number++)
            {
                var before = Standing(fight);
                await Strike(fight, player, crackler, Shield + 34);
                Assert.Equal(new[] { number }, Numbers(crackler));
                var born = Standing(fight).Except(before).ToList();
                Assert.Equal(new[] { number }, Numbers(Assert.Single(born)));
            }
        }

        /// <summary>A copy splits as he does: the first number is for who is nobody's summon («c,*m»).</summary>
        [Fact]
        public async Task A_copy_splits_into_one_more_and_keeps_one_number()
        {
            var (fight, player, crackler) = await Begin();
            await Strike(fight, player, crackler, Shield + 34);
            var copy = Assert.Single(Standing(fight), f => f != crackler);
            await Strike(fight, player, copy, Shield + 34);
            Assert.Equal(new[] { FirstNumber + 2 }, Numbers(copy));
            Assert.Equal(3, Standing(fight).Count);
            Assert.All(Standing(fight), f => Assert.Single(Numbers(f)));
        }

        [Fact]
        public async Task At_the_last_number_nothing_hurts_him()
        {
            var (fight, player, crackler) = await Begin();
            for (int i = 0; i < 4; i++) await Strike(fight, player, crackler, Shield + 34);
            Assert.Equal(new[] { LastNumber }, Numbers(crackler));
            Assert.True(crackler.Buffs.TieneEstado(56));
        }

        private static Task Mend(FightInstance fight, Fighter caster, Fighter target)
            => FightHandler.CastEffectsAsync(null, fight, caster, MendTheLast, 1, target, target.CellId, false,
                                             EffectEngine.EfectosSorteados(MendTheLast, 1, false));

        /// <summary>The original and one copy, both at the last number: whoever mends whom, nobody is left.</summary>
        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 0)]
        [InlineData(true, 1)]
        [InlineData(false, 1)]
        public async Task The_last_two_kill_each_other(bool theOriginalMends, int others)
        {
            var (fight, player, crackler) = await Begin();
            for (int i = 0; i < 4; i++) await Strike(fight, player, crackler, Shield + 34);
            var copies = Standing(fight).Where(f => f != crackler).OrderByDescending(f => Numbers(f).Single()).ToList();
            await Strike(fight, player, copies[0], Shield + 34);
            foreach (var spare in copies.Skip(1 + others)) spare.CurrentHP = 0;
            if (others == 1)
            {
                // A third one at the last number keeps the survivor of the first mending alive.
                await Strike(fight, player, copies[1], Shield + 34);
                await Strike(fight, player, copies[1], Shield + 34);
                foreach (var born in Standing(fight).Where(f => f != crackler && !copies.Contains(f))) born.CurrentHP = 0;
                await Mend(fight, crackler, copies[1]);
                Assert.Equal(new[] { crackler, copies[0] }, Standing(fight));
            }
            await (theOriginalMends ? Mend(fight, crackler, copies[0]) : Mend(fight, copies[0], crackler));
            Assert.Empty(Standing(fight));
        }
    }
}
