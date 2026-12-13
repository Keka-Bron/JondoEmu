using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// Perche la-haut begins by inspecting the ground hole without taking its later
/// passage. Sharing the registered teleport must not discard that inspection's
/// native placement or duplicate the advertised action.
/// </summary>
[Collection("MapManager")]
public sealed class TebesSharedQuestTeleportTests
{
    private const int Quest = 1836, Inspection = 12134, Element = 509620;
    private const long Ground = 174851076;

    private static GameSession Load(long map, string? done = null)
    {
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        Assert.NotNull(MapManager.GetMapInfo(map));
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        var book = QuestEngine.Book;
        Assert.NotNull(book);
        var step = book!.Of(Quest)?.Steps.Single(s => s.Objectives.Any(o => o.Id == Inspection));
        Assert.NotNull(step);

        var session = GameSession.SinSocket();
        session.State.MapId = map;
        session.State.CharacterLevel = 200;
        var log = new QuestLog(book, () => 200, () => map);
        session.State.Quests = log;
        log.Restore(Quest, step!.Id, done, false);

        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveWays.Forget();
        InteractiveRegistry.Initialize();
        return session;
    }

    [Fact]
    public void Pending_inspection_keeps_one_action_and_its_placement_without_opening_the_passage()
    {
        var session = Load(Ground);
        using var context = SessionContext.Push(session);
        var binding = QuestEngine.Bindings.Of(Inspection);
        Assert.NotNull(binding);
        Assert.True(binding!.StayOnMap);
        Assert.True(TeleportManager.TryGet(Ground, Element, out var route));
        Assert.Equal("Qf=1836|(Qa=1836&Qo>12149)", route.Criterion);
        Assert.False(ItemCriteria.Holds(route.Criterion));

        var before = MapInteractiveMessages.Snapshot(Ground, 0);
        var declaration = Assert.Single(before.Elements, e => e.ElementId == Element);
        var skill = Assert.Single(declaration.EnabledSkills);
        Assert.Equal(114, skill.SkillId);
        var state = Assert.Single(before.States, s => s.ElementId == Element);
        Assert.Equal(234, state.CellId);
        Assert.Equal((int)ResourceState.Full, state.State);
        Assert.True(InteractiveRegistry.TryResolveUse(Ground, Element, skill.SkillInstanceUid,
            out _, out var action));
        Assert.Equal(InteractiveActionKind.Teleport, action.Kind);

        // The local test journal advances only the inspected objective; the route remains
        // locked until Fred's later dialogue. No live character or saved progress is used.
        var run = session.State.Quests!.Run(Quest)!;
        run.Done.Add(Inspection);
        var inspected = MapInteractiveMessages.Snapshot(Ground, 0);
        Assert.Single(Assert.Single(inspected.Elements, e => e.ElementId == Element).EnabledSkills);
        Assert.DoesNotContain(inspected.States, s => s.ElementId == Element);
        Assert.False(ItemCriteria.Holds(route.Criterion));

        run.Done.Add(12149);
        Assert.True(ItemCriteria.Holds(route.Criterion));
        var opened = MapInteractiveMessages.Snapshot(Ground, 0);
        Assert.Single(Assert.Single(opened.Elements, e => e.ElementId == Element).EnabledSkills);
        Assert.DoesNotContain(opened.States, s => s.ElementId == Element);
    }

    [Fact]
    public void Travel_objective_preserves_the_passive_routes_single_action_without_a_placement()
    {
        const long cliff = 174852100;
        const int rope = 509619;
        var session = Load(cliff, "12134,12144,12145,12161");
        using var context = SessionContext.Push(session);
        var binding = QuestEngine.Bindings.Of(12146);
        Assert.NotNull(binding);
        Assert.False(binding!.StayOnMap);
        Assert.True(QuestEngine.ShouldSee(binding));

        var snapshot = MapInteractiveMessages.Snapshot(cliff, 0);
        var declaration = Assert.Single(snapshot.Elements, e => e.ElementId == rope);
        Assert.Equal(114, Assert.Single(declaration.EnabledSkills).SkillId);
        Assert.DoesNotContain(snapshot.States, s => s.ElementId == rope);
    }
}
