using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Combat;
using Xunit;

namespace Jondo.Unity.Tests.Sessions;

[CollectionDefinition("open world view", DisableParallelization = true)]
public sealed class OpenWorldViewCollection;

/// <summary>
/// The neighbour view of a client that draws the maps around its own (OpenWorldView): the aliases, what a
/// watched map's audience is told that reaches the viewer, and when the view ends.
/// </summary>
[Collection("open world view")]
public class OpenWorldViewTests : System.IDisposable
{
    private readonly ServerSettings _before = ServerSettings.Current;

    /// <summary>The view is the experimental open world, off unless the owner turns it on.</summary>
    public OpenWorldViewTests() => ServerSettings.UseForTests(new() { OpenWorld = true });

    public void Dispose() => ServerSettings.UseForTests(_before);

    private const int Centre = 191105026, East = 191106050;     // two outdoor maps side by side

    private static bool World()
    {
        if (MapManager.GetMapInfo(Centre) == null) MapManager.Initialize();
        return MapManager.GetMapInfo(Centre) != null && MapManager.GetMapInfo(East) != null;
    }

    private static (GameSession Session, List<GameEvent> Told) Viewer(long character, long map)
    {
        var told = new List<GameEvent>();
        var session = new GameSession(new CombatRecordingCodec(frame => { if (frame.Content is GameEvent message) told.Add(message); }),
            CombatRecordingCodec.RequireTypedPacketAsync);
        session.BindAccount(character, 1);
        session.State.CharacterId = character;
        session.State.MapId = map;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        return (session, told);
    }

    private static ActorPositionInformation Actor(long id, int cell = 230)
        => new(new EntityDisposition(cell, Direction.SouthEast, null, null), null, id);

    [Fact]
    public void An_alias_carries_its_map_and_stays_the_same()
    {
        long alias = OpenWorldView.Alias(East, 77);

        Assert.True(OpenWorldView.IsAlias(alias));
        Assert.Equal(East, OpenWorldView.MapOf(alias));
        Assert.Equal(alias, OpenWorldView.Alias(East, 77));
        Assert.NotEqual(alias, OpenWorldView.Alias(East, 78));
        Assert.NotEqual(alias, OpenWorldView.Alias(Centre, 77));
        Assert.Equal(alias, (long)(double)alias);       // the client holds ids in doubles
        Assert.False(OpenWorldView.IsAlias(-20002));
        Assert.False(OpenWorldView.IsAlias(9_300_100));
    }

    [Fact]
    public async Task A_watched_map_is_told_under_aliases_to_who_asked_only()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_101, Centre);
        var (other, heard) = Viewer(9_300_102, Centre);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ShownAsync(viewer);
            Assert.Contains((long)East, OpenWorldView.Watched());
            told.Clear();
            long alias = OpenWorldView.Alias(East, -4401);

            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4401)]));
            var shown = Assert.Single(Assert.IsType<GameRolePlayShowActorsEvent>(Assert.Single(told)).Actors);
            Assert.Equal(alias, shown.ActorId);
            Assert.Equal(230, shown.Disposition.CellId);

            await OpenWorldView.ForwardAsync(East, new GameMapMovementEvent([230, 244], -4401, false));
            Assert.Equal(alias, Assert.IsType<GameMapMovementEvent>(told[^1]).CharacterId);
            await OpenWorldView.ForwardAsync(East, new MapChangeOrientationEvent(-4401, Direction.West));
            Assert.Equal(alias, Assert.IsType<MapChangeOrientationEvent>(told[^1]).ActorId);

            // An actor the view was never shown, a fight's own message, another map: nothing.
            int before = told.Count;
            await OpenWorldView.ForwardAsync(East, new GameMapMovementEvent([10, 11], -4402, false));
            await OpenWorldView.ForwardAsync(East, new GameMapMovementEvent([230, 244], -4401, false), fightId: 5);
            await OpenWorldView.ForwardAsync(East + 1, new GameMapMovementEvent([230, 244], -4401, false));
            Assert.Equal(before, told.Count);

            await OpenWorldView.ForwardAsync(East, new ContextRemoveElementEvent(-4401));
            Assert.Equal(alias, Assert.IsType<ContextRemoveElementEvent>(told[^1]).ElementId);
            before = told.Count;
            await OpenWorldView.ForwardAsync(East, new ContextRemoveElementEvent(-4401));
            Assert.Equal(before, told.Count);

            Assert.Empty(heard);
        }
        finally
        {
            SessionRegistry.Unregister(viewer);
            SessionRegistry.Unregister(other);
        }
    }

    [Fact]
    public async Task A_watched_maps_things_are_told_with_their_state_and_each_change_of_it()
    {
        if (!World()) return;   // no world data
        // An outdoor map with things that have a state (a field, a tree) and an outdoor map beside it to watch it from.
        var (viewer, told) = Viewer(9_300_107, Centre);
        long field = 0, from = 0;
        StatedMapUpdateEvent? expected = null;
        foreach (var info in MapManager.Maps.Values.Where(m => m.Outdoor).OrderBy(m => m.MapId).Take(4000))
        {
            var beside = MapManager.Maps.Values.FirstOrDefault(m => m.Outdoor && m.PosX == info.PosX + 1 && m.PosY == info.PosY && m.MapId != info.MapId);
            if (beside == null || OpenWorldView.StatesOf(viewer, info.MapId) is not { } states) continue;
            (field, from, expected) = (info.MapId, beside.MapId, states);
            break;
        }
        Assert.NotNull(expected);
        viewer.State.MapId = from;
        try
        {
            // Asked: the map's things as one entering it would be told, before its actors.
            Assert.True(await OpenWorldView.RequestAsync(viewer, (int)field));
            await OpenWorldView.ShownAsync(viewer);
            var first = Assert.IsType<StatedMapUpdateEvent>(told[0]);
            Assert.Single(told.OfType<StatedMapUpdateEvent>());
            Assert.Equal(expected.StatedElements.Select(e => e.ElementId), first.StatedElements.Select(e => e.ElementId));
            Assert.Equal(OpenWorldView.MapHeader(field), first.StatedElements[0]);     // whose things: ids repeat between maps
            Assert.Equal((int)field, first.StatedElements[0].CellId);
            Assert.All(first.StatedElements.Skip(1), e => { Assert.True(e.ElementId > 0); Assert.False(e.OnCurrentMap); });

            // A change on the watched map: told the same way, never as the current map's own message.
            told.Clear();
            await OpenWorldView.ForwardAsync(field, new StatedElementUpdatedEvent(new(514620, 300, 1, true)));
            var change = Assert.IsType<StatedMapUpdateEvent>(Assert.Single(told)).StatedElements;
            Assert.Equal([OpenWorldView.MapHeader(field), new StatedElement(514620, 300, 1, false)], change);

            // Another map's, or the message with nothing in it: nothing.
            told.Clear();
            await OpenWorldView.ForwardAsync(field + 1, new StatedElementUpdatedEvent(new(514620, 300, 1, true)));
            await OpenWorldView.ForwardAsync(field, new StatedElementUpdatedEvent(null));
            Assert.Empty(told);
        }
        finally { SessionRegistry.Unregister(viewer); OpenWorldView.Forget(viewer); }
    }

    [Fact]
    public async Task Shared_quest_harvests_update_every_neighbour_view_on_depletion_and_regrowth()
    {
        const int from = 88084749, map = 88084237, element = 484019;
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        Jondo.Unity.Server.Managers.Quests.Load();
        Jondo.Unity.Server.Managers.Quests.ReloadContent();
        Interactives.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        var (viewer, told) = Viewer(9_300_141, from);
        var (peer, heard) = Viewer(9_300_142, from);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, map));
            Assert.True(await OpenWorldView.RequestAsync(peer, map));
            await OpenWorldView.ShownAsync(viewer);
            await OpenWorldView.ShownAsync(peer);
            told.Clear();
            heard.Clear();
            var held = Resources.TryHold(new Resources.Resource { MapId = map, ElementId = element }, viewer.CharacterId);
            Assert.NotNull(held);
            Assert.True(Resources.Spend(held!, Resources.Regrowth));
            var at = Assert.IsType<System.DateTime>(Resources.RegrowsAt(map, element));
            await QuestHarvests.PublishAsync(map, element);
            foreach (var messages in new[] { told, heard })
            {
                var states = Assert.IsType<StatedMapUpdateEvent>(Assert.Single(messages)).StatedElements;
                Assert.Equal(OpenWorldView.MapHeader(map), states[0]);
                Assert.Equal(element, states[1].ElementId);
                Assert.Equal(1, states[1].State);
            }
            told.Clear();
            heard.Clear();
            Assert.True(await QuestHarvests.RegrowAsync(map, element, at, at));
            foreach (var messages in new[] { told, heard })
                Assert.Equal(0, Assert.IsType<StatedMapUpdateEvent>(Assert.Single(messages)).StatedElements[1].State);
        }
        finally
        {
            SessionRegistry.Unregister(viewer);
            SessionRegistry.Unregister(peer);
            OpenWorldView.Forget(viewer);
            OpenWorldView.Forget(peer);
        }
    }

    [Fact]
    public async Task A_viewer_in_a_fight_or_on_another_map_is_told_nothing()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_103, Centre);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ShownAsync(viewer);
            told.Clear();
            var show = new GameRolePlayShowActorsEvent([Actor(-4411)]);

            viewer.State.FightId = 31;
            await OpenWorldView.ForwardAsync(East, show);
            Assert.Empty(told);
            Assert.DoesNotContain((long)East, OpenWorldView.Watched());

            viewer.State.FightId = 0;
            viewer.State.MapId = East;      // walked on: the view was of the map it left
            await OpenWorldView.ForwardAsync(East, show);
            Assert.Empty(told);

            viewer.State.MapId = Centre;
            await OpenWorldView.ForwardAsync(East, show);
            Assert.Single(told);

            OpenWorldView.Arrived(viewer);  // the client asked for its own map again: it forgot every actor
            await OpenWorldView.ForwardAsync(East, show);
            Assert.Single(told);
        }
        finally { SessionRegistry.Unregister(viewer); }
    }

    [Fact]
    public async Task A_walk_into_a_watched_map_keeps_the_view_and_removes_that_maps_aliases()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_106, Centre);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ShownAsync(viewer);
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4441)]));
            told.Clear();

            viewer.State.MapId = East;      // walked across the edge into the watched map
            OpenWorldView.Arrived(viewer);
            await OpenWorldView.ShownAsync(viewer);

            // The entered map's actors come under their own ids now: their aliases go, and it is no longer watched.
            Assert.Contains(told, message => message is ContextRemoveElementEvent removed && removed.ElementId == OpenWorldView.Alias(East, -4441));
            Assert.DoesNotContain((long)East, OpenWorldView.Watched());

            // The map left is a neighbour now, asked like any other.
            told.Clear();
            Assert.True(await OpenWorldView.RequestAsync(viewer, Centre));
            await OpenWorldView.ShownAsync(viewer);
            await OpenWorldView.ForwardAsync(Centre, new GameRolePlayShowActorsEvent([Actor(-4442)]));
            Assert.Contains(told, message => message is GameRolePlayShowActorsEvent);
        }
        finally { SessionRegistry.Unregister(viewer); OpenWorldView.Forget(viewer); }
    }

    [Fact]
    public async Task A_request_does_not_wait_for_its_paced_batches_and_a_map_asked_again_keeps_its_actors()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_106, Centre);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ShownAsync(viewer);
            // More actors than one batch of removals: the second batch waits a gap.
            var actors = Enumerable.Range(0, 14).Select(i => Actor(-4460 - i, 200 + i)).ToArray();
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent(actors));
            told.Clear();

            // The session's next request is read as soon as this one returns (the walk's end at an edge
            // stood up to 180 ms behind a neighbour's batches): the removals are still going.
            Assert.True(await OpenWorldView.RequestAsync(viewer, -East));
            Assert.False(OpenWorldView.ShownAsync(viewer).IsCompleted);

            // Asked for again before the last removals went: those are shown again, not removed.
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent(actors));
            await OpenWorldView.ShownAsync(viewer);
            foreach (var actor in actors)
            {
                long alias = OpenWorldView.Alias(East, actor.ActorId);
                int lastRemoval = told.FindLastIndex(message => message is ContextRemoveElementEvent gone && gone.ElementId == alias);
                int lastShow = told.FindLastIndex(message => message is GameRolePlayShowActorsEvent shown && shown.Actors.Any(a => a.ActorId == alias));
                Assert.True(lastShow > lastRemoval, $"actor {actor.ActorId} ends removed");
            }
        }
        finally { SessionRegistry.Unregister(viewer); }
    }

    [Fact]
    public async Task Minus_a_map_removes_what_was_shown_of_it()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_104, Centre);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ShownAsync(viewer);
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4421), Actor(-4422, 231)]));
            told.Clear();

            Assert.True(await OpenWorldView.RequestAsync(viewer, -East));

            await OpenWorldView.ShownAsync(viewer);

            Assert.All(told, message => Assert.IsType<ContextRemoveElementEvent>(message));
            var gone = told.Cast<ContextRemoveElementEvent>().Select(message => message.ElementId).ToList();
            Assert.Contains(OpenWorldView.Alias(East, -4421), gone);
            Assert.Contains(OpenWorldView.Alias(East, -4422), gone);
            Assert.DoesNotContain((long)East, OpenWorldView.Watched());
            told.Clear();
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4423)]));
            Assert.Empty(told);

            // Zero ends them all, and a second end has nothing left to remove.
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ShownAsync(viewer);
            told.Clear();
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4424)]));
            Assert.True(await OpenWorldView.RequestAsync(viewer, 0));
            await OpenWorldView.ShownAsync(viewer);
            Assert.Contains(told, message => message is ContextRemoveElementEvent removed && removed.ElementId == OpenWorldView.Alias(East, -4424));
            told.Clear();
            Assert.True(await OpenWorldView.RequestAsync(viewer, 0));
            await OpenWorldView.ShownAsync(viewer);
            Assert.Empty(told);
        }
        finally { SessionRegistry.Unregister(viewer); }
    }

    [Fact]
    public async Task A_map_that_is_not_near_is_let_pass_and_the_setting_turns_the_view_off()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_105, Centre);
        var previous = ServerSettings.Current;
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, 999_999_991));
            await OpenWorldView.ShownAsync(viewer);     // no such map
            Assert.Empty(told);
            Assert.Empty(OpenWorldView.Watched());

            ServerSettings.UseForTests(new() { OpenWorld = false });
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ShownAsync(viewer);     // let pass, nothing shown
            Assert.Empty(told);
            Assert.Empty(OpenWorldView.Watched());
        }
        finally
        {
            ServerSettings.UseForTests(previous);
            SessionRegistry.Unregister(viewer);
        }
    }

    [Fact]
    public void The_open_world_mod_is_served_only_while_the_setting_is_on()
    {
        Assert.Equal(["A.dll", ServerSettings.OpenWorldClientDll], new ServerSettings { OpenWorld = true, ClientMods = ["A.dll"] }.ServedClientMods());
        Assert.Equal(["A.dll"], new ServerSettings { ClientMods = ["jondoopenworld.dll", "A.dll"] }.ServedClientMods());
        Assert.False(new ServerSettings().OpenWorld);
    }
}
