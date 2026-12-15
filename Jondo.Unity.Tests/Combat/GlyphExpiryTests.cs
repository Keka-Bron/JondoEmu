using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A glyph whose time is up goes at its owner's turn start, its jwe 310 inside an action
    /// sequence. Sent loose, between the expired buffs' jwi and the next jto, the 3.6 client
    /// swallowed it: a Feca's glyphs stayed painted on the board after they had dropped.
    /// </summary>
    public class GlyphExpiryTests
    {
        private const long Feca = 54000000031;

        [Fact]
        public async Task An_expired_glyph_goes_inside_an_action_sequence()
        {
            var feca = new Fighter { Id = Feca, Breed = 1, CellId = 300, Level = 60, CurrentHP = 500, MaxHP = 500, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3 };
            var fight = new FightInstance(98766, 0);
            fight.AddPlayer(feca);
            fight.Glifos.Add(new Glifo(Feca, new[] { 314, 315 }, 12996, 1, 0xCA1330, fight.RoundNumber, "A",
                                       Disparo.AlEmpezarElTurno) { Id = 1 });

            await using var wire = await PortalTests.Wire.Open(Feca);
            await FightHandler.QuitarLosGlifosCaducadosAsync(fight, feca);
            var frames = (await wire.Drain()).Select(f => f.Op).ToList();

            Assert.Empty(fight.Glifos);
            int gone = frames.IndexOf("jwe");
            Assert.True(gone > 0, string.Join(" ", frames));
            Assert.Equal("jto", frames[gone - 1]);
            Assert.Equal("jwi", frames[gone + 1]);
        }

        /// <summary>
        /// The quarry of Astrub [8,-19]: the Gremóguiz dies with its trap 10236 on the ground. Its foe never
        /// saw the trap, and an empty sequence closed in the dead monster's name stopped his client for good.
        /// </summary>
        [Theory]
        [InlineData(false, "jto jwe jwi")]
        [InlineData(true, "")]
        public async Task A_dead_monsters_mark_is_told_gone_only_to_who_knew_it(bool hidden, string expected)
        {
            var (fight, _) = AgainstAMonster();
            var mark = Trap(fight, -1, hidden, FightInstance.Rojos);

            await using var wire = await PortalTests.Wire.Open(Feca);
            fight.Buscar(-1).CurrentHP = 0;
            await FightHandler.MarksGoneAsync(fight, fight.Buscar(-1), new[] { mark });

            Assert.Equal(expected, string.Join(" ", (await wire.Drain()).Select(f => f.Op)));
            Assert.True(mark.QuitadaAvisada);
        }

        [Theory]
        [InlineData(Feca, FightInstance.Azules, "jto jwe jwi")]
        [InlineData(-1, FightInstance.Rojos, "")]
        public async Task A_hidden_trap_whose_time_is_up_is_told_to_its_owners_side_alone(long owner, int side, string expected)
        {
            var (fight, feca) = AgainstAMonster();
            Trap(fight, owner, hidden: true, side);

            await using var wire = await PortalTests.Wire.Open(Feca);
            await FightHandler.QuitarLosGlifosCaducadosAsync(fight, fight.Buscar(owner));

            Assert.Empty(fight.Glifos);
            Assert.Equal(expected, string.Join(" ", (await wire.Drain()).Select(f => f.Op)));
        }

        private static (FightInstance Fight, Fighter Feca) AgainstAMonster()
        {
            var feca = new Fighter { Id = Feca, Breed = 1, CellId = 300, Level = 60, CurrentHP = 500, MaxHP = 500, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3 };
            var fight = new FightInstance(98767, 0);
            fight.AddPlayer(feca);
            fight.AddMonster(new Fighter { Id = -1, IsMonster = true, MonsterId = 5230, CellId = 330, CurrentHP = 50, MaxHP = 50 });
            return (fight, feca);
        }

        private static Glifo Trap(FightInstance fight, long owner, bool hidden, int side)
        {
            var trap = new Glifo(owner, new[] { 314 }, 10236, 2, 0, fight.RoundNumber, "A", Disparo.AlPisarYAlEmpezar)
                { Id = 2, Tipo = 400, Centro = 314, SoloParaSuBando = hidden, OwnerSide = hidden ? side : -1 };
            fight.Glifos.Add(trap);
            return trap;
        }
    }
}
