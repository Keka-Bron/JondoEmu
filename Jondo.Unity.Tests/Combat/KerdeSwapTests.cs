using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Kèrdes (5412, 5392) struck in melee change places with the nearest of their side: their
    /// behaviour has them cast 10791 on themselves, «8» over the whole board. Dofus pour les noobs
    /// («La fin ou le commencement»): «elle échange de place avec le monstre allié le plus proche».
    /// </summary>
    public class KerdeSwapTests
    {
        private const long DreamBoard = 238685442;
        private const int ChangePlaces = 10791;

        private static Fighter Kerde(long id, int cell) => new()
        {
            Id = id, TeamId = 1, CellId = cell, IsMonster = true, MonsterId = 5412, Level = 200,
            MaxHP = 5500, CurrentHP = 5500, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        [Fact]
        public void The_one_struck_changes_places_with_the_nearest_alone()
        {
            if (SpellEffects.De(ChangePlaces, 1).Count == 0) return;   // no data
            var fight = new FightInstance(9_999_204, DreamBoard, DreamBoard);
            Fighter struck = Kerde(-1, 345), far = Kerde(-3, 227), near = Kerde(-2, 257);
            // The farthest first: the order of the fight is not the order of the board.
            fight.AddMonster(struck); fight.AddMonster(far); fight.AddMonster(near);

            var cast = EffectEngine.Resolver(fight, struck, ChangePlaces, 1, struck, EffectEngine.AlLanzar,
                                             fight.RoundNumber, celdaApuntada: struck.CellId);

            Assert.Single(cast.Where(o => o.Mueve && o.MueveTambien));
            Assert.Equal((257, 345, 227), (struck.CellId, near.CellId, far.CellId));
        }
    }
}
