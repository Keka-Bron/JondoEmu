using System.Reflection;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// An explicitly animated opening needs a closed placement before its first
/// update. Ordinary passive passages retain their map drawing.
/// </summary>
[Collection(ReplacedServerTables.Name)]
public sealed class ExplicitOpeningPlacementTests
{
    private const long Mine = 173670915;
    private const int Rock = 509515, Boulder = 509514, Mouth = 509525;

    private static GameSession Load(long map)
    {
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        Assert.NotNull(MapManager.GetMapInfo(map));
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveMessages.Forget();
        InteractiveRegistry.Initialize();
        var session = GameSession.SinSocket();
        session.State.MapId = map;
        session.State.CharacterLevel = 200;
        session.State.Quests = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
        return session;
    }

    [Fact]
    public void The_native_boulder_is_closed_before_inspection_without_placing_the_passage()
    {
        var session = Load(Mine);
        using var context = SessionContext.Push(session);
        var opening = InteractiveMessages.Of(Mine, Rock);
        Assert.NotNull(opening);
        Assert.Equal(Boulder, opening!.Opens);
        Assert.Equal(172, Interactives.ByElementId(Mine, Boulder).Cell);
        Assert.True(TeleportManager.TryGet(Mine, Mouth, out var route));
        Assert.False(ItemCriteria.Holds(route.Criterion));

        var first = MapInteractiveMessages.Snapshot(Mine, 0);
        Assert.Empty(Assert.Single(first.Elements, e => e.ElementId == Boulder).EnabledSkills);
        Assert.Equal(new StatedElement(Boulder, 172, 0, true),
            Assert.Single(first.States, s => s.ElementId == Boulder));
        Assert.Single(Assert.Single(first.Elements, e => e.ElementId == Mouth).EnabledSkills);
        Assert.DoesNotContain(first.States, s => s.ElementId == Mouth);
        Assert.False(ItemCriteria.Holds(route.Criterion));

        var repeated = MapInteractiveMessages.Snapshot(Mine, 0);
        Assert.Equal(new StatedElement(Boulder, 172, 0, true),
            Assert.Single(repeated.States, s => s.ElementId == Boulder));
        Assert.DoesNotContain(repeated.States, s => s.ElementId == Mouth);
        Assert.False(ItemCriteria.Holds(route.Criterion));
    }

    [Theory]
    [InlineData(Boulder, true)]
    [InlineData(471367, false)] // The castle's real door is not on this map.
    [InlineData(2000000000, false)] // No native element exists.
    public void Only_a_real_local_target_is_placed_once_when_two_controls_open_it(int target, bool local)
    {
        var session = Load(Mine);
        using var context = SessionContext.Push(session);
        var field = typeof(InteractiveMessages).GetField("_byElement", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = (Dictionary<(long Map, int Element), InteractiveMessages.Said>)field.GetValue(null)!;
        var opening = InteractiveMessages.Of(Mine, Rock)! with { Opens = target };
        var fixture = new Dictionary<(long Map, int Element), InteractiveMessages.Said>(previous)
        {
            [(Mine, Rock)] = opening,
            [(Mine, Mouth)] = opening
        };
        try
        {
            field.SetValue(null, fixture);
            InteractiveRegistry.Initialize();
            var snapshot = MapInteractiveMessages.Snapshot(Mine, 0);
            if (local)
            {
                Assert.Single(snapshot.Elements, e => e.ElementId == target);
                Assert.Equal(new StatedElement(Boulder, 172, 0, true),
                    Assert.Single(snapshot.States, s => s.ElementId == target));
            }
            else
            {
                Assert.DoesNotContain(snapshot.Elements, e => e.ElementId == target);
                Assert.DoesNotContain(snapshot.States, s => s.ElementId == target);
            }
            Assert.DoesNotContain(snapshot.States, s => s.ElementId == Mouth);
        }
        finally
        {
            field.SetValue(null, previous);
            InteractiveRegistry.Initialize();
        }
    }

    [Fact]
    public void An_existing_open_gate_placement_is_preserved_when_a_control_also_names_it()
    {
        const long map = 106694162;
        const int target = 482595, control = 482596;
        var session = Load(map);
        using var context = SessionContext.Push(session);
        Assert.True(PlateGates.IsGateElement(map, target));
        var native = Interactives.ByElementId(map, target);
        Assert.NotEqual(0, native.Id);
        var messages = typeof(InteractiveMessages).GetField("_byElement", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = (Dictionary<(long Map, int Element), InteractiveMessages.Said>)messages.GetValue(null)!;
        var untilField = typeof(PlateGates).GetField("_openUntil", BindingFlags.NonPublic | BindingFlags.Static)!;
        var windows = (Dictionary<long, DateTime>)untilField.GetValue(null)!;
        bool hadWindow = windows.TryGetValue(map, out var previousUntil);
        var fixture = new Dictionary<(long Map, int Element), InteractiveMessages.Said>(previous)
        {
            [(map, control)] = new(0, 0, 0, target, native.Cell, 1, [], [], [], 0, 114)
        };
        try
        {
            // Isolated manager state only: no characters, packets, timer, or
            // live gate are created. This fixture starts with an existing state1.
            windows[map] = DateTime.UtcNow.AddMinutes(1);
            messages.SetValue(null, fixture);
            InteractiveRegistry.Initialize();
            Assert.Equal(1, PlateGates.StateOf(map, target));
            var snapshot = MapInteractiveMessages.Snapshot(map, 0);
            Assert.Equal(new StatedElement(target, native.Cell, 1, true),
                Assert.Single(snapshot.States, s => s.ElementId == target));
            Assert.Single(snapshot.Elements, e => e.ElementId == target);
        }
        finally
        {
            messages.SetValue(null, previous);
            if (hadWindow) windows[map] = previousUntil;
            else windows.Remove(map);
            InteractiveRegistry.Initialize();
        }
    }
}
