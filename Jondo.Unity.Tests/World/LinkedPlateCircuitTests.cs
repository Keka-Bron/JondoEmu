using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;
using C = Jondo.Unity.Server.Managers.LinkedPlateCircuits;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// Candidate regression cases, not native cooperation evidence. The test timing,
/// scene states and fourth plate cell are deliberate fixtures, not official1832 data.
/// </summary>
[Collection(ReplacedServerTables.Name)]
public sealed class LinkedPlateCircuitTests
{
    private static readonly DateTime Epoch = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static C.Circuit Small(C.Activation policy = C.Activation.AllLeversWhileOccupied)
        => new("fixture", policy, TimeSpan.FromSeconds(10),
            [new(101, 11, 114, -1, [20, 21]), new(102, 12, 114, -1, [30, 31])],
            [new(201, [41], [41], [40], 0, 1), new(202, [42], [42], [41], 0, 1),
             new(203, [43], [43], [42], 0, 1), new(204, [44], [44], [43], 0, 1)]);
    [Fact]
    public void Three_order_levers_require_fresh_signals_from_distinct_present_characters()
    {
        var c = new C.Circuit("wells", C.Activation.SynchronizedLevers, TimeSpan.FromMinutes(1),
            [new(101, 11, 179, -1, [], "Qf=1916"), new(102, 12, 179, -1, [], "Qf=1917"),
             new(103, 13, 179, -1, [], "Qf=1918")], Small().Faces, SyncSeconds: 10);
        var w = new C.Window();
        var people = c.Banks.Select((b, i) => new C.Presence(Guid.NewGuid(), i + 1, b.Map, 30, 0)).ToArray();
        object? Use(int i, int time) => w.Pull(c, 101 + i, 11 + i, people, Epoch.AddSeconds(time), people[i].Session);
        Assert.Null(Use(0, 0));
        Assert.Null(Use(1, 1));
        Assert.Null(Use(2, 10)); // first expired
        people[1] = people[1] with { Revision = 1 };
        Assert.Null(Use(0, 10)); // second moved
        people[1] = people[1] with { Character = 1 };
        Assert.Null(Use(1, 10)); // duplicate character
        people[1] = people[1] with { Character = 2 };
        Assert.NotNull(Use(1, 11));
        Assert.True(w.IsOpen(Epoch.AddSeconds(12)));
        Assert.False(w.IsOpen(Epoch.AddSeconds(71)));
        Assert.Null(Use(1, 72));
    }

    private static C.Presence[] Four(C.Circuit circuit)
        => circuit.Banks.SelectMany(b => b.Plates.Select(cell => (b.Map, Cell: cell)))
            .Select((p, index) => new C.Presence(Guid.NewGuid(), index + 1, p.Map, p.Cell, 0)).ToArray();

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void Fewer_than_four_distinct_plate_occupants_never_open(int count)
    {
        var c = Small(); var w = new C.Window(); var people = Four(c).Take(count).ToArray();
        Assert.Null(w.Pull(c, 101, 11, people, Epoch));
        Assert.Null(w.Pull(c, 102, 12, people, Epoch));
        Assert.False(w.IsOpen(Epoch));
    }

    [Fact]
    public void Remote_lever_requires_both_occupied_rooms_and_the_correct_control()
    {
        var c = Small(C.Activation.AnyLever) with { RemoteLever = new(103, 13, 179, -1, []) };
        var w = new C.Window();
        var four = Four(c);
        Assert.Null(w.Pull(c, 101, 11, four, Epoch));
        Assert.Null(w.Pull(c, 103, 13, four.Take(3).ToArray(), Epoch));
        Assert.NotNull(w.Pull(c, 103, 13, four, Epoch));
        Assert.False(w.IsOpen(Epoch.AddSeconds(11)));
    }

    [Fact]
    public void A_puller_on_one_of_the_four_plates_does_not_require_a_fifth_character()
    {
        var c = Small(); var w = new C.Window(); var people = Four(c);
        Assert.Null(w.Pull(c, 101, 11, people, Epoch));
        Assert.NotNull(w.Pull(c, 102, 12, people, Epoch));
        Assert.True(w.IsOpen(Epoch));
        Assert.Equal(Epoch.AddSeconds(10), w.Until);
    }

    [Fact]
    public void A_single_control_is_sufficient_only_under_the_explicit_any_lever_policy()
    {
        var c = Small(C.Activation.AnyLever); var w = new C.Window();
        Assert.NotNull(w.Pull(c, 101, 11, Four(c), Epoch));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void A_duplicate_character_or_correct_cell_on_the_wrong_map_cannot_supply_the_fourth_plate(bool duplicate)
    {
        var c = Small(C.Activation.AnyLever); var w = new C.Window(); var people = Four(c);
        people[3] = duplicate ? people[3] with { Character = people[2].Character } : people[3] with { Map = 101 };
        Assert.Null(w.Pull(c, 101, 11, people, Epoch));
        Assert.False(w.IsOpen(Epoch));
    }

    [Fact]
    public void Leaving_and_returning_before_the_second_control_invalidates_the_old_signal()
    {
        var c = Small(); var w = new C.Window(); var people = Four(c);
        Assert.Null(w.Pull(c, 101, 11, people, Epoch));
        people[0] = people[0] with { Revision = 2 }; // same position after a real departure and return
        Assert.Null(w.Pull(c, 102, 12, people, Epoch.AddSeconds(1)));
        Assert.NotNull(w.Pull(c, 101, 11, people, Epoch.AddSeconds(2)));
    }

    [Fact]
    public async Task Simultaneous_valid_controls_claim_only_one_shared_window()
    {
        var c = Small(); var w = new C.Window(); var people = Four(c);
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() =>
            w.Pull(c, i % 2 == 0 ? 101 : 102, i % 2 == 0 ? 11 : 12, people, Epoch))));
        Assert.Single(results, token => token != null);
        Assert.Equal(Epoch.AddSeconds(10), w.Until);
    }

    [Fact]
    public void An_old_expiry_can_never_close_a_new_opening()
    {
        var c = Small(C.Activation.AnyLever); var w = new C.Window(); var people = Four(c);
        var first = Assert.IsType<object>(w.Pull(c, 101, 11, people, Epoch));
        Assert.False(w.Expire(first, Epoch.AddSeconds(9)));
        var second = Assert.IsType<object>(w.Pull(c, 102, 12, people, Epoch.AddSeconds(11)));
        Assert.NotSame(first, second);
        Assert.False(w.Expire(first, Epoch.AddSeconds(15)));
        Assert.True(w.IsOpen(Epoch.AddSeconds(15)));
        Assert.True(w.Expire(second, Epoch.AddSeconds(21)));
        Assert.False(w.IsOpen(Epoch.AddSeconds(21)));
        Assert.False(w.Expire(first, Epoch.AddSeconds(30)));
    }

    private static GameSession Session(long id, long map, int cell, bool transport = true)
    {
        var session = transport ? new GameSession(new GameCodec(), _ => Task.CompletedTask) : GameSession.SinSocket();
        session.BindAccount(900183200 + id, 1);
        session.State.CharacterId = 900183200 + id;
        session.State.MapId = map; session.State.CellId = cell;
        session.EnterWorld();
        return session;
    }

    [Fact]
    public void Only_stationary_world_characters_with_a_transport_can_count()
    {
        var c = Small();
        var valid = Session(1, 101, 20);
        var socketless = Session(2, 101, 21, false);
        var moving = Session(3, 102, 30); moving.State.PendingMovementMapId = 102; moving.State.PendingMovementCellId = 30;
        var fighting = Session(4, 102, 31); fighting.State.IsInFight = true;
        var spectator = Session(5, 101, 21); spectator.State.SpectatingFightId = 42;
        var outside = Session(6, 101, 21); outside.LeaveWorld();
        Assert.Equal(valid.CharacterId, Assert.Single(C.ReadOccupants(c, [valid, socketless, moving, fighting, spectator, outside])).Character);
    }

    [Fact]
    public void A_known_server_simulation_does_not_fill_a_plate_even_with_a_socket_transport()
    {
        var c = Small(); var bot = Session(9, 101, 20);
        var field = typeof(SimulatedPlayers).GetField("_accounts", BindingFlags.Static | BindingFlags.NonPublic)!;
        var accounts = (ConcurrentDictionary<long, int>)field.GetValue(null)!;
        Assert.True(accounts.TryAdd(bot.AccountId, 999));
        try { Assert.Empty(C.ReadOccupants(c, [bot])); }
        finally { accounts.TryRemove(bot.AccountId, out _); }
    }

    [Fact]
    public void A_return_to_the_same_cell_map_world_or_fight_state_changes_the_presence_revision()
    {
        var s = Session(10, 101, 20); long previous = s.State.PlatePresenceRevision;
        void Changed() { Assert.True(s.State.PlatePresenceRevision > previous); previous = s.State.PlatePresenceRevision; }
        s.State.CellId = 21; s.State.CellId = 20; Changed();
        s.State.PendingMovementMapId = 101; s.State.PendingMovementMapId = 0; Changed();
        s.State.MapId = 102; s.State.MapId = 101; Changed();
        s.State.IsInFight = true; s.State.IsInFight = false; Changed();
        s.State.SpectatingFightId = 2; s.State.SpectatingFightId = 0; Changed();
        s.LeaveWorld(); s.EnterWorld(); Changed();
    }

    private sealed class Configured : IDisposable
    {
        private readonly FieldInfo _field = typeof(C).GetField("_entries", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly object? _previous;
        internal C.Entry Entry { get; }
        internal Configured(C.Circuit circuit)
        {
            _previous = _field.GetValue(null);
            Entry = new(circuit); _field.SetValue(null, new[] { Entry });
        }
        public void Dispose() => _field.SetValue(null, _previous);
    }

    private static C.Circuit NativeElementsFixture()
        => new("native-elements-test-only", C.Activation.AnyLever, TimeSpan.FromMinutes(5),
            // 300 is deliberately a fixture cell, NOT a claim about the unresolved air plate.
            [new(175642882, 509657, 114, -1, [323, 229]), new(175645698, 509661, 114, -1, [372, 300])],
            [new(175642624, [509656], [509656], [433], 0, 1), new(175639553, [509662], [509662], [113], 0, 1),
             new(175644672, [509659], [509659], [144], 0, 1), new(175641601, [509663], [509663], [517], 0, 1)]);

    private static void LoadNativeMaps()
    {
        MapManager.Initialize(); Interactives.Initialize(); TeleportManager.Initialize(); Resources.Initialize();
        InteractiveMessages.Forget(); InteractiveRegistry.Initialize();
    }

    [Fact]
    public void Every_face_shares_the_window_in_arrival_snapshots_and_closed_passage_checks()
    {
        LoadNativeMaps(); var c = NativeElementsFixture();
        using var fixture = new Configured(c);
        var viewer = Session(20, c.Faces[0].Map, 300);
        using var context = SessionContext.Push(viewer);
        var sourceType = typeof(MapInformationMessages).GetNestedType("LiveSource", BindingFlags.NonPublic)!;
        var source = (IMapInformationSource)Activator.CreateInstance(sourceType, true)!;
        foreach (var face in c.Faces) Assert.False(PlateGates.MayPass(face.Map, face.Elements.Single()));
        var token = Assert.IsType<object>(fixture.Entry.Window.Pull(c, c.Banks[0].Map, c.Banks[0].Lever, Four(c), DateTime.UtcNow));
        foreach (var face in c.Faces)
        {
            viewer.State.MapId = face.Map;
            int element = face.Elements.Single();
            Assert.True(PlateGates.MayPass(face.Map, element));
            Assert.Equal(new StatedElement(element, Interactives.ByElementId(face.Map, element).Cell, face.OpenState, true),
                Assert.Single(MapInteractiveMessages.Snapshot(face.Map, viewer.AccountId).States, s => s.ElementId == element));
            Assert.Contains(new MapObstacle(face.Obstacles.Single(), MapObstacleState.ObstacleOpened), source.Obstacles(face.Map));
        }
        Assert.True(fixture.Entry.Window.Expire(token, fixture.Entry.Window.Until));
        foreach (var face in c.Faces)
        {
            viewer.State.MapId = face.Map;
            Assert.False(PlateGates.MayPass(face.Map, face.Elements.Single()));
            Assert.Equal(face.ClosedState, Assert.Single(MapInteractiveMessages.Snapshot(face.Map, viewer.AccountId).States,
                s => s.ElementId == face.Elements.Single()).State);
            Assert.Contains(new MapObstacle(face.Obstacles.Single(), MapObstacleState.ObstacleClosed), source.Obstacles(face.Map));
        }
    }

    [Fact]
    public async Task A_refused_native_lever_click_is_acknowledged_and_keeps_its_declared_skill()
    {
        LoadNativeMaps(); var c = NativeElementsFixture();
        using var fixture = new Configured(c);
        var bytes = new List<byte[]>(); var codec = new GameCodec();
        var s = new GameSession(codec, packet => { bytes.Add(packet); return Task.CompletedTask; });
        s.BindAccount(900183230, 1); s.State.CharacterId = 900183230; s.State.MapId = c.Banks[0].Map; s.State.CellId = c.Banks[0].Plates[0];
        s.EnterWorld(); Assert.True(SessionRegistry.Register(s));
        try
        {
            using var context = SessionContext.Push(s);
            var bank = c.Banks[0];
            await InteractiveActionHandler.UseAsync(s, new(Interactives.SkillInstanceOf(bank.Lever), bank.Lever, null));
            Assert.False(fixture.Entry.Window.IsOpen(DateTime.UtcNow));
            Assert.Contains(bytes, b => b.SequenceEqual(codec.Encode(new(InteractiveUseMessages.Started(s, bank.Lever, bank.Skill), null))));
            Assert.Contains(bytes, b => b.SequenceEqual(codec.Encode(new(InteractiveUseMessages.Ended(bank.Lever), null))));
            var expected = MapInteractiveMessages.Declaration(bank.Lever, bank.Type,
                [new(bank.Skill, Interactives.SkillInstanceOf(bank.Lever), null)], true);
            Assert.Contains(bytes, b => b.SequenceEqual(codec.Encode(new(new InteractiveElementUpdatedEvent(expected), null))));
            var declared = Assert.Single(MapInteractiveMessages.Snapshot(s.MapId, s.AccountId).Elements, e => e.ElementId == bank.Lever);
            Assert.Equal(expected.ElementTypeId, declared.ElementTypeId);
            Assert.Equal(expected.EnabledSkills, declared.EnabledSkills);
            Assert.Null(s.State.Quests);
        }
        finally { SessionRegistry.Unregister(s); s.LeaveWorld(); }
    }

    [Fact]
    public async Task Four_registered_sessions_use_both_native_controls_and_open_all_faces_without_a_quest_tick()
    {
        LoadNativeMaps(); var c = NativeElementsFixture() with { Policy = C.Activation.AllLeversWhileOccupied };
        using var fixture = new Configured(c);
        var players = c.Banks.SelectMany(bank => bank.Plates.Select(cell => (bank.Map, Cell: cell)))
            .Select((place, index) => Session(40 + index, place.Map, place.Cell)).ToArray();
        try
        {
            foreach (var player in players) Assert.True(SessionRegistry.Register(player));
            for (int i = 0; i < c.Banks.Length; i++)
            {
                var bank = c.Banks[i]; var puller = players.Single(p => p.MapId == bank.Map && p.State.CellId == bank.Plates[0]);
                await InteractiveActionHandler.UseAsync(puller, new(Interactives.SkillInstanceOf(bank.Lever), bank.Lever, null));
                Assert.Equal(i == 1, fixture.Entry.Window.IsOpen(DateTime.UtcNow));
            }
            foreach (var face in c.Faces) Assert.True(PlateGates.MayPass(face.Map, face.Elements.Single()));
            foreach (var player in players) Assert.Null(player.State.Quests);
        }
        finally
        {
            foreach (var player in players) { SessionRegistry.Unregister(player); player.LeaveWorld(); }
            C.Forget(); await C.ReloadSettled;
        }
    }

    [Fact]
    public async Task Reload_closes_the_old_faces_and_invalidates_the_old_timer()
    {
        LoadNativeMaps(); var c = NativeElementsFixture();
        using var fixture = new Configured(c);
        var token = Assert.IsType<object>(fixture.Entry.Window.Pull(c, c.Banks[0].Map, c.Banks[0].Lever, Four(c), DateTime.UtcNow));
        var received = new List<byte[]>(); var codec = new GameCodec();
        var viewer = new GameSession(codec, packet => { received.Add(packet); return Task.CompletedTask; });
        viewer.BindAccount(900183270, 1); viewer.State.CharacterId = 900183270;
        viewer.State.MapId = c.Faces[0].Map; viewer.EnterWorld();
        Assert.True(SessionRegistry.Register(viewer));
        try
        {
            C.Forget(); await C.ReloadSettled;
            Assert.False(fixture.Entry.Window.IsOpen(DateTime.UtcNow));
            Assert.False(fixture.Entry.Window.Owns(token));
            var face = c.Faces[0]; int element = face.Elements.Single();
            var closed = new StatedElementUpdatedEvent(new(element, Interactives.ByElementId(face.Map, element).Cell, face.ClosedState, true));
            Assert.Contains(received, bytes => bytes.SequenceEqual(codec.Encode(new(closed, null))));
            Assert.Contains(received, bytes => bytes.SequenceEqual(codec.Encode(new(new MapObstacleUpdateEvent(
                [new(face.Obstacles.Single(), MapObstacleState.ObstacleClosed)]), null))));
        }
        finally { SessionRegistry.Unregister(viewer); viewer.LeaveWorld(); }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"circuits\":[{\"id\":\"pending\",\"activation\":null,\"openSeconds\":null}]}")]
    public void An_incomplete_official_contract_has_no_inferred_activation_or_duration(string json)
        => Assert.ThrowsAny<Exception>(() => C.Parse(json));
}
