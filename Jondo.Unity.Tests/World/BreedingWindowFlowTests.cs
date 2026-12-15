using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class BreedingWindowFlowTests
{
    [Fact]
    public async Task Window_requests_use_the_requesting_stable_and_only_move_rides_on_the_paddock_map()
    {
        const long id = 8_810_640_001;
        var paddock = Breeding.Paddocks.First(p => p.MinLevel == 1);
        await using var breeder = await ClientPipe.OpenAsync(id, id, 0);
        await using var other = await ClientPipe.OpenAsync(id + 1, id + 1, paddock.MapId);
        using var wrongActor = SessionContext.Push(other.Session);
        var entry = new GameEntryService(breeder.Session, new GameEntryBackend());
        int uid = checked((int)DatabaseManager.NextItemUid());
        string ride = uid.ToString();
        try
        {
            await breeder.DispatchAsync(new PaddockBreedingInitRequest(), entry);
            var window = await breeder.NextEvent<PaddockBreedingContentEvent>();
            Assert.Equal(6, window.PaddockContent!.GaugeValues.Count);
            await breeder.DispatchAsync(new PaddockTabOpenRequest(), entry);
            Assert.True((await breeder.NextEvent<PaddockAccessibleListEvent>()).AccessiblePaddocks[paddock.Id]);
#if !JONDO_MODERN_PROTOCOL
            await breeder.NextEvent<PaddockSelectedEvent>();
#endif
            await breeder.DispatchAsync(new PaddockSelectRequest(new PaddockSelectionCasePaddockNumber(paddock.Id)), entry, -23);
#if JONDO_MODERN_PROTOCOL
            var selected = (await breeder.NextResponse<PaddockSelectedResponse>(-23)).Result;
#else
            var snapshot = await breeder.NextEvent<PaddockSelectedEvent>();
            Assert.Equal(paddock.Id, snapshot.PaddockNumber);
            var selected = snapshot.Result;
#endif
            Assert.Equal(PaddockAccessState.GaugeOnly, Assert.IsType<PaddockSelectedCaseSuccess>(selected).Value.AccessState);
            await breeder.DispatchAsync(new PaddockTabCloseRequest(), entry);

            Assert.True(DatabaseManager.InsertCharacterItem(uid, id, 33020, 1, Equipment.Bag, null));
            breeder.Session.State.EquipmentItems[uid] = new() { Uid = uid, Position = Equipment.Bag, Template = 33020 };
            await breeder.DispatchAsync(new PaddockRideInsertRequest([uid], PaddockLine.Stable), entry, -12);
            Assert.Equal(uid, (await breeder.NextEvent<ObjectDeletedEvent>()).ObjectUid);
            await breeder.NextEvent<InventoryWeightEvent>();
            var added = (await breeder.NextResponse<PaddockRideInsertResponse>(-12)).InsertedRides[uid];
            Assert.Equal(ride, added.RideId);
            Assert.Equal(Breeding.RideByItem(33020)!.Id, added.Ride!.SpeciesId);
            Assert.Equal(Stable.StablePlace, Stable.Get(id, uid)!.Place);

            var move = new PaddockRideMoveRequest([ride], PaddockLine.Paddock);
            await breeder.DispatchAsync(move, entry, 0);
            Assert.Equal(PaddockRideMoveResult.Unknown1, (await breeder.NextResponse<PaddockRideMoveResponse>(0)).Results[ride]);
            Assert.Equal(Stable.StablePlace, Stable.Get(id, uid)!.Place);
            breeder.Session.State.MapId = paddock.MapId;
            await breeder.DispatchAsync(move, entry, int.MinValue);
            Assert.Equal(PaddockRideMoveResult.Success, (await breeder.NextResponse<PaddockRideMoveResponse>(int.MinValue)).Results[ride]);
            Assert.Equal(paddock.Id, Stable.Get(id, uid)!.Place);
            await breeder.DispatchAsync(new PaddockRideRenameRequest(ride, "Mare", PaddockLine.Paddock), entry, -1);
            await breeder.NextResponse<PaddockRideRenameResponse>(-1);

            await breeder.DispatchAsync(new PaddockRideReturnRequest([ride], PaddockLine.Paddock), entry, 0);
            Assert.Equal(uid, (await breeder.NextEvent<ObjectAddedEvent>()).Object.Item.Uid);
            Assert.Equal(PaddockRideReturnResult.Success, (await breeder.NextResponse<PaddockRideReturnResponse>(0)).Results[ride]);
            Assert.Null(Stable.Get(id, uid));
            Assert.True(breeder.Session.State.EquipmentItems.ContainsKey(uid));
            Assert.Empty(other.Session.State.EquipmentItems);
            Assert.Same(other.Session, SessionContext.Actual);
        }
        finally
        {
            await breeder.DispatchAsync(new PaddockTabCloseRequest(), entry);
            Cleanup(id);
        }
    }

    [Fact]
    public async Task Only_a_watched_paddock_delivers_clock_updates()
    {
        const long id = 8_810_640_005;
        var paddock = Breeding.Paddocks.First(p => p.MinLevel == 1);
        await using var breeder = await ClientPipe.OpenAsync(id, id, paddock.MapId);
        var entry = new GameEntryService(breeder.Session, new GameEntryBackend());
        try
        {
            await breeder.DispatchAsync(new PaddockTabOpenRequest(), entry);
            await breeder.NextEvent<PaddockAccessibleListEvent>();
#if !JONDO_MODERN_PROTOCOL
            await breeder.NextEvent<PaddockSelectedEvent>();
#endif
            void SetDue()
            {
                var gauges = new Stable.Gauges { TickedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Breeding.TickSeconds * 1000L };
                gauges.Active.Add(Stable.Feeder);
                gauges.Values[Stable.Feeder] = 100;
                Stable.SaveGauges(id, paddock.Id, gauges);
            }
            SetDue();
            await BreedingHandler.TickAsync();
            var content = (await breeder.NextEvent<PaddockContentUpdateEvent>()).PaddockContent!;
            Assert.Equal(PaddockGauge.Feeder, Assert.Single(content.ActiveGauges));
            Assert.Equal(90, content.GaugeValues.Single(g => g.Gauge == PaddockGauge.Feeder).Value);
            await breeder.DispatchAsync(new PaddockTabCloseRequest(), entry);
            SetDue();
            await BreedingHandler.TickAsync();
            Assert.Equal(100, Stable.GaugesOf(id, paddock.Id).ValueOf(Stable.Feeder));
        }
        finally
        {
            await breeder.DispatchAsync(new PaddockTabCloseRequest(), entry);
            Cleanup(id);
        }
    }

    [Fact]
    public async Task Simulating_fuel_does_not_consume_it_or_fill_the_persistent_gauge()
    {
        const long id = 8_810_640_003;
        var paddock = Breeding.Paddocks.First();
        await using var breeder = await ClientPipe.OpenAsync(id, id, paddock.MapId);
        var entry = new GameEntryService(breeder.Session, new GameEntryBackend());
        int uid = checked((int)DatabaseManager.NextItemUid());
        try
        {
            Assert.True(DatabaseManager.InsertCharacterItem(uid, id, 33326, 1, Equipment.Bag, null));
            breeder.Session.State.EquipmentItems[uid] = new() { Uid = uid, Position = Equipment.Bag, Template = 33326 };
            var fuel = new Dictionary<int, int> { [uid] = 1 };
            await breeder.DispatchAsync(new PaddockGaugeSimulationRequest(fuel), entry);
            var preview = Assert.IsType<PaddockGaugeSimulationCaseSuccess>((await breeder.NextEvent<PaddockGaugeSimulationEvent>()).Result);
            Assert.Equal(3000, preview.Value.GaugeValues.Single(g => g.Gauge == PaddockGauge.Slapper).Value);
            Assert.Equal(1, breeder.Session.State.EquipmentItems[uid].Quantity);
            Assert.Equal(0, Stable.GaugesOf(id, paddock.Id).ValueOf(Stable.Slapper));
            await breeder.DispatchAsync(new PaddockGaugeFillRequest(fuel), entry);
            await breeder.NextEvent<ObjectDeletedEvent>();
            await breeder.NextEvent<InventoryWeightEvent>();
            Assert.IsType<PaddockGaugeValuesCaseSuccess>((await breeder.NextEvent<PaddockGaugeValuesEvent>()).Result);
            Assert.False(breeder.Session.State.EquipmentItems.ContainsKey(uid));
            Assert.Equal(3000, Stable.GaugesOf(id, paddock.Id).ValueOf(Stable.Slapper));
            await breeder.DispatchAsync(new PaddockGaugeEnableRequest(PaddockGauge.Slapper), entry, -7);
            await breeder.NextResponse<PaddockGaugeEnableResponse>(-7);
            Assert.Equal(Stable.Slapper, Assert.Single(Stable.GaugesOf(id, paddock.Id).Active));
            await breeder.DispatchAsync(new PaddockGaugeDisableRequest(PaddockGauge.Slapper), entry, 0);
            await breeder.NextResponse<PaddockGaugeDisableResponse>(0);
            Assert.Empty(Stable.GaugesOf(id, paddock.Id).Active);
        }
        finally { Cleanup(id); }
    }

    internal static void Cleanup(long id)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var delete = db.CreateCommand();
        delete.CommandText = "DELETE FROM CharacterRides WHERE CharacterId=$id; DELETE FROM CharacterPaddocks WHERE CharacterId=$id; " +
                             "DELETE FROM CharacterItems WHERE CharacterId=$id; DELETE FROM CharacterJobs WHERE CharacterId=$id;";
        delete.Parameters.AddWithValue("$id", id);
        delete.ExecuteNonQuery();
    }
}
