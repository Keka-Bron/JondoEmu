using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Movement;

[Collection("MapManager")]
public sealed class ZaapDiscoveryTests
{
    [Fact]
    public async Task Ordinary_zaap_discovery_is_character_owned_and_controls_travel()
    {
        const long character = 8_861_100_001, other = 8_861_100_002;
        Assert.True(new ServerSettings().RequireZaapDiscovery);
        MapManager.Initialize();
        Interactives.Initialize();

        InteractiveRegistry.Initialize();

        using var database = new SqliteConnection(DatabaseManager.WorldConnectionString);
        database.Open();
        ZaapDiscoveries.EnsureTable(database);
        using var insert = database.CreateCommand();
        insert.CommandText = """
            INSERT INTO Characters (Id, AccountId, Name, Breed, Sex)
            VALUES ($character, $character, 'ZaapDiscoveryTest', 1, 0);
            """;
        insert.Parameters.AddWithValue("$character", character);
        insert.ExecuteNonQuery();

        var settings = ServerSettings.Current;
        bool previous = settings.RequireZaapDiscovery;
        try
        {
            settings.RequireZaapDiscovery = false;
            var destinations = ZaapDiscoveries.KnownMaps(character)
                .Where(map => MapManager.GetMapInfo(map) != null).Take(2).ToArray();
            Assert.Equal(2, destinations.Length);
            long origin = destinations[0], destination = destinations[1];

            settings.RequireZaapDiscovery = true;
            Assert.Empty(ZaapDiscoveries.KnownMaps(character));
            await using var pipe = await ClientPipe.OpenAsync(character, character, origin);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.Kamas = 10_000;
            var zaap = Interactives.ZaapElements(origin).First();
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            var travel = new Jondo.Unity.Protocol.Game.TeleportRequest(destination);
            var station = Assert.Single(InteractiveRegistry.OnMap(origin), i => i.Element.Id == zaap.Id);
            var skill = Assert.Single(station.Actions, a => a.Kind == InteractiveActionKind.Zaap);
            var click = new Jondo.Unity.Protocol.Game.InteractiveUseRequest(skill.SkillInstanceId, zaap.Id, null);
            pipe.Session.State.ElementsUsed.Add(zaap.Id);
            await pipe.DispatchAsync(click, entry);
            Assert.NotNull(pipe.Session.State.TravelWindow);
            await pipe.DispatchAsync(travel, entry);
            Assert.Equal(origin, pipe.Session.State.MapId);
            Assert.Equal(10_000, pipe.Session.State.Kamas);

            settings.RequireZaapDiscovery = false;
            Assert.Contains(destination, ZaapDiscoveries.KnownMaps(other));
            Assert.True(ZaapDiscoveries.Discover(character, destination));
            Assert.False(ZaapDiscoveries.Discover(character, destination));
            Assert.False(ZaapDiscoveries.Discover(other, destination));

            settings.RequireZaapDiscovery = true;
            Assert.Contains(destination, ZaapDiscoveries.KnownMaps(character));
            Assert.Empty(ZaapDiscoveries.KnownMaps(other));
            await pipe.DispatchAsync(travel, entry); // discovered since the original offer, still not offered
            Assert.Equal(origin, pipe.Session.MapId);
            Assert.Equal(10_000, pipe.Session.State.Kamas);
            await pipe.DispatchAsync(click, entry);
            await pipe.DispatchAsync(travel, entry);
            Assert.Equal(destination, pipe.Session.State.MapId);
            long fare = ZaapTravelHandler.CostBetween(origin, destination);
            Assert.InRange(fare, 1, 10_000);
            long balance = 10_000 - ZaapTravelHandler.FareOf(fare, Jondo.Unity.Launcher.GameVersion.Compiled);
            Assert.Equal(balance, pipe.Session.State.Kamas);
            await pipe.DispatchAsync(travel, entry); // consumed offer
            Assert.Equal(balance, pipe.Session.State.Kamas);
        }
        finally
        {
            settings.RequireZaapDiscovery = previous;
            using var delete = database.CreateCommand();
            delete.CommandText = """
                DELETE FROM CharacterZaapDiscoveries WHERE CharacterId = $character;
                DELETE FROM Characters WHERE Id = $character;
                """;
            delete.Parameters.AddWithValue("$character", character);
            delete.ExecuteNonQuery();
        }
    }
}
