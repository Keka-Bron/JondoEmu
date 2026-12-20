using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The compasses of the bag (effect 1162, ChangeCompassByRef): the flag they put on the world
    /// map, and where Meriana's points.
    /// </summary>
    [Collection("MapManager")]
    public class CompassItemTests
    {
        /// <summary>
        /// Meriana's first compass of «Volver a ver a Dark Vlad, y seguir sin morirse» (14978) points
        /// through map reference 186 at Bowis' workshop, 99356682, which the quest's next objective names.
        /// </summary>
        [Fact]
        public async Task Merianas_compass_points_at_Bowis_workshop()
        {
            if (!TravelData.TryMapReference(186, out long map, out _)) return;   // no datos/travel_*.json
            Assert.Equal(99356682L, map);

            var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(14978));
            if (effects.Count == 0) return;   // no world base
            var compass = Assert.Single(effects, e => e.EffectId == CompassItemHandler.CompassByReferenceEffect);
            Assert.Equal(186, compass.DiceSide);
            MapManager.Initialize();
            const long id = 8_100_000_000_150;
            await using var player = await ClientPipe.OpenAsync(id, id, 42);
            var item = new Equipment.Item { Template = 14978, Position = Equipment.Bag };
            Assert.True(await CompassItemHandler.TryUseAsync(player.Session, item));
            Assert.Equal(new CompassUpdateEvent(CompassType.Simple, new(5, 1), new CompassUpdateEventCaseNone()),
                await player.NextEvent<CompassUpdateEvent>());
        }
    }
}
