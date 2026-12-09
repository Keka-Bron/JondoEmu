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
    public async Task A_viewer_in_a_fight_or_on_another_map_is_told_nothing()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_103, Centre);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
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
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4441)]));
            told.Clear();

            viewer.State.MapId = East;      // walked across the edge into the watched map
            OpenWorldView.Arrived(viewer);
            for (int i = 0; i < 50 && told.Count == 0; i++) await Task.Delay(10);

            // The entered map's actors come under their own ids now: their aliases go, and it is no longer watched.
            Assert.Contains(told, message => message is ContextRemoveElementEvent removed && removed.ElementId == OpenWorldView.Alias(East, -4441));
            Assert.DoesNotContain((long)East, OpenWorldView.Watched());

            // The map left is a neighbour now, asked like any other.
            told.Clear();
            Assert.True(await OpenWorldView.RequestAsync(viewer, Centre));
            await OpenWorldView.ForwardAsync(Centre, new GameRolePlayShowActorsEvent([Actor(-4442)]));
            Assert.Contains(told, message => message is GameRolePlayShowActorsEvent);
        }
        finally { SessionRegistry.Unregister(viewer); OpenWorldView.Forget(viewer); }
    }

    [Fact]
    public async Task Minus_a_map_removes_what_was_shown_of_it()
    {
        if (!World()) return;   // no world data
        var (viewer, told) = Viewer(9_300_104, Centre);
        try
        {
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4421), Actor(-4422, 231)]));
            told.Clear();

            Assert.True(await OpenWorldView.RequestAsync(viewer, -East));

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
            told.Clear();
            await OpenWorldView.ForwardAsync(East, new GameRolePlayShowActorsEvent([Actor(-4424)]));
            Assert.True(await OpenWorldView.RequestAsync(viewer, 0));
            Assert.Contains(told, message => message is ContextRemoveElementEvent removed && removed.ElementId == OpenWorldView.Alias(East, -4424));
            told.Clear();
            Assert.True(await OpenWorldView.RequestAsync(viewer, 0));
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
            Assert.True(await OpenWorldView.RequestAsync(viewer, 999_999_991));     // no such map
            Assert.Empty(told);
            Assert.Empty(OpenWorldView.Watched());

            ServerSettings.UseForTests(new() { OpenWorld = false });
            Assert.True(await OpenWorldView.RequestAsync(viewer, East));     // let pass, nothing shown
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
