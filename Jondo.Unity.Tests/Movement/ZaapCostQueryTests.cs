using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.Protocol.Game;
using Xunit;

namespace Jondo.Unity.Tests.Movement
{
    /// <summary>
    /// hir: what a zaap trip to a map costs from here, answered him with the map and the price,
    /// and no price for the map one stands on. In the MapManager collection, as every test that
    /// loads the maps.
    /// </summary>
    [Collection("MapManager")]
    public sealed class ZaapCostQueryTests
    {
        private const long Here = 191105026, There = 165153537;

#if !JONDO_PROTOCOL_3_8_1_2
        [Fact]
        public async Task The_zaap_cost_to_a_map_is_told_with_the_map()
        {
            if (MapManager.GetMapInfo(Here) == null) MapManager.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(8_860_000_001, 8_860_100_001, Here, "Coste");
            using (SessionContext.Push(pipe.Session))
            {
                var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                await pipe.DispatchAsync(new ZaapPriceRequest(There), entry);
                Assert.Equal(new ZaapPriceEvent(There, (int)ZaapTravelHandler.CostBetween(Here, There)), await pipe.NextEvent<ZaapPriceEvent>());
                Assert.True(ZaapTravelHandler.CostBetween(Here, There) > 0);

                await pipe.DispatchAsync(new ZaapPriceRequest(Here), entry);
                Assert.Equal(new ZaapPriceEvent(Here, 0), await pipe.NextEvent<ZaapPriceEvent>());
            }
        }
#endif
    }
}
