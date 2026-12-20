using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class InteractiveUseDispatchTests
{
    [Fact]
    public async Task Travel_window_distinguishes_the_menu_from_each_destination_tab()
    {
        var codec = new GameCodec();
        var replies = new List<GameFrame>();
        var session = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
        await TravelWindow.ShowAsync(session, 0, 84806401,
            [new(84806401, 178, 40, 190), new(54162249, 609, 140, 0, Managers.Anomalies.Kind, 43)]);
        await TravelWindow.ShowAsync(session, Managers.Zaapis.Teleporter, null,
            [new(220200961, 975, 10, 20, Managers.Zaapis.Kind)]);

        Assert.Equal(2, replies.Count);
        var zaap = Assert.IsType<TeleportDestinationsEvent>(replies[0].Content);
        Assert.Equal(TeleporterType.Zaap, zaap.Type);
        Assert.Equal(84806401L, zaap.SpawnMapId);
        Assert.Equal(2, zaap.Destinations.Count);
        var destination = zaap.Destinations[0];
        Assert.Equal((TeleporterType.Zaap, 84806401L, 178, 40),
            (destination.Type, destination.MapId, destination.SubareaId, destination.Level));
        Assert.IsType<TeleportDestinationCaseNone>(destination.ComplementaryInformationCase);
        var anomaly = zaap.Destinations[1];
        Assert.Equal(TeleporterType.Anomaly, anomaly.Type);
        Assert.Equal(new TeleportDestinationCaseAnomaly(new(43, 120)), anomaly.ComplementaryInformationCase);

        var zaapi = Assert.IsType<TeleportDestinationsEvent>(replies[1].Content);
        Assert.Null(zaapi.SpawnMapId);
        Assert.Equal(TeleporterType.Subway, zaapi.Type);
        var stop = Assert.Single(zaapi.Destinations);
        Assert.Equal(TeleporterType.Subway, stop.Type);
#if !JONDO_MODERN_PROTOCOL
        Assert.Equal((190, 0, 20), (destination.Cost, anomaly.Cost, stop.Cost));
#endif
    }

    [Fact]
    public async Task Chest_close_only_releases_and_notifies_the_requesting_session()
    {
        var codec = new GameCodec();
        var replies = new List<GameFrame>();
        var actor = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
        var other = new GameSession(codec, _ => throw new InvalidOperationException("Close reached the wrong client"));
        actor.BindAccount(99_000_041, 1);
        actor.State.CharacterId = actor.AccountId;
        actor.EnterWorld();
        actor.State.IsChestOpen = other.State.IsChestOpen = true;
        using var scope = SessionContext.Push(other);
#if JONDO_MODERN_PROTOCOL
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(actor,
            codec.Encode(new(new DialogLeaveRequest(), 0)), new(actor, new GameEntryBackend()),
            () => throw new InvalidOperationException("Unexpected legacy dispatch")));
#else
        await ChestHandler.CloseAsync(actor);
#endif
        Assert.Equal(new ExchangeLeaveEvent(false, DialogType.DialogExchange), Assert.Single(replies).Content);
        Assert.False(actor.State.IsChestOpen);
        Assert.True(other.State.IsChestOpen);
        Assert.Same(other, SessionContext.Actual);
    }

    [Theory]
    [InlineData(false, 14, 123, null)] // Valid click before entry.
    [InlineData(true, -1, 123, null)]
    [InlineData(true, 14, -1, null)]
    [InlineData(true, 14, 123, -1)]
    [InlineData(true, 14, 123, 1)] // A copy ID cannot make an unknown element usable.
    public async Task Refused_clicks_are_consumed_before_gameplay(bool inWorld, int skill, int element, int? copy)
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected reply"));
        session.BindAccount(99_000_040, 1);
        session.State.CharacterId = session.AccountId;
        session.State.MapId = 12_000_040;
        if (inWorld) session.EnterWorld();

        var request = new InteractiveUseRequest(skill, element, copy);
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session,
            codec.Encode(new(request, 0)), new GameEntryService(session, new GameEntryBackend()),
            () => throw new InvalidOperationException("Click fell through to legacy dispatch")));
        Assert.Empty(session.State.ElementsUsed);
        Assert.Null(session.State.HouseDialog);
    }
}
