using System.Reflection;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// Une mine de deterre inspects the small rock, opens a separate animated boulder,
/// then enters through the native cave mouth. The first successful inspection
/// must expose that mouth without transporting or requiring another inspection.
/// </summary>
[Collection(ReplacedServerTables.Name)]
public sealed class QuestInspectionOpeningTests
{
    private const int Quest = 1817, Step = 2456, Inspection = 11923;
    private const int Rock = 509515, Boulder = 509514, Mouth = 509525;
    private const long Entrance = 173670915, Corridor = 173939458;
    private const long Character = 8_906_181_701;
    private static readonly Jondo.Unity.Protocol.Game.Wire.GameCodec Codec = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native_inspection_opens_on_the_first_eligible_click_and_cannot_skip_the_prior_dialogue(bool ready)
    {
        Assert.True(File.Exists(Paths.WorldDb), "The integration fixture needs the source test database.");
        if (MapManager.GetMapInfo(Entrance) == null) MapManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveMessages.Forget();
        InteractiveRegistry.Initialize();
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Entrance, "QuestInspectionOpening");
            var session = pipe.Session;
            session.State.CharacterLevel = 200;
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
            session.State.Quests = log;
            // All real earlier objectives, except Ray's immediate instruction in the
            // negative case. This is an isolated test journal, never a live character.
            log.Restore(Quest, Step, string.Join(",", Enumerable.Range(11903, ready ? 20 : 19)), false);
            var run = log.Run(Quest)!;
            int before = run.Done.Count;
            using var context = SessionContext.Push(session);
            var binding = QuestEngine.Bindings.Of(Inspection);
            Assert.NotNull(binding);
            Assert.True(binding!.StayOnMap);
            Assert.Contains(11922, binding.AfterObjectives);
            var scene = InteractiveMessages.Of(Entrance, Rock);
            Assert.NotNull(scene);
            Assert.Equal((Boulder, 172, 1), (scene!.Opens, scene.OpensCell, scene.OpensState));
            Assert.True(TeleportManager.TryGet(Entrance, Mouth, out var route));
            Assert.Equal(Corridor, route.DestinationMapId);
            Assert.False(ItemCriteria.Holds(route.Criterion));
            var snapshot = MapInteractiveMessages.Snapshot(Entrance, session.AccountId);
            Assert.Contains(snapshot.Elements, element => element.ElementId == Boulder);
            Assert.Equal(new StatedElement(Boulder, 172, 0, true),
                Assert.Single(snapshot.States, state => state.ElementId == Boulder));

            await InteractiveActionHandler.UseAsync(session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(Rock), Rock, null));
            var first = await FramesThroughSentinel(pipe);
            Assert.Equal(ready, log.ObjectiveDone(Inspection));
            Assert.Equal(before + (ready ? 1 : 0), run.Done.Count);
            Assert.Equal(Entrance, session.MapId);
            Assert.Equal(ready, ItemCriteria.Holds(route.Criterion));
            Assert.Equal(ready ? 1 : 0, Count(first, new QuestObjectiveValidatedEvent(Quest, Inspection)));
            // The outgoing event must target the same map as the already-loaded
            // native boulder, whose closed placement was declared in the snapshot.
            Assert.Equal(ready ? 1 : 0, Count(first, new StatedElementUpdatedEvent(new(Boulder, 172, 1, true))));
            Assert.Equal(0, Count(first, new StatedElementUpdatedEvent(new(Boulder, 172, 1, false))));

            if (!ready) return;
            // Returning later may reset the map animation. A normal repeat press
            // reopens it, while its completed objective is never paid or ticked again.
            session.State.MapId = Corridor;
            session.State.MapId = Entrance;
            await InteractiveActionHandler.UseAsync(session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(Rock), Rock, null));
            var repeated = await FramesThroughSentinel(pipe);
            Assert.Equal(before + 1, run.Done.Count);
            Assert.Equal(Entrance, session.MapId);
            Assert.Equal(0, Count(repeated, new QuestObjectiveValidatedEvent(Quest, Inspection)));
            Assert.Equal(1, Count(repeated, new StatedElementUpdatedEvent(new(Boulder, 172, 1, true))));
            Assert.Equal(0, Count(repeated, new StatedElementUpdatedEvent(new(Boulder, 172, 1, false))));
        }
        finally { Clean(); }
    }


    [Fact]
    public async Task Two_stacking_clicks_stay_outside_and_only_completion_can_open_the_shared_scene()
    {
        const int quest = 1816, objective = 11894, pile = 509422;
        const long map = 173409283, inside = 173934082;
        Assert.True(File.Exists(Paths.WorldDb));
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveMessages.Forget();
        // Add an in-memory opening to the real two-click, shared-route fixture.
        // Its deliberately empty criterion makes premature opening observable.
        // No authored file or native asset is altered by this test.
        var field = typeof(InteractiveMessages).GetField("_byElement", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = (Dictionary<(long Map, int Element), InteractiveMessages.Said>)field.GetValue(null)!;
        var nativePile = Interactives.ByElementId(map, pile);
        var withOpening = new Dictionary<(long Map, int Element), InteractiveMessages.Said>(previous)
        {
            [(map, pile)] = new(0, 0, 0, pile, nativePile.Cell, 1, [], [], [], 0, 114)
        };
        Clean();
        try
        {
            SeedCharacter(map, 437);
            field.SetValue(null, withOpening);
            InteractiveRegistry.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, map, "QuestPartialInspection");
            var session = pipe.Session;
            session.State.CharacterLevel = 200;
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
            session.State.Quests = log;
            var step = QuestEngine.Book!.Of(quest)!.Steps.Single(s => s.Objectives.Any(o => o.Id == objective));
            log.Restore(quest, step.Id, string.Join(",", step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id)), false);
            var run = log.Run(quest)!;
            int before = run.Done.Count;
            using var context = SessionContext.Push(session);
            var binding = QuestEngine.Bindings.Of(objective)!;
            Assert.Equal(2, binding.Times);
            Assert.True(binding.StayOnMap);
            Assert.True(TeleportManager.TryGet(map, pile, out var route));
            Assert.False(ItemCriteria.Holds(route.Criterion));
            Assert.True(InteractiveRegistry.TryResolveUse(map, pile, Interactives.SkillInstanceOf(pile), out _, out var action));
            Assert.Equal(InteractiveActionKind.Teleport, action.Kind);

            await InteractiveActionHandler.UseAsync(session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(pile), pile, null));
            var partial = await FramesThroughSentinel(pipe);
            Assert.False(log.ObjectiveDone(objective));
            Assert.Equal(1, run.Counted[objective]);
            Assert.Equal(before, run.Done.Count);
            Assert.Equal(map, session.MapId);
            Assert.Equal(0, Count(partial, new StatedElementUpdatedEvent(new(pile, nativePile.Cell, 1, true))));
            Assert.Equal(0, Count(partial, new StatedElementUpdatedEvent(new(pile, nativePile.Cell, 1, false))));
            Assert.Equal(0, ErrorCount(partial));
            Assert.Equal(0, Count(partial, new QuestObjectiveValidatedEvent(quest, objective)));
            // The real client waits for this acknowledgement before it can send
            // its second use request. Staying outside alone does not release it.
            AssertReleased(partial, session, map, pile, action.SkillId);

            await InteractiveActionHandler.UseAsync(session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(pile), pile, null));
            var complete = await FramesThroughSentinel(pipe);
            Assert.True(log.ObjectiveDone(objective));
            Assert.Equal(before + 1, run.Done.Count);
            Assert.Equal(map, session.MapId);
            Assert.Equal(1, Count(complete, new QuestObjectiveValidatedEvent(quest, objective)));
            Assert.Equal(1, Count(complete, new StatedElementUpdatedEvent(new(pile, nativePile.Cell, 1, true))));
            Assert.Equal(0, Count(complete, new StatedElementUpdatedEvent(new(pile, nativePile.Cell, 1, false))));
            Assert.Equal(0, ErrorCount(complete));
            // Tick's map snapshot still offers the passage, but only the native
            // use acknowledgement lets the client submit its third click.
            AssertReleased(complete, session, map, pile, action.SkillId);
            Assert.True(IndexOf(complete, new QuestObjectiveValidatedEvent(quest, objective)) <
                IndexOf(complete, InteractiveUseMessages.Started(session, pile, action.SkillId)));
            Assert.True(ItemCriteria.Holds(route.Criterion));
            Assert.False(log.ObjectiveDone(11895));

            await InteractiveActionHandler.UseAsync(session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(pile), pile, null));
            var travelled = await FramesThroughSentinel(pipe);
            Assert.Equal(inside, session.MapId);
            Assert.True(log.ObjectiveDone(11895));
            Assert.Equal(before + 2, run.Done.Count);
            Assert.Equal(0, Count(travelled, new QuestObjectiveValidatedEvent(quest, objective)));
            Assert.Equal(1, Count(travelled, new QuestObjectiveValidatedEvent(quest, 11895)));
            Assert.Equal(1, Count(travelled, new MapCurrentEvent(inside)));
            Assert.Equal(1, Count(travelled, InteractiveUseMessages.Started(session, pile, action.SkillId)));
            Assert.Equal(1, Count(travelled, InteractiveUseMessages.Ended(pile)));
            Assert.Equal(0, ErrorCount(travelled));
        }
        finally
        {
            field.SetValue(null, previous);
            InteractiveRegistry.Initialize();
            Clean();
        }
    }

    [Fact]
    public async Task An_incomplete_all_maps_inspection_releases_the_source_even_when_repeated()
    {
        const int quest = 2451, objective = 18566, bush = 524256;
        const long map = 220987905;
        Assert.True(File.Exists(Paths.WorldDb));
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveMessages.Forget();
        InteractiveRegistry.Initialize();
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, map, "QuestAllMapsInspection");
            var session = pipe.Session;
            session.State.CharacterLevel = 200;
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
            session.State.Quests = log;
            var binding = QuestEngine.Bindings.Of(objective)!;
            Assert.True(binding.AllMaps);
            Assert.Equal(4, binding.Elements.Select(e => e.MapId).Distinct().Count());
            var step = QuestEngine.Book!.Of(quest)!.Steps.Single(s => s.Objectives.Any(o => o.Id == objective));
            log.Restore(quest, step.Id, string.Join(",", step.Objectives.TakeWhile(o => o.Id != objective)
                .Select(o => o.Id).Concat(binding.AfterObjectives).Distinct()), false);
            var run = log.Run(quest)!;
            int before = run.Done.Count, completed = 0, continued = 0;
            using var context = SessionContext.Push(session);
            // This bush is a passive native prop: its action comes from the
            // pending quest declaration, rather than a registered travel skill.
            Assert.False(InteractiveRegistry.TryResolveUse(map, bush, Interactives.SkillInstanceOf(bush), out _, out _));

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                Assert.True(await QuestEngine.OnInteractiveUsedAsync(session, map, bush,
                    Interactives.SkillInstanceOf(bush), _ => completed++, _ => continued++));
                var frames = await FramesThroughSentinel(pipe);
                Assert.False(log.ObjectiveDone(objective));
                Assert.Equal(before, run.Done.Count);
                Assert.Equal(0, completed);
                Assert.Equal(attempt, continued);
                Assert.Single(session.State.QuestElementsTaken);
                Assert.Contains((objective, bush), session.State.QuestElementsTaken);
                Assert.Equal(map, session.MapId);
                Assert.Equal(0, Count(frames, new QuestObjectiveValidatedEvent(quest, objective)));
                Assert.Equal(0, ErrorCount(frames));
                AssertReleased(frames, session, map, bush, binding.SkillId);
            }
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Mushroom_harvest_is_shared_and_regrows_after_five_minutes()
    {
        const int quest = 1464, objective = 8123, mushroom = 484019, item = 14960;
        const long map = 88084237, otherMap = 88084749;
        Assert.True(File.Exists(Paths.WorldDb));
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveMessages.Forget();
        InteractiveRegistry.Initialize();
        Clean();
        try
        {
            SeedCharacter(map, 300);
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, map, "QuestMushrooms");
            await using var peer = await ClientPipe.OpenAsync(Character + 1, Character + 1, map, "OtherMushrooms");
            await using var spectator = await ClientPipe.OpenAsync(Character + 2, Character + 2, map, "MushroomObserver");
            var binding = QuestEngine.Bindings.At(map, mushroom).Single(row => row.ObjectiveId == objective);
            Assert.True(binding.GivesEach && binding.DepleteOnGather);
            var step = QuestEngine.Book!.Of(quest)!.Steps.Single(s => s.Objectives.Any(o => o.Id == objective));
            foreach (var session in new[] { pipe.Session, peer.Session })
            {
                session.State.CharacterLevel = 200;
                var journal = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
                session.State.Quests = journal;
                journal.Restore(quest, step.Id, "", false);
            }

            using var context = SessionContext.Push(pipe.Session);
            var before = MapInteractiveMessages.Snapshot(map, pipe.Session.AccountId);
            Assert.Single(Assert.Single(before.Elements, e => e.ElementId == mushroom).EnabledSkills);
            var earliest = DateTime.UtcNow.Add(Resources.Regrowth);
            await InteractiveActionHandler.UseAsync(pipe.Session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(mushroom), mushroom, null));
            // The gesture takes its three seconds before anything is in the bag.
            Assert.Equal(ResourceState.Busy, Resources.StateOf(map, mushroom));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            await GatheredAsync(pipe.Session);
            Assert.True(DateTime.UtcNow.Add(Resources.Regrowth) - earliest >= TimeSpan.FromMilliseconds(Resources.GatherTenths * 100 - 50));
            var latest = DateTime.UtcNow.Add(Resources.Regrowth);
            var frames = await FramesThroughSentinel(pipe);
            var peerFrames = await FramesThroughSentinel(peer);
            var spectatorFrames = await FramesThroughSentinel(spectator);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, item));
            var source = Interactives.ByElementId(map, mushroom);
            Assert.Equal(1, Count(frames, new InteractiveUsedEvent(false, mushroom, Resources.GatherTenths, binding.SkillId, Character)));
            Assert.Equal(1, Count(frames, InteractiveUseMessages.Ended(mushroom)));
            Assert.Equal(1, Count(frames, new StatedElementUpdatedEvent(new(mushroom, source.Cell, 1, true))));
            var after = MapInteractiveMessages.Snapshot(map, pipe.Session.AccountId);
            var depleted = Assert.Single(after.Elements, e => e.ElementId == mushroom);
            Assert.Empty(depleted.EnabledSkills);
            Assert.Single(depleted.DisabledSkills);
            // Declared without its skill twice: while it is being gathered and once it is taken.
            Assert.Equal(2, Count(frames, new InteractiveElementUpdatedEvent(depleted)));
            Assert.Equal(1, Assert.Single(after.States, s => s.ElementId == mushroom).State);
            Assert.Equal(1, Count(peerFrames, new StatedElementUpdatedEvent(new(mushroom, source.Cell, 1, true))));
            Assert.Equal(1, Count(spectatorFrames, new StatedElementUpdatedEvent(new(mushroom, source.Cell, 1, true))));
            using (SessionContext.Push(peer.Session))
            {
                var other = MapInteractiveMessages.Snapshot(map, peer.Session.AccountId);
                Assert.Empty(Assert.Single(other.Elements, e => e.ElementId == mushroom).EnabledSkills);
            }
            await InteractiveActionHandler.UseAsync(peer.Session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(mushroom), mushroom, null));
            var repeated = await FramesThroughSentinel(peer);
            Assert.Equal(1, Count(repeated, new InteractiveUseErrorEvent(mushroom)));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, item));

            var fresh = MapInteractiveMessages.Snapshot(otherMap, pipe.Session.AccountId);
            Assert.Single(Assert.Single(fresh.Elements, e => e.ElementId == mushroom).EnabledSkills);
            var at = Assert.IsType<DateTime>(Resources.RegrowsAt(map, mushroom));
            Assert.InRange(at, earliest, latest);
            Assert.False(await QuestHarvests.RegrowAsync(map, mushroom, at, at.AddTicks(-1)));
            Assert.True(await QuestHarvests.RegrowAsync(map, mushroom, at, at));
            foreach (var viewer in new[] { pipe, peer, spectator })
                Assert.Equal(1, Count(await FramesThroughSentinel(viewer),
                    new StatedElementUpdatedEvent(new(mushroom, source.Cell, 0, true))));
            Assert.False(await QuestHarvests.RegrowAsync(map, mushroom, at, at));
            await InteractiveActionHandler.UseAsync(pipe.Session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(mushroom), mushroom, null));
            await GatheredAsync(pipe.Session);
            await FramesThroughSentinel(pipe);
            await FramesThroughSentinel(peer);
            await FramesThroughSentinel(spectator);
            Assert.Equal(2, Equipment.HowMany(pipe.Session, item));
            Assert.DoesNotContain((objective, mushroom), pipe.Session.State.QuestElementsTaken);
            Assert.False(await QuestHarvests.RegrowAsync(map, mushroom, at, at.AddMinutes(10)));
            Assert.Equal(ResourceState.Depleted, Resources.StateOf(map, mushroom));

            var uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, 8, Equipment.Bag, ""));
            Equipment.Add(pipe.Session, uid, item, 8, Equipment.Bag, "");
            const int freshAtCap = 484020;
            await InteractiveActionHandler.UseAsync(pipe.Session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(freshAtCap), freshAtCap, null));
            Assert.Equal(1, Count(await FramesThroughSentinel(pipe), new InteractiveUseErrorEvent(freshAtCap)));
            Assert.Equal(10, Equipment.HowMany(pipe.Session, item));
            Assert.DoesNotContain((objective, freshAtCap), pipe.Session.State.QuestElementsTaken);
            var capped = MapInteractiveMessages.Snapshot(map, pipe.Session.AccountId);
            Assert.Single(Assert.Single(capped.Elements, e => e.ElementId == freshAtCap).EnabledSkills);
        }
        finally { Clean(); }
    }

    private static async Task GatheredAsync(GameSession session)
    {
        var limit = DateTime.UtcNow.AddSeconds(20);
        while (session.State.Harvest != null)
        {
            Assert.True(DateTime.UtcNow < limit, "the gathering never ended");
            await Task.Delay(50);
        }
        using var turn = await session.EnterTurnAsync();
    }

    [Fact]
    public async Task Leaving_the_map_before_the_gesture_ends_gives_nothing()
    {
        const long map = 88084237;
        const int mushroom = 484019, objective = 8123;
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, map);
        var binding = QuestEngine.Bindings.At(map, mushroom).Single(row => row.ObjectiveId == objective);
        bool given = false;
        await QuestHarvests.GatherAsync(pipe.Session, binding, map, mushroom, () =>
        {
            given = true;
            return Task.FromResult(true);
        });
        Assert.Equal(ResourceState.Busy, Resources.StateOf(map, mushroom));
        await GatheringHandler.CancelAsync(pipe.Session);
        await Task.Delay(Resources.GatherTenths * 100 + 300);
        using var turn = await pipe.Session.EnterTurnAsync();
        Assert.False(given);
        Assert.Equal(ResourceState.Full, Resources.StateOf(map, mushroom));
    }

    [Fact]
    public async Task Concurrent_mushroom_harvest_is_reserved_and_failed_delivery_releases_it()
    {
        const long map = 88084237;
        const int mushroom = 484019, objective = 8123;
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        await using var first = await ClientPipe.OpenAsync(Character, Character, map);
        await using var second = await ClientPipe.OpenAsync(Character + 1, Character + 1, map);
        var binding = QuestEngine.Bindings.At(map, mushroom).Single(row => row.ObjectiveId == objective);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstUse = QuestHarvests.UseAsync(first.Session, binding, map, mushroom, async () =>
        {
            entered.SetResult();
            return await finish.Task;
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ResourceState.Busy, Resources.StateOf(map, mushroom));
        bool secondDelivered = false;
        Assert.False(await QuestHarvests.UseAsync(second.Session, binding, map, mushroom, () =>
        {
            secondDelivered = true;
            return Task.FromResult(true);
        }));
        Assert.False(secondDelivered);
        finish.SetResult(false);
        Assert.False(await firstUse);
        Assert.Equal(ResourceState.Full, Resources.StateOf(map, mushroom));
        Assert.Null(Resources.RegrowsAt(map, mushroom));
    }

    [Fact]
    public async Task Mort_au_rat_barrel_releases_each_click_without_leaving_the_cellar()
    {
        const int quest = 1633, inspect = 9895, lure = 9769, barrel = 489505, lemonade = 8543;
        const long cellar = 153358340;
        Assert.True(File.Exists(Paths.WorldDb));
        if (MapManager.GetMapInfo(cellar) == null) MapManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        Npcs.Initialize();
        InteractiveMessages.Forget();
        InteractiveRegistry.Initialize();
        Clean();
        try
        {
            SeedCharacter(cellar, 400);
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, cellar, "MortAuRat");
            var session = pipe.Session;
            session.State.CharacterLevel = 200;
            using var context = SessionContext.Push(session);
            Equipment.LoadFrom(session);
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
            session.State.Quests = log;
            var step = QuestEngine.Book!.Of(quest)!.Steps.Single(s => s.Objectives.Any(o => o.Id == inspect));
            log.Restore(quest, step.Id, null, false);
            Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, lemonade, 2));
            await FramesThroughSentinel(pipe);
            var rat = Assert.Single(Npcs.Of(cellar), n => n.NpcId == 2912);
            Assert.False(Npcs.VisibleNow(rat));

            var request = new InteractiveUseRequest(Interactives.SkillInstanceOf(barrel), barrel, null);
            await InteractiveActionHandler.UseAsync(session, request);
            var first = await FramesThroughSentinel(pipe);
            Assert.True(log.ObjectiveDone(inspect));
            Assert.False(log.ObjectiveDone(lure));
            Assert.Equal(2, Equipment.HowMany(session, lemonade));
            Assert.False(Npcs.VisibleNow(rat));
            Assert.Equal(cellar, session.MapId);
            // The client cannot submit the second click while the first use is pending.
            AssertReleased(first, session, cellar, barrel, QuestBinding.DefaultSkill);

            await InteractiveActionHandler.UseAsync(session, request);
            var second = await FramesThroughSentinel(pipe);
            Assert.True(log.ObjectiveDone(lure));
            Assert.False(log.ObjectiveDone(9770));
            Assert.Equal(1, Equipment.HowMany(session, lemonade));
            Assert.Equal(cellar, session.MapId);
            Assert.True(Npcs.VisibleNow(rat));
            Assert.Equal(1, Count(second, MapActorMessages.NpcShown(session, rat, cellar)));
            Assert.Equal(1, Count(second, InteractiveUseMessages.Ended(barrel)));
            // The completed barrel must not regain a stale quest action.
            var after = Assert.Single(MapInteractiveMessages.Snapshot(cellar, session.AccountId).Elements,
                e => e.ElementId == barrel);
            Assert.Empty(after.EnabledSkills);
            Assert.Equal(1, Count(second, new InteractiveElementUpdatedEvent(after)));

            await InteractiveActionHandler.UseAsync(session, request);
            var repeated = await FramesThroughSentinel(pipe);
            Assert.Equal(1, Equipment.HowMany(session, lemonade));
            Assert.Equal(0, Count(repeated, new QuestObjectiveValidatedEvent(quest, lure)));
            Assert.Equal(0, Count(repeated, MapActorMessages.NpcShown(session, rat, cellar)));
        }
        finally { Clean(); }
    }

    private static void AssertReleased(List<(string Opcode, byte[] Payload)> frames,
        GameSession session, long map, int element, int skill)
    {
        var source = Interactives.ByElementId(map, element);
        var declaration = Assert.Single(MapInteractiveMessages.Snapshot(map, session.AccountId).Elements,
            row => row.ElementId == element);
        Assert.NotEmpty(declaration.EnabledSkills);
        GameEvent[] acknowledgement =
        [
            InteractiveUseMessages.Started(session, element, skill),
            InteractiveUseMessages.Ended(element),
            new StatedElementUpdatedEvent(new(element, source.Cell, 0, true)),
            new InteractiveElementUpdatedEvent(declaration)
        ];
        int previous = -1;
        foreach (var message in acknowledgement)
        {
            Assert.Equal(1, Count(frames, message));
            var expected = Encoded(message);
            int index = frames.FindIndex(frame => frame.Opcode == expected.Opcode && frame.Payload.SequenceEqual(expected.Payload));
            Assert.True(index > previous, "Use, end, available state and skills must arrive in that order.");
            previous = index;
        }
    }

    private static int ErrorCount(List<(string Opcode, byte[] Payload)> frames)
    {
        var info = Encoded(new TextInformationEvent(TextInformationType.TextInformationError, 0, []));
        return frames.Count(frame => frame.Opcode == info.Opcode &&
            Codec.Decode(ConnectionProtocol.Push(frame.Opcode, frame.Payload)).Content is TextInformationEvent
                { MessageType: TextInformationType.TextInformationError });
    }

    private static (string Opcode, byte[] Payload) Encoded(GameEvent value)
    {
        byte[] frame = Codec.Encode(new(value, null));
        string opcode = ConnectionProtocol.ReadOpcode(frame) ?? "";
        return (opcode, ConnectionProtocol.ReadPayload(frame, opcode) ?? []);
    }

    private static int Count(List<(string Opcode, byte[] Payload)> frames, GameEvent value)
    {
        var expected = Encoded(value);
        return frames.Count(frame => frame.Opcode == expected.Opcode && frame.Payload.SequenceEqual(expected.Payload));
    }

    private static int IndexOf(List<(string Opcode, byte[] Payload)> frames, GameEvent value)
    {
        var expected = Encoded(value);
        return frames.FindIndex(frame => frame.Opcode == expected.Opcode && frame.Payload.SequenceEqual(expected.Payload));
    }

    private static async Task<List<(string Opcode, byte[] Payload)>> FramesThroughSentinel(ClientPipe pipe)
    {
        // An explicit trailing frame avoids timing guesses, pending socket reads,
        // and assumptions about the number of journal/actor refresh messages.
        var sentinel = new DocumentReadingBeginEvent(181700001);
        var expected = Encoded(sentinel);
        await pipe.Session.SendAsync(sentinel);
        var frames = new List<(string Opcode, byte[] Payload)>();
        for (int i = 0; i < 100; i++)
        {
            var frame = await pipe.NextAny();
            if (frame.Opcode == expected.Opcode && frame.Payload.SequenceEqual(expected.Payload)) return frames;
            frames.Add(frame);
        }
        throw new InvalidOperationException("The test sentinel was not received.");
    }

    private static void SeedCharacter(long map, int cell)
    {
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Characters (Id, AccountId, Name, Breed, Sex, Level, MapId, CellId) " +
            "VALUES ($c, $c, 'QuestInspectionOpening', 7, 0, 200, $map, $cell)";
        command.Parameters.AddWithValue("$c", Character);
        command.Parameters.AddWithValue("$map", map);
        command.Parameters.AddWithValue("$cell", cell);
        command.ExecuteNonQuery();
    }

    private static void Clean()
    {
        foreach (int quest in FollowedQuests.Of(Character)) FollowedQuests.Unfollow(Character, quest);
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        foreach (string table in new[] { "CharacterQuests", "CharacterItems", "CharacterElements" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"DELETE FROM {table} WHERE CharacterId = $c";
            command.Parameters.AddWithValue("$c", Character);
            command.ExecuteNonQuery();
        }
        using var character = connection.CreateCommand();
        character.CommandText = "DELETE FROM Characters WHERE Id = $c";
        character.Parameters.AddWithValue("$c", Character);
        character.ExecuteNonQuery();
    }
}
