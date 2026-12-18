using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A Huppermage's spell (13723) lays a rune under its target and changes places with it, so the
    /// same spell lays the rune and steps on it. The client draws the rune when it plays the spell:
    /// told before that of a sequence of the rune's own, client 3.8 found nothing to play in it and
    /// waited for ever. The rune goes off inside the spell's sequence; stepped on later, in its own.
    /// </summary>
    public class RuneUnderItsOwnSpellTests
    {
        private const long Mage = 54000000083, Foe = 54000000084;
        private const int LaysAndSwaps = 13723;

        [Fact]
        public async Task A_rune_stepped_on_by_the_spell_that_lays_it_opens_no_sequence_of_its_own()
        {
            var fight = new FightInstance(Mage, 1);
            var mage = new Fighter { Id = Mage, Breed = 17, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6 };
            var foe = new Fighter { Id = Foe, Breed = 8, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6 };
            fight.AddPlayer(mage); fight.AddOpponent(foe);
            var (x, y) = MapGeometry.CellToPoint(300);
            mage.CellId = 300;
            foe.CellId = MapGeometry.PointToCell(x + 2, y);
            int rune = foe.CellId;
            await using var wire = await PortalTests.Wire.Open(Mage);

            await FightHandler.InASequenceAsync(fight, Mage, () => FightHandler.CastEffectsAsync(null, fight, mage, LaysAndSwaps, 1, foe, foe.CellId, false,
                EffectEngine.EfectosSorteados(LaysAndSwaps, 1, false)));
            var told = await wire.DrainEvents();
            Assert.Equal(rune, mage.CellId);
            Assert.Contains(told, e => e is Game.GameActionFightEvent { Payload: Game.FightActionCaseMarkCells });
            Assert.Contains(told, e => e is Game.GameActionFightEvent { Payload: Game.FightActionCaseTriggerGlyphTrap });
            Assert.DoesNotContain(told, e => e is Game.SequenceStartEvent { SequenceType: Game.SequenceType.GlyphTrap });

            await FightHandler.DispararLosGlifosAsync(wire.Session.Stream, fight, mage, alPisar: true, skipWalls: true);
            told = await wire.DrainEvents();
            Assert.Contains(told, e => e is Game.SequenceStartEvent { SequenceType: Game.SequenceType.GlyphTrap });
        }
    }
}
