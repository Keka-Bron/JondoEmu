using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The karts of route 666: seven stops named by the client's transport hints, a vehicle at each,
    /// and the fare its text gives; a kart takes one to the next stop of the ring for 100 kamas.
    /// In the MapManager collection, as every test that loads the maps.
    /// </summary>
    [Collection("MapManager")]
    public class TransportTests
    {
        private const long North = 171706884;      // [-23,-7], the Altos de los Aullidos
        private const long South = 172232704;      // [-24,29]
        private const long NorthsNext = 171705355;

        private static void Load()
        {
            if (!MapManager.WalkableCells.ContainsKey(North)) MapManager.Initialize();
            Interactives.Initialize();
            Transports.Initialize();
        }

        [Fact]
        public void The_karts_of_route_666_are_seven_stops_at_100_kamas()
        {
            Load();
            var kart = Transports.Networks.Single();
            Assert.Equal("Kart de Nodoymas", kart.Name);
            Assert.Equal(100, kart.Cost);
            Assert.Equal(7, kart.Stops.Count);
            Assert.Equal(North, Transports.On(North)!.Value.Stop.MapId);
            Assert.Equal(538780, Transports.VehiclesOn(North).Single().Id);

            // A kart on a map's border shows on its neighbour too, and is the same stop's.
            var border = kart.Stops.First(s => s.Maps.Count > 1);
            long neighbour = border.Maps.First(m => m != border.MapId);
            Assert.Equal(border.MapId, Transports.On(neighbour)!.Value.Stop.MapId);
        }

        [Fact]
        public void Each_kart_leads_to_the_next_stop_and_the_ring_passes_by_all_seven()
        {
            Load();
            var kart = Transports.Networks.Single();
            var stop = Transports.StopAt(kart, South)!;
            var passed = new List<long>();
            for (int i = 0; i < kart.Stops.Count; i++)
            {
                stop = Transports.NextOf(kart, stop)!;
                passed.Add(stop.MapId);
            }
            // The edges of the client's world graph.
            Assert.Equal([173018113, 171966474, North, NorthsNext, 171968018, 173019141, South], passed);
        }

#if !JONDO_MODERN_PROTOCOL
        [Fact]
        public async Task A_kart_takes_one_to_the_next_stop_for_the_fare_and_nowhere_without_it()
        {
            Load();
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                connection.Open();
                DatabaseManager.MoveScrollsOutOfTheBase(connection);
            }
            await using var pipe = await ClientPipe.OpenAsync(8_850_000_001, 8_850_100_001, North, "Kart");
            var vehicle = Transports.VehiclesOn(North).Single();

            pipe.Session.State.Kamas = 99;
            await TransportTravelHandler.RideAsync(pipe.Session, vehicle, Transports.UseSkill);
            Assert.Equal(vehicle.Id, (await pipe.NextEvent<InteractiveUsedEvent>()).ElementId);
            Assert.Equal(InfoMessages.NotEnoughKamas, (int)(await pipe.Until<TextInformationEvent>()).MessageId);
            Assert.Equal((North, 99L), (pipe.Session.MapId, pipe.Session.State.Kamas));

            pipe.Session.State.Kamas = 1000;
            await TransportTravelHandler.RideAsync(pipe.Session, vehicle, Transports.UseSkill);
            Assert.Equal(NorthsNext, (await pipe.Until<MapCurrentEvent>()).MapId);
            Assert.Equal(900, (await pipe.Until<KamasUpdateEvent>()).Quantity);
            Assert.Equal((NorthsNext, 900L), (pipe.Session.State.MapId, pipe.Session.State.Kamas));
            Assert.Contains(pipe.Session.State.CellId, MapManager.WalkableCells[NorthsNext]);
        }
#endif
    }
}
