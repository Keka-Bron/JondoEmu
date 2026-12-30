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
            // The client draws nothing for a refused hur: the reason comes as an info message.
            Assert.Equal(InfoMessages.Error(BreedingHandler.NotAuthorisedOnPaddock), await breeder.NextEvent<TextInformationEvent>());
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
            Assert.Equal(33020, breeder.Session.State.GetInventoryItem(uid)!.ItemId);
            Assert.Null(other.Session.State.GetInventoryItem(uid));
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
            // The test checks preview/commit semantics, not the historical 3.6 fuel balance.
            // The 3.8 reference item supplies 6000 instead of 3000.
            var reference = BreedingHandler.FuelOf(33326)!.Value;
            Assert.Equal(Stable.Slapper, reference.Gauge);
            Assert.True(reference.Amount > 0);
            await breeder.DispatchAsync(new PaddockGaugeSimulationRequest(fuel), entry);
            var preview = Assert.IsType<PaddockGaugeSimulationCaseSuccess>((await breeder.NextEvent<PaddockGaugeSimulationEvent>()).Result);
            Assert.Equal(reference.Amount, preview.Value.GaugeValues.Single(g => g.Gauge == PaddockGauge.Slapper).Value);
            Assert.Equal(1, breeder.Session.State.EquipmentItems[uid].Quantity);
            Assert.Equal(0, Stable.GaugesOf(id, paddock.Id).ValueOf(Stable.Slapper));
            await breeder.DispatchAsync(new PaddockGaugeFillRequest(fuel), entry);
            await breeder.NextEvent<ObjectDeletedEvent>();
            await breeder.NextEvent<InventoryWeightEvent>();
            Assert.IsType<PaddockGaugeValuesCaseSuccess>((await breeder.NextEvent<PaddockGaugeValuesEvent>()).Result);
            Assert.False(breeder.Session.State.EquipmentItems.ContainsKey(uid));
            Assert.Equal(reference.Amount, Stable.GaugesOf(id, paddock.Id).ValueOf(Stable.Slapper));
            await breeder.DispatchAsync(new PaddockGaugeEnableRequest(PaddockGauge.Slapper), entry, -7);
            await breeder.NextResponse<PaddockGaugeEnableResponse>(-7);
            Assert.Equal(Stable.Slapper, Assert.Single(Stable.GaugesOf(id, paddock.Id).Active));
            await breeder.DispatchAsync(new PaddockGaugeDisableRequest(PaddockGauge.Slapper), entry, 0);
            await breeder.NextResponse<PaddockGaugeDisableResponse>(0);
            Assert.Empty(Stable.GaugesOf(id, paddock.Id).Active);
        }
        finally { Cleanup(id); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10000)]
    [InlineData(20000)]
    public async Task Paddock_stats_persists_all_three_gauges_only_in_the_owners_selected_paddock(int value)
    {
        const long id = 8_810_640_020;
        var paddock = Breeding.Paddocks.First();
        int elsewhere = Breeding.Paddocks.First(p => p.Id != paddock.Id).Id;
        await using var breeder = await ClientPipe.OpenAsync(id, id, paddock.MapId);
        await using var other = await ClientPipe.OpenAsync(id + 1, id + 1, paddock.MapId);
        breeder.Session.State.Language = "fr";
        long[] uids = Enumerable.Range(0, 5).Select(_ => DatabaseManager.NextItemUid()).ToArray();
        var original = Rides.With(Rides.With(Rides.With(Rides.With(Rides.With(Rides.With(
            Array.Empty<Equipment.ItemEffect>(), Rides.Love, 111), Rides.Maturity, 222), Rides.Stamina, 333),
            Rides.Mood, -1000), Rides.Experience, 456), Rides.Name, 0, "Test");
        try
        {
            for (int i = 0; i < uids.Length; i++)
                Assert.True(Stable.Save(new()
                {
                    Uid = uids[i], CharacterId = i == 4 ? id + 1 : id,
                    Place = i == 2 ? Stable.StablePlace : i == 3 ? elsewhere : paddock.Id,
                    Gid = 33020, Effects = original.ToList(),
                }));

            using (SessionContext.Push(breeder.Session))
            {
                await BreedingHandler.PaddockTabShownAsync(breeder.Session);
                await breeder.NextEvent<PaddockAccessibleListEvent>();
            }
            using var wrongActor = SessionContext.Push(other.Session);
            await CommandHandler.PaddockStatsAsync(breeder.Session, $"{paddock.Id} {value}");
            var content = (await breeder.NextEvent<PaddockContentUpdateEvent>()).PaddockContent!;
            Assert.Equal(2, content.Rides.Count);
            Assert.All(content.Rides.Values, ride =>
                Assert.All(ride.Gauges, gauge => Assert.Equal(value, gauge.Value)));
            Assert.Equal(CommandTexts.Get("fr", "paddockstats.result", 2, paddock.Id, value),
                Assert.Single((await breeder.NextEvent<TextInformationEvent>()).Parameters));

            for (int i = 0; i < uids.Length; i++)
            {
                var saved = Assert.IsType<Stable.StoredRide>(Stable.Get(i == 4 ? id + 1 : id, uids[i]));
                Assert.Equal(i < 2 ? value : 111, Rides.GaugeOf(saved.Effects, Rides.Love));
                Assert.Equal(i < 2 ? value : 222, Rides.GaugeOf(saved.Effects, Rides.Maturity));
                Assert.Equal(i < 2 ? value : 333, Rides.GaugeOf(saved.Effects, Rides.Stamina));
                Assert.Equal(-1000, Rides.MoodOf(saved.Effects));
                Assert.Equal(456, Rides.ExperienceOf(saved.Effects));
                Assert.Equal("Test", Rides.NameOf(saved.Effects));
            }
            await CommandHandler.PaddockStatsAsync(breeder.Session, $"{elsewhere} {value}");
            Assert.Equal(CommandTexts.Get("fr", "paddockstats.result", 1, elsewhere, value),
                Assert.Single((await breeder.NextEvent<TextInformationEvent>()).Parameters));
            Assert.Same(other.Session, SessionContext.Actual);
        }
        finally
        {
            BreedingHandler.PaddockTabHidden(breeder.Session);
            Cleanup(id);
            Cleanup(id + 1);
        }
    }

    [Theory]
    [InlineData("", "usage.paddockstats")]
    [InlineData("1", "usage.paddockstats")]
    [InlineData("1 -1", "usage.paddockstats")]
    [InlineData("1 20001", "usage.paddockstats")]
    [InlineData("1 123 extra", "usage.paddockstats")]
    [InlineData("1 abc", "usage.paddockstats")]
    [InlineData("0 100", "paddockstats.unknown")]
    [InlineData("999 100", "paddockstats.unknown")]
    [InlineData("1 100", "paddockstats.empty")]
    public async Task Paddock_stats_reports_invalid_arguments_unknown_and_empty_paddocks(string args, string key)
    {
        const long id = 8_810_640_022;
        await using var breeder = await ClientPipe.OpenAsync(id, id, 0);
        breeder.Session.State.Language = "en";
        await CommandHandler.PaddockStatsAsync(breeder.Session, args);
        int paddock = args.StartsWith("999") ? 999 : args.StartsWith("0") ? 0 : 1;
        Assert.Equal(CommandTexts.Get("en", key, paddock),
            Assert.Single((await breeder.NextEvent<TextInformationEvent>()).Parameters));
    }

    internal static void Cleanup(long id)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var delete = db.CreateCommand();
        delete.CommandText = "DELETE FROM CharacterRides WHERE CharacterId=$id; DELETE FROM CharacterPaddocks WHERE CharacterId=$id; " +
                             "DELETE FROM CharacterItems WHERE CharacterId=$id; DELETE FROM AccountJobs WHERE AccountId=$id;";
        delete.Parameters.AddWithValue("$id", id);
        delete.ExecuteNonQuery();
    }
}
