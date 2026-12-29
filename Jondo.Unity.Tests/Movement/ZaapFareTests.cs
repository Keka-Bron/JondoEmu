using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Movement;

/// <summary>
/// What a zaap trip costs and where it may be asked from, as each version says (GameVersion): on 3.6 the
/// fare is charged even when the map sends the trip without a window; on 3.8.2.5 travel is free and its autopilot and
/// world map ask a known zaap from anywhere, with no teleporter as the source. These run in every build and
/// check the one compiled; the 3.8 profiles run them in their own batteries (Jondo.Unity.Server.csproj).
/// </summary>
[Collection("MapManager")]
public sealed class ZaapFareTests
{
    private const long Character = 8_862_100_001;

    [Fact]
    public void Travel_rules_are_data_of_the_version()
    {
        Assert.False(GameVersion.Stable.FreeTravel);
        Assert.True(GameVersion.Stable.ZaapsFromAnywhere);
        Assert.True(GameVersion.Experimental.FreeTravel);
        Assert.True(GameVersion.Experimental.ZaapsFromAnywhere);
        Assert.Equal(120, ZaapTravelHandler.FareOf(120, GameVersion.Stable));
        Assert.Equal(0, ZaapTravelHandler.FareOf(120, GameVersion.Experimental));
        Assert.Equal(TeleporterType.Unknown5, ZaapTravelHandler.NoTeleporter);
    }

    [Fact]
    public async Task A_trip_from_the_window_charges_what_the_version_says()
    {
        await WithKnownZaapsAsync(async (zaaps, entry, pipe) =>
        {
            long origin = zaaps[0], destination = zaaps[1];
            pipe.Session.State.MapId = origin;
            var zaap = Interactives.ZaapElements(origin).First();
            var station = Assert.Single(InteractiveRegistry.OnMap(origin), i => i.Element.Id == zaap.Id);
            var skill = Assert.Single(station.Actions, a => a.Kind == InteractiveActionKind.Zaap);
            pipe.Session.State.ElementsUsed.Add(zaap.Id);
            await pipe.DispatchAsync(new InteractiveUseRequest(skill.SkillInstanceId, zaap.Id, null), entry);
            Assert.NotNull(pipe.Session.State.TravelWindow);

            await pipe.DispatchAsync(new TeleportRequest(destination), entry);
            Assert.Equal(destination, pipe.Session.State.MapId);
            long fare = ZaapTravelHandler.CostBetween(origin, destination);
            Assert.True(fare > 0);
            Assert.Equal(10_000 - (GameVersion.Compiled.FreeTravel ? 0 : fare), pipe.Session.State.Kamas);
            Assert.Null(pipe.Session.State.TravelWindow);
        });
    }

    [Fact]
    public async Task A_known_zaap_is_reached_from_afar_only_where_the_version_allows()
    {
        await WithKnownZaapsAsync(async (zaaps, entry, pipe) =>
        {
            // A map with no zaap and no window open: where the autopilot asks its zaap shortcut from.
            long afar = Interactives.Waypoints.Select(w => w.MapId)
                .SelectMany(m => new[] { m + 1, m - 1, m + 256, m - 256 })
                .First(m => MapManager.GetMapInfo(m) != null && Interactives.ZaapElements(m).Count == 0);
            long destination = zaaps[0];
            pipe.Session.State.MapId = afar;
            Assert.Null(pipe.Session.State.TravelWindow);

            // With the zaap as the source and no window it is a stale choice on every version.
            await pipe.DispatchAsync(new TeleportRequest(destination, TeleporterType.Zaap, TeleporterType.Zaap), entry);
            Assert.Equal(afar, pipe.Session.State.MapId);
            // A zaapi from afar is not what the client asks.
            await pipe.DispatchAsync(new TeleportRequest(destination, TeleporterType.Subway, ZaapTravelHandler.NoTeleporter), entry);
            Assert.Equal(afar, pipe.Session.State.MapId);

            await pipe.DispatchAsync(new TeleportRequest(destination, TeleporterType.Zaap, ZaapTravelHandler.NoTeleporter), entry);
            if (!GameVersion.Compiled.ZaapsFromAnywhere)
            {
                Assert.Equal((afar, 10_000L), (pipe.Session.State.MapId, pipe.Session.State.Kamas));
                return;
            }
            Assert.Equal(destination, pipe.Session.State.MapId);
            long cost = ZaapTravelHandler.CostBetween(afar, destination);
            Assert.Equal(10_000L - (GameVersion.Compiled.FreeTravel ? 0 : cost), pipe.Session.State.Kamas);
            Assert.Contains(pipe.Session.State.CellId, MapManager.WalkableCells[destination]);
            var sent = await TypedEventsAsync(pipe);
            Assert.Contains(sent, e => e is MapCurrentEvent { MapId: var map } && map == destination);
            Assert.DoesNotContain(sent, e => e is DialogLeaveEvent); // no window was opened

            // Not in a fight, and not to a zaap the character does not know.
            pipe.Session.State.MapId = afar;
            pipe.Session.State.IsInFight = true;
            await pipe.DispatchAsync(new TeleportRequest(zaaps[1], TeleporterType.Zaap, ZaapTravelHandler.NoTeleporter), entry);
            Assert.Equal(afar, pipe.Session.State.MapId);
            pipe.Session.State.IsInFight = false;
            ServerSettings.Current.RequireZaapDiscovery = true;
            await pipe.DispatchAsync(new TeleportRequest(zaaps[1], TeleporterType.Zaap, ZaapTravelHandler.NoTeleporter), entry);
            Assert.Equal(afar, pipe.Session.State.MapId);
        });
    }

    private static async Task<List<GameEvent>> TypedEventsAsync(ClientPipe pipe)
    {
        var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
        var events = new List<GameEvent>();
        while (true)
        {
            var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer);
            if (await Task.WhenAny(read, Task.Delay(300)) != read) return events;
            try { if (codec.Decode(await read).Content is GameEvent e) events.Add(e); }
            catch (System.Exception) { } // a frame still written in raw letters
        }
    }

    private static async Task WithKnownZaapsAsync(System.Func<long[], GameEntryService, ClientPipe, Task> body)
    {
        MapManager.Initialize();
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        using var database = new SqliteConnection(DatabaseManager.WorldConnectionString);
        database.Open();
        ZaapDiscoveries.EnsureTable(database);
        var settings = ServerSettings.Current;
        bool previous = settings.RequireZaapDiscovery;
        try
        {
            settings.RequireZaapDiscovery = false;
            // Two zaaps outside Incarnam and Frigost, far enough apart to cost something on 3.6.
            var zaaps = ZaapDiscoveries.KnownMaps(Character)
                .Where(m => MapManager.GetMapInfo(m) is { } info && Interactives.AreaOfSubArea(info.SubAreaId) is not (45 or 48))
                .Take(2).ToArray();
            Assert.Equal(2, zaaps.Length);
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, zaaps[0], "ZaapFare");
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.Kamas = 10_000;
            pipe.Session.State.CharacterLevel = 200;
            await body(zaaps, new GameEntryService(pipe.Session, new GameEntryBackend()), pipe);
        }
        finally
        {
            settings.RequireZaapDiscovery = previous;
            using var delete = database.CreateCommand();
            delete.CommandText = "DELETE FROM CharacterZaapDiscoveries WHERE CharacterId = $character;";
            delete.Parameters.AddWithValue("$character", Character);
            delete.ExecuteNonQuery();
        }
    }
}
