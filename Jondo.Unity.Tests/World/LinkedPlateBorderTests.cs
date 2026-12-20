using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using C = Jondo.Unity.Server.Managers.LinkedPlateCircuits;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// The real map-change handler must not bypass a closed linked face through MapScrolls.
/// Loopback transports and in-memory route/scroll fixtures are test evidence, not native play.
/// </summary>
[Collection(ReplacedServerTables.Name)]
public sealed class LinkedPlateBorderTests
{
    private static readonly (long From, int Element, int Cell, long To, int Arrival)[] Routes =
    [
        (175642624, 509656, 433, 175639553, 142),
        (175639553, 509662, 113, 175642624, 417),
        (175644672, 509659, 144, 175641601, 473),
        (175641601, 509663, 517, 175644672, 158),
    ];

    private sealed class Fixture : IDisposable
    {
        private readonly FieldInfo _entries = typeof(C).GetField("_entries", BindingFlags.NonPublic | BindingFlags.Static)!;
        private readonly FieldInfo _routes = typeof(TeleportManager).GetField("_byMap", BindingFlags.NonPublic | BindingFlags.Static)!;
        private readonly object? _oldEntries;
        private readonly object? _oldRoutes;
        private readonly Dictionary<long, MapScrollAction> _oldScrolls;
        internal C.Circuit Circuit { get; }
        internal C.Entry Entry { get; }

        internal Fixture(long? borderFrom = null, long? borderTo = null)
        {
            MapManager.Initialize();
            Interactives.Initialize();
            TeleportManager.Initialize();
            // Fixture cells only: this test does not certify the live Air plaque.
            Circuit = new("border-fixture", C.Activation.AnyLever, TimeSpan.FromMinutes(1),
                [new(175642882, 509657, 244, 127, [323, 229]), new(175645698, 509661, 244, 127, [372, 300])],
                Routes.Select(r => new C.Face(r.From, [r.Element], [r.Element], [r.Cell], 0, 1)).ToArray());
            Entry = new(Circuit);
            _oldEntries = _entries.GetValue(null);
            _oldRoutes = _routes.GetValue(null);
            _oldScrolls = MapManager.ScrollActions;
            _entries.SetValue(null, new[] { Entry });
            var routes = new Dictionary<long, IReadOnlyList<InteractiveTeleport>>(
                (IReadOnlyDictionary<long, IReadOnlyList<InteractiveTeleport>>)_oldRoutes!);
            foreach (var r in Routes)
                routes[r.From] = [new InteractiveTeleport { SourceMapId = r.From, ElementId = r.Element,
                    SourceCellId = r.Cell, DestinationMapId = r.To, DestinationCellId = r.Arrival }];
            _routes.SetValue(null, routes);
            MapManager.ScrollActions = new(_oldScrolls);
            if (borderFrom is long from && borderTo is long to)
            {
                var previous = _oldScrolls[from];
                MapManager.ScrollActions[from] = new MapScrollAction { MapId = from, RightMapId = to,
                    LeftMapId = previous.LeftMapId, TopMapId = previous.TopMapId, BottomMapId = previous.BottomMapId };
            }
        }

        internal object Open()
        {
            var people = Circuit.Banks.SelectMany(b => b.Plates.Select(cell => (b.Map, Cell: cell)))
                .Select((p, index) => new C.Presence(Guid.NewGuid(), index + 1, p.Map, p.Cell, 0)).ToArray();
            return Assert.IsType<object>(Entry.Window.Pull(Circuit, Circuit.Banks[0].Map,
                Circuit.Banks[0].Lever, people, DateTime.UtcNow));
        }

        public void Dispose()
        {
            _entries.SetValue(null, _oldEntries);
            _routes.SetValue(null, _oldRoutes);
            MapManager.ScrollActions = _oldScrolls;
        }
    }

    private static async Task AssertMapPacket(ClientPipe pipe, long target)
    {
        var codec = new GameCodec();
        for (int i = 0; i < 8; i++)
        {
            byte[] frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5));
            if (codec.Decode(frame).Content is MapCurrentEvent map)
            {
                Assert.Equal(target, map.MapId);
                return;
            }
        }
        Assert.Fail("Map-change handler did not publish the destination.");
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task Each_real_face_pair_refuses_closed_crosses_open_and_refuses_after_expiry(int index)
    {
        var route = Routes[index];
        MapManager.Initialize();
        if (index == 0)
        {
            // This westward bypass already exists in the imported data. The client's native
            // right-neighbour guess is absent, so the real handler falls back to this scroll.
            Assert.Equal(route.To, MapManager.GetScrollAction(route.From)!.RightMapId);
            Assert.Null(MapManager.GetMapInfo(175643136));
        }
        // The other three pairs exercise the same fallback with in-memory right-border rows.
        using var fixture = new Fixture(index == 0 ? null : route.From, index == 0 ? null : route.To);
        await using var pipe = await ClientPipe.OpenAsync(900183280 + index, 900183280 + index, route.From);
        pipe.Session.State.CellId = 503;
        long asked = index == 0 ? 175643136 : route.To;
        await WorldMoveHandler.ChangeMapAsync(pipe.Session, new((int)asked, false));
        Assert.Equal(route.From, pipe.Session.MapId);
        Assert.Equal(503, pipe.Session.State.CellId);

        object token = fixture.Open();
        await WorldMoveHandler.ChangeMapAsync(pipe.Session, new((int)asked, false));
        Assert.Equal(route.To, pipe.Session.MapId);
        await AssertMapPacket(pipe, route.To);

        Assert.True(fixture.Entry.Window.Expire(token, fixture.Entry.Window.Until));
        pipe.Session.State.MapId = route.From;
        pipe.Session.State.CellId = 503;
        await WorldMoveHandler.ChangeMapAsync(pipe.Session, new((int)asked, false));
        Assert.Equal(route.From, pipe.Session.MapId);
        Assert.Equal(503, pipe.Session.State.CellId);
    }

    [Fact]
    public async Task An_ordinary_exit_remains_available_while_the_linked_circuit_is_closed()
    {
        const long from = 175642624, target = 175642626;
        using var fixture = new Fixture();
        Assert.Equal(target, MapManager.GetScrollAction(from)!.LeftMapId);
        Assert.NotNull(MapManager.GetMapInfo(target));
        await using var pipe = await ClientPipe.OpenAsync(900183290, 900183290, from);
        pipe.Session.State.CellId = 364;
        Assert.False(fixture.Entry.Window.IsOpen(DateTime.UtcNow));
        await WorldMoveHandler.ChangeMapAsync(pipe.Session, new((int)target, false));
        Assert.Equal(target, pipe.Session.MapId);
        await AssertMapPacket(pipe, target);
    }
}
