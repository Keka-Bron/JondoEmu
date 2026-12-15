using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class InteractiveTriggersTests
{
    // The gate queries also read the linked lever circuits, which check their levers against the
    // world's interactives: those have to be loaded, as they are on a running server.
    static InteractiveTriggersTests() => Interactives.Initialize();

    private const string Content = """
        {"triggers":[
          {"map":1,"element":10,"targets":[
            {"targetMap":2,"element":20,"state":1,"timeoutSeconds":5},
            {"targetMap":3,"element":30,"state":1,"timeoutSeconds":null}]},
          {"map":4,"element":40,"targets":[
            {"targetMap":2,"element":20,"state":0,"obstacles":[123]},
            {"targetMap":3,"element":30,"state":1,"timeoutSeconds":0}]},
          {"map":4,"element":41,"targets":[
            {"targetMap":2,"element":20,"state":1}]}
        ]}
        """;

    [Fact]
    public void Levers_share_targets_across_maps_and_repeated_states_do_not_refresh_timers()
    {
        var engine = InteractiveTriggers.Engine.Parse(Content);
        var first = engine.Find(1, 10)!;
        var second = engine.Find(4, 40)!;
        Assert.True(engine.HasObstacle(2, 123, InteractiveTriggers.ClosedState));
        var changes = engine.Apply(first);
        Assert.Equal(2, changes.Length);
        Assert.Equal(5, changes[0].TimeoutSeconds);
        Assert.Equal(0, changes[1].TimeoutSeconds);
        Assert.Equal(new[] { 123 }, changes[0].Target.Obstacles);
        Assert.Equal(1, engine.State(changes[0].Target));
        Assert.False(engine.HasObstacle(2, 123, InteractiveTriggers.ClosedState));
        Assert.Empty(engine.Apply(first));

        var close = Assert.Single(engine.Apply(second));
        Assert.Equal(0, close.State);
        Assert.True(engine.HasObstacle(2, 123, InteractiveTriggers.ClosedState));
        Assert.Null(engine.Expire(changes[0]));
        var reopen = Assert.Single(engine.Apply(engine.Find(4, 41)!));
        Assert.Equal(1, engine.State(reopen.Target));
        Assert.Null(engine.Expire(changes[0]));
    }

    [Fact]
    public void Expiration_closes_the_target_and_indefinite_actions_have_no_timeout()
    {
        var engine = InteractiveTriggers.Engine.Parse(Content);
        var changes = engine.Apply(engine.Find(1, 10)!);
        var closed = engine.Expire(changes[0]);
        Assert.NotNull(closed);
        Assert.Equal(0, closed.Value.State);
        Assert.Equal(0, engine.State(changes[0].Target));
        Assert.Equal(1, engine.State(changes[1].Target));
    }

    [Fact]
    public void Conflicting_shared_target_definitions_are_rejected()
    {
        const string json = """
          {"triggers":[
            {"map":1,"element":10,"targets":[{"element":20,"state":1,"obstacles":[10]}]},
            {"map":1,"element":11,"targets":[{"element":20,"state":0,"obstacles":[11]}]}
          ]}
          """;
        Assert.Throws<InvalidDataException>(() => InteractiveTriggers.Engine.Parse(json));
    }

    [Fact]
    public void Cells_follow_the_shared_gate_through_open_close_and_timeout()
    {
        const string json = """
          {"triggers":[
            {"map":1,"element":10,"targets":[{"targetMap":2,"element":20,"state":1,"timeoutSeconds":5}]},
            {"map":4,"element":40,"targets":[{"targetMap":2,"element":20,"state":0}]},
            {"map":4,"element":41,"targets":[{"targetMap":2,"element":20,"state":1}]}
          ]}
          """;
        const string gates = """{"gates":[{"map":2,"element":20,"cells":[100,101]}]}""";
        var engine = InteractiveTriggers.Engine.Parse(json, gates);
        Assert.True(engine.IsBlocked(2, 100));
        Assert.True(engine.IsBlocked(2, 101));
        Assert.False(engine.IsBlocked(1, 100));
        Assert.False(engine.IsBlocked(2, 102));

        var opened = Assert.Single(engine.Apply(engine.Find(1, 10)!));
        Assert.False(engine.IsBlocked(2, 100));
        Assert.False(engine.IsBlocked(2, 101));
        Assert.Empty(engine.Apply(engine.Find(4, 41)!));
        Assert.NotNull(engine.Expire(opened));
        Assert.True(engine.IsBlocked(2, 100));

        engine.Apply(engine.Find(4, 41)!);
        engine.Apply(engine.Find(4, 40)!);
        Assert.True(engine.IsBlocked(2, 101));
    }

    [Theory]
    [InlineData("""{"gates":[{"map":1,"element":2,"cells":[560]}]}""")]
    [InlineData("""{"gates":[{"map":1,"element":2,"cells":[]}]}""")]
    [InlineData("""{"gates":[{"map":1,"element":2,"cells":[10]},{"map":1,"element":2,"cells":[11]}]}""")]
    [InlineData("""{"gates":[{"map":1,"element":2,"cells":[10]},{"map":1,"element":3,"cells":[10]}]}""")]
    public void Invalid_gate_definitions_are_rejected(string gates)
    {
        Assert.Throws<InvalidDataException>(() => InteractiveTriggers.Engine.Parse("""{"triggers":[]}""", gates));
    }

    [Fact]
    public void Gate_cells_require_binary_states_and_cannot_overlap_legacy_obstacles()
    {
        const string gates = """{"gates":[{"map":1,"element":2,"cells":[10]}]}""";
        Assert.Throws<InvalidDataException>(() => InteractiveTriggers.Engine.Parse(
            """{"triggers":[{"map":1,"element":1,"targets":[{"element":2,"state":2}]}]}""", gates));
        Assert.Throws<InvalidDataException>(() => InteractiveTriggers.Engine.Parse(
            """{"triggers":[{"map":1,"element":1,"targets":[{"element":3,"state":1,"obstacles":[10]}]}]}""", gates));
    }

    [Fact]
    public void Gate_updates_never_open_a_cell_that_was_not_walkable()
    {
        var target = new InteractiveTriggerContent.Target(1, 2, [12], [10, 11]);
        var closed = InteractiveTriggers.ObstacleUpdates(target, 0, cell => cell == 10);
        var opened = InteractiveTriggers.ObstacleUpdates(target, 1, cell => cell == 10);
        Assert.Equal(new[] { new MapObstacle(12, MapObstacleState.ObstacleClosed), new MapObstacle(10, MapObstacleState.ObstacleClosed) }, closed);
        Assert.Equal(new[] { new MapObstacle(12, MapObstacleState.ObstacleOpened), new MapObstacle(10, MapObstacleState.ObstacleOpened) }, opened);
    }

    [Fact]
    public async Task Movement_into_a_closed_gate_cell_is_refused()
    {
        var codec = new GameCodec();
        var replies = new List<GameFrame>();
        var session = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
        session.State.MapId = 34475272;
        session.State.CellId = 210;
        await WorldMoveHandler.ConfirmMovementAsync(session, new MapMovementRequest(34475272, [211], false));
        Assert.Equal(210, session.State.CellId);
        Assert.IsType<MapMovementRefusedEvent>(Assert.Single(replies).Content);
        WorldMoveHandler.StopMovement(session, new MapMovementCancelRequest(211));
        Assert.Equal(210, session.State.CellId);
    }

    [Fact]
    public async Task Map_exit_from_a_closed_gate_cell_is_refused()
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected reply"));
        session.State.MapId = 34475272;
        session.State.CellId = 211;
        await WorldMoveHandler.ChangeMapAsync(session, new MapChangeRequest(34476296, false));
        Assert.Equal(34475272, session.State.MapId);
        Assert.Equal(211, session.State.CellId);
    }

    [Theory]
    [InlineData(503874, 211)]
    [InlineData(503875, 225)]
    public async Task Clicking_a_closed_gate_passage_from_an_adjacent_cell_is_refused(int element, int cell)
    {
        var codec = new GameCodec();
        var replies = new List<GameFrame>();
        var session = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
        session.State.MapId = 34475272;
        session.State.CellId = 210;
        var route = new InteractiveTeleport
        {
            SourceMapId = 34475272, ElementId = element, SourceCellId = cell, GfxId = 3507,
            InteractiveType = -1, DestinationMapId = 34476296
        };
        await TeleportHandler.UseRouteAsync(session, route, 184);
        Assert.Equal(34475272, session.State.MapId);
        Assert.Equal(210, session.State.CellId);
        Assert.Equal(new InteractiveUseErrorEvent(element), Assert.Single(replies).Content);
        Assert.DoesNotContain(replies, frame => frame.Content is MapCurrentEvent);
    }

    [Fact]
    public async Task A_blocked_non_sun_passage_keeps_its_existing_refusal_sequence()
    {
        var codec = new GameCodec();
        var replies = new List<GameFrame>();
        var session = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
        session.State.MapId = 34475272;
        var route = new InteractiveTeleport
        {
            SourceMapId = 34475272, ElementId = 503874, SourceCellId = 211, GfxId = 1234,
            InteractiveType = -1, DestinationMapId = 34476296
        };
        await TeleportHandler.UseRouteAsync(session, route, 184);
        Assert.IsType<InteractiveUsedEvent>(replies[0].Content);
        Assert.IsType<InteractiveUseEndedEvent>(replies[1].Content);
        Assert.IsType<StatedElementUpdatedEvent>(replies[2].Content);
        Assert.IsType<InteractiveElementUpdatedEvent>(replies[3].Content);
        Assert.Equal(34475272, session.State.MapId);
    }

    [Fact]
    public async Task Opening_a_gate_restores_its_suns_for_all_players_on_the_target_map()
    {
        const long map = 12_300_020;
        var target = new InteractiveTriggerContent.Target(map, 99, [], [10, 11]);
        var first = new RegisteredInteractive(map, new Interactives.Element(101, 10, 3507), -1);
        first.Add(InteractiveActionKind.Teleport, 184);
        var second = new RegisteredInteractive(map, new Interactives.Element(102, 11, 3507), -1);
        second.Add(InteractiveActionKind.Teleport, 184);
        var otherCell = new RegisteredInteractive(map, new Interactives.Element(103, 12, 3507), -1);
        otherCell.Add(InteractiveActionKind.Teleport, 184);
        var otherGraphic = new RegisteredInteractive(map, new Interactives.Element(104, 10, 1234), -1);
        otherGraphic.Add(InteractiveActionKind.Teleport, 184);
        RegisteredInteractive[] interactives = [first, second, otherCell, otherGraphic];
        using var viewer = new GameMessagingTests.Recipient(map);
        using var peer = new GameMessagingTests.Recipient(map);
        using var elsewhere = new GameMessagingTests.Recipient(map + 1);
        var codec = new GameCodec();

        await InteractiveTriggers.RestorePassagesAsync(target, InteractiveTriggers.ClosedState, interactives);
        Assert.Empty(viewer.Packets);
        Assert.Empty(peer.Packets);

        await InteractiveTriggers.RestorePassagesAsync(target, InteractiveTriggers.OpenState, interactives);
        foreach (var recipient in new[] { viewer, peer })
        {
            var events = recipient.Packets.Select(packet => codec.Decode(packet).Content).ToArray();
            Assert.Equal(2, events.Length);
            var firstUpdate = Assert.IsType<InteractiveElementUpdatedEvent>(events[0]).InteractiveElement!;
            Assert.Equal((101, -1, 184), (firstUpdate.ElementId, firstUpdate.ElementTypeId, Assert.Single(firstUpdate.EnabledSkills).SkillId));
            var secondUpdate = Assert.IsType<InteractiveElementUpdatedEvent>(events[1]).InteractiveElement!;
            Assert.Equal((102, -1, 184), (secondUpdate.ElementId, secondUpdate.ElementTypeId, Assert.Single(secondUpdate.EnabledSkills).SkillId));
        }
        Assert.Empty(elsewhere.Packets);
    }

    [Fact]
    public void Minotoror_gate_cells_match_enabled_teleport_sources()
    {
        long[] maps =
        [
            34475272, 34474248, 34473224, 34341128, 34342152,
            34475270, 34474246, 34473222, 34341126, 34342150,
            34475268, 34474244, 34473220, 34341124, 34342148,
            34475266, 34474242, 34473218, 34341122, 34342146,
            34475008, 34473984, 34472960, 34340864, 34341888, 34476296
        ];
        var engine = InteractiveTriggers.Engine.Parse(File.ReadAllText(Paths.ContentFile(InteractiveTriggers.AuthoredFile)),
            File.ReadAllText(Paths.ContentFile(InteractiveTriggers.GatesFile)));
        using var elements = JsonDocument.Parse(File.ReadAllText(Paths.Resolve("interactive_elements.json")));
        var routes = new HashSet<(long, int)>();
        foreach (string file in new[] { Paths.InteractiveTeleportsJson, Paths.WorldGraphTeleportsJson })
        {
            using var catalog = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var route in catalog.RootElement.GetProperty("routes").EnumerateArray())
                if (route.GetProperty("enabled").GetBoolean())
                    routes.Add((route.GetProperty("sourceMapId").GetInt64(), route.GetProperty("sourceCellId").GetInt32()));
        }

        var targets = maps.SelectMany(engine.TargetsOn).Where(t => t.Cells.Length > 0).ToArray();
        Assert.Equal(78, targets.Length);
        Assert.Equal(156, targets.Sum(t => t.Cells.Length));
        foreach (var target in targets)
        {
            var mapElements = elements.RootElement.GetProperty(target.Map.ToString()).EnumerateArray().ToArray();
            Assert.Contains(mapElements, e => e.GetProperty("e").GetInt32() == target.Element &&
                                              e.GetProperty("g").GetInt32() == 859);
            Assert.Equal(2, target.Cells.Length);
            foreach (int cell in target.Cells)
            {
                Assert.Contains(mapElements, e => e.GetProperty("c").GetInt32() == cell &&
                                                  e.GetProperty("g").GetInt32() == 3507);
                Assert.Contains((target.Map, cell), routes);
                Assert.True(engine.IsBlocked(target.Map, cell));
            }
        }
        Assert.False(engine.IsBlocked(34475272, 292)); // No gate identified.
        Assert.False(engine.IsBlocked(34475272, 455));
        engine.Apply(engine.Find(34476296, 456367)!);
        Assert.False(engine.IsBlocked(34476296, 431));
        Assert.False(engine.IsBlocked(34475272, 211));
    }
    private const string Triggers = """
        {"triggers":[
          {"map":1,"element":10,"targets":[{"targetMap":2,"element":20,"state":1,"timeoutSeconds":5}]},
          {"map":3,"element":11,"targets":[{"targetMap":2,"element":20,"state":0}]},
          {"map":1,"element":12,"targets":[{"element":12,"state":1,"timeoutSeconds":7}]}
        ]}
        """;
    private const string Gates = """{"gates":[{"map":2,"element":20,"cells":[100,101]}]}""";

    [Fact]
    public void Cross_map_targets_share_state_and_old_timeouts_cannot_undo_new_actions()
    {
        var engine = new InteractiveTriggers.Engine(InteractiveTriggerContent.Parse(Triggers, Gates));
        Assert.True(engine.IsBlocked(2, 100));
        var opened = Assert.Single(engine.Apply(engine.Find(1, 10)!));
        Assert.False(engine.IsBlocked(2, 100));
        Assert.Empty(engine.Apply(engine.Find(1, 10)!));
        var closed = Assert.Single(engine.Apply(engine.Find(3, 11)!));
        Assert.Equal(0, closed.State);
        Assert.Null(engine.Expire(opened));
        Assert.True(engine.IsBlocked(2, 101));
    }

    [Fact]
    public void Movement_may_leave_a_closed_gate_but_cannot_cross_or_enter_it()
    {
        static bool Blocked(int cell) => cell == 100;
        Assert.False(WorldMoveHandler.CrossesClosedGate([100, 101], 100, Blocked));
        Assert.True(WorldMoveHandler.CrossesClosedGate([99, 100, 101], 99, Blocked));
        Assert.True(WorldMoveHandler.CrossesClosedGate([100], 99, Blocked));
    }

    [Fact]
    public void Self_target_timeout_is_its_own_action_and_reopens_after_expiry()
    {
        var engine = new InteractiveTriggers.Engine(InteractiveTriggerContent.Parse(Triggers, Gates));
        var change = Assert.Single(engine.Apply(engine.Find(1, 12)!));
        Assert.Equal(7, change.TimeoutSeconds);
        Assert.NotNull(engine.Expire(change));
        Assert.Single(engine.Apply(engine.Find(1, 12)!));
    }

    [Fact]
    public void Gate_cells_keep_original_walkability_but_legacy_obstacles_are_explicitly_freed()
    {
        var target = new InteractiveTriggerContent.Target(2, 20, [50], [100, 101]);
        var opened = InteractiveTriggers.ObstacleUpdates(target, 1, c => c == 100);
        Assert.Equal(new[] { new MapObstacle(50, MapObstacleState.ObstacleOpened),
            new MapObstacle(100, MapObstacleState.ObstacleOpened) }, opened);
    }

    [Fact]
    public void Shared_legacy_obstacles_are_resolved_across_all_actions()
    {
        const string triggers = """
            {"triggers":[
              {"map":1,"element":1,"targets":[{"targetMap":2,"element":20,"state":1}]},
              {"map":3,"element":3,"targets":[{"targetMap":2,"element":20,"state":0,"obstacles":[45]}]}
            ]}
            """;
        var engine = new InteractiveTriggers.Engine(InteractiveTriggerContent.Parse(triggers, """{"gates":[]}"""));
        Assert.True(engine.IsBlocked(2, 45));
        var change = Assert.Single(engine.Apply(engine.Find(1, 1)!));
        Assert.Equal(0, change.TimeoutSeconds);
        Assert.True(engine.IsOpenedObstacle(2, 45));
        Assert.False(engine.IsBlocked(2, 45));
    }

    [Fact]
    public void Shared_target_conflicts_and_nonbinary_gate_states_are_rejected()
    {
        const string conflicting = """
            {"triggers":[
              {"map":1,"element":1,"targets":[{"element":20,"state":1,"obstacles":[10]}]},
              {"map":1,"element":2,"targets":[{"element":20,"state":0,"obstacles":[11]}]}
            ]}
            """;
        Assert.Throws<InvalidDataException>(() => InteractiveTriggerContent.Parse(conflicting, """{"gates":[]}"""));
        Assert.Throws<InvalidDataException>(() => InteractiveTriggerContent.Parse(
            """{"triggers":[{"map":1,"element":1,"targets":[{"targetMap":2,"element":20,"state":2}]}]}""", Gates));
    }

    [Fact]
    public void Plate_gate_element_and_obstacle_collisions_are_rejected()
    {
        var definitions = InteractiveTriggerContent.Parse(Triggers, Gates);
        var plate = new PlateGates.Gate { MapId = 2, Elements = [30], Obstacles = [100], Plates = [1] };
        Assert.Throws<InvalidDataException>(() =>
            InteractiveTriggers.ValidatePlateConflicts(definitions, map => map == 2 ? plate : null));
        plate = new PlateGates.Gate { MapId = 2, Elements = [20], Obstacles = [], Plates = [1] };
        Assert.Throws<InvalidDataException>(() =>
            InteractiveTriggers.ValidatePlateConflicts(definitions, map => map == 2 ? plate : null));
    }

    [Theory]
    [InlineData("""{"gates":[{"map":2,"element":20,"cells":[560]}]}""")]
    [InlineData("""{"gates":[{"map":2,"element":20,"cells":[1]},{"map":2,"element":21,"cells":[1]}]}""")]
    public void Invalid_or_overlapping_gate_cells_are_rejected(string gates)
        => Assert.Throws<InvalidDataException>(() => InteractiveTriggerContent.Parse(Triggers, gates));
}
