using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// The doors, stairs, caves and ships of the 3.6 client's own world graph that did nothing here. ClientGraphDoors.json
/// says, from that graph alone, where each leads and one way out of there: every door is used, the walk from the
/// landing to that way out is looked for, and the way out is taken.
/// </summary>
[Collection("MapManager")]
public class ClientGraphDoorTests
{
    private sealed record Out(int cell, long to, int element = 0, long asks = 0);
    private sealed record Door(long map, int element, int skill, long to, bool conditional, Out? @out = null);

    private static readonly Door[] Doors = JsonSerializer.Deserialize<Door[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "World", "ClientGraphDoors.json")))!;

    private static void LoadWorld()
    {
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        BorderPassages.Forget();
    }

    [Fact]
    public async Task Every_door_leads_where_the_graph_says_and_nobody_is_left_shut_in()
    {
        LoadWorld();
        const long id = 8_812_302_100;
        await using var player = await ClientPipe.OpenAsync(id, id, Doors[0].map, "Door-Goer");
        using var scope = SessionContext.Push(player.Session);
        var wrong = new List<string>();
        foreach (var door in Doors)
        {
            while (player.FromServer.DataAvailable) player.FromServer.Read(new byte[65536]);
            string name = $"{door.map}/{door.element}";
            player.Session.State.MapId = door.map;
            player.Session.State.CellId = Interactives.ByElementId(door.map, door.element).Cell;

            var offered = MapInteractiveMessages.Snapshot(door.map, id).Elements.FirstOrDefault(e => e.ElementId == door.element);
            if (offered == null || offered.EnabledSkills.All(s => s.SkillId != door.skill)) { wrong.Add($"{name}: not offered"); continue; }
            Assert.True(TeleportManager.TryGet(door.map, door.element, out var route));
            if (door.conditional) Assert.True(route.Criterion.Length > 0 || route.Fare > 0 || route.InsteadWhen.Length > 0);
            if (route.Criterion.Length > 0 || route.Fare > 0)
                await TeleportHandler.ToMapAsync(player.Session, route.DestinationMapId, route.DestinationCellId);
            else
                await TeleportHandler.UseAsync(player.Session, door.element, door.skill);

            var state = player.Session.State;
            if (state.MapId != door.to) { wrong.Add($"{name}: led to {state.MapId}, not {door.to}"); continue; }
            if (state.CellId != route.DestinationCellId) wrong.Add($"{name}: landed on {state.CellId}, not {route.DestinationCellId}");
            if (door.@out is not { } way) continue;

            var walk = WalkFrom(door.to, state.CellId);
            if (way.element != 0 ? !walk.Any(c => c == way.cell || Steps(c, way.cell) <= 2) : !walk.Contains(way.cell))
            {
                wrong.Add($"{name}: from cell {state.CellId} of {door.to} there is no walking to {way.cell}");
                continue;
            }
            if (way.element != 0)
            {
                if (!TeleportManager.TryGet(door.to, way.element, out var back)) { wrong.Add($"{name}: {way.element} of {door.to} does nothing"); continue; }
                await TeleportHandler.UseAsync(player.Session, way.element, back.SkillId);
            }
            else if (way.asks == 0)
            {
                if (!TeleportManager.TryGetCellTrigger(door.to, way.cell, out var step)) { wrong.Add($"{name}: the step {way.cell} of {door.to} does nothing"); continue; }
                await TeleportHandler.ToMapAsync(player.Session, step.DestinationMapId, step.DestinationCellId);
            }
            else
            {
                state.CellId = way.cell;
                await WorldMoveHandler.ChangeMapAsync(player.Session, new MapChangeRequest((int)way.asks, false));
            }
            if (state.MapId == door.to) wrong.Add($"{name}: the way out of {door.to} (cell {way.cell}) does nothing");
            else if (state.MapId != way.to) wrong.Add($"{name}: the way out of {door.to} (cell {way.cell}) led to {state.MapId}, not {way.to}");
            else if (way.asks != 0 && way.to == door.map && Steps(state.CellId, Interactives.ByElementId(door.map, door.element).Cell) > 6)
                wrong.Add($"{name}: the way back out lands on {state.CellId}, far from the door");
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {Doors.Length}:\n" + string.Join("\n", wrong));
    }

    [Fact]
    public async Task A_ship_takes_its_fare_and_leaves_ashore_whoever_cannot_pay()
    {
        LoadWorld();
        const long id = 8_812_302_101;
        const int ship = 538652; // Destroyers' Port [40,-53] to the Anchor [-22,41], 800 kamas
        await using var player = await ClientPipe.OpenAsync(id, id, 214958081, "Sailor");
        using var scope = SessionContext.Push(player.Session);
        player.Session.State.Kamas = 799;
        await TeleportHandler.UseAsync(player.Session, ship, 244);
        Assert.Equal((214958081L, 799L), (player.Session.MapId, (long)player.Session.State.Kamas));

        // Walking onto the ship's own cell takes nobody aboard, for free or otherwise.
        player.Session.State.Kamas = 1000;
        player.Session.State.CellId = 439;
        player.Session.State.PendingMovementMapId = 214958081;
        player.Session.State.PendingMovementCellId = 439;
        await WorldMoveHandler.AllowMapExitAsync(player.Session, 1);
        Assert.Equal((214958081L, 1000L), (player.Session.MapId, (long)player.Session.State.Kamas));

        await TeleportHandler.UseAsync(player.Session, ship, 244);
        Assert.Equal((212864008L, 200L), (player.Session.MapId, (long)player.Session.State.Kamas));
    }

    /// <summary>The guild halls' zaaps, as the official server offers Bonta's and Sufokia's.</summary>
    [Theory]
    [InlineData(217055492, 540446)] // Bonta, measured
    [InlineData(83889162, 540316)]  // Astrub
    [InlineData(54526212, 540451)]  // Frigost
    [InlineData(207627266, 540458)] // Pandala
    public async Task A_guild_hall_s_zaap_opens_the_list(long hall, int zaap)
    {
        LoadWorld();
        long id = 8_812_302_200 + zaap;
        await using var player = await ClientPipe.OpenAsync(id, id, hall, "Zaap-Goer");
        using var scope = SessionContext.Push(player.Session);
        var offered = Assert.Single(MapInteractiveMessages.Snapshot(hall, id).Elements, e => e.ElementId == zaap);
        Assert.Equal(16, offered.ElementTypeId);
        Assert.Contains(offered.EnabledSkills, skill => skill.SkillId == 114);
    }

    /// <summary>The cells one can walk to, the map's edges included.</summary>
    private static HashSet<int> WalkFrom(long map, int from)
    {
        var floor = new HashSet<int>(MapManager.WalkableCells.GetValueOrDefault(map) ?? new HashSet<int>());
        if (MapManager.EdgeCells.TryGetValue(map, out var edge)) floor.UnionWith(edge);
        var seen = new HashSet<int> { from };
        var next = new Queue<int>(seen);
        while (next.TryDequeue(out int cell))
            foreach (int other in floor)
                if (Steps(cell, other) == 1 && seen.Add(other)) next.Enqueue(other);
        return seen;
    }

    /// <summary>Steps between two cells, a diagonal one counting as one.</summary>
    private static int Steps(int a, int b)
    {
        static (int X, int Y) At(int cell) => (cell % 14 + (cell / 14 + 1) / 2, cell % 14 - cell / 14 / 2);
        var (p, q) = (At(a), At(b));
        return Math.Max(Math.Abs(p.X - q.X), Math.Abs(p.Y - q.Y));
    }
}
