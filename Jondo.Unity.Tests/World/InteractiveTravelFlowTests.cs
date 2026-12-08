using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class InteractiveTravelFlowTests
{
    [Fact]
    public async Task Lift_refuses_a_locked_floor_then_releases_the_open_way_for_both_viewers()
    {
        const long map = 117703169;
        const int lift = 483314;
        MapManager.Initialize();
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        await using var pipe = await ClientPipe.OpenAsync(8_853_200_002, 8_853_200_002, map);
        await using var peer = await ClientPipe.OpenAsync(8_853_200_003, 8_853_200_003, map);
        using var scope = SessionContext.Push(pipe.Session);
        var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
        var registered = Assert.Single(InteractiveRegistry.OnMap(map), e => e.Element.Id == lift);
        var closed = Assert.Single(registered.Actions, a => a.SkillId == 241);
        var open = Assert.Single(registered.Actions, a => a.SkillId == 240);
        pipe.Session.State.ElementsUsed.Add(lift);

        async Task Released(ClientPipe viewer, int usedSkill)
        {
            Assert.Equal(new InteractiveUsedEvent(true, lift, 0, usedSkill, pipe.Session.CharacterId), await viewer.NextEvent<InteractiveUsedEvent>());
            await viewer.NextEvent<InteractiveUseEndedEvent>();
            Assert.Equal(lift, (await viewer.NextEvent<StatedElementUpdatedEvent>()).StatedElement!.ElementId);
            var visible = (await viewer.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!.EnabledSkills;
            Assert.Equal(open.SkillInstanceId, Assert.Single(visible).SkillInstanceUid);
        }

        await pipe.DispatchAsync(new InteractiveUseRequest(closed.SkillInstanceId, lift, null), entry);
        Assert.Equal(TextInformationType.TextInformationError, (await pipe.NextEvent<TextInformationEvent>()).MessageType);
        await Released(pipe, closed.SkillId);
        Assert.Equal(map, pipe.Session.MapId);
        await pipe.DispatchAsync(new InteractiveUseRequest(open.SkillInstanceId, lift, null), entry);
        await Released(pipe, open.SkillId);
        await Released(peer, open.SkillId);
        Assert.Equal(117704202L, pipe.Session.MapId);
        Assert.Equal(map, peer.Session.MapId);
    }

    [Fact]
    public async Task Bonta_workshop_advertises_its_markers_but_only_the_traversal_skill_takes_the_door()
    {
        const long street = 212601347, workshop = 217055238;
        const int entrance = 522087, exit = 521398;
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        InteractiveRegistry.Initialize();
        await using var pipe = await ClientPipe.OpenAsync(8_853_200_004, 8_853_200_004, street);
        var session = pipe.Session;
        using var scope = SessionContext.Push(session);
        var entry = new GameEntryService(session, new GameEntryBackend());

        async Task Take(int element, int[] expectedSkills, long target)
        {
            var door = Assert.Single(MapInteractiveMessages.Snapshot(session.MapId, session.AccountId).Elements,
                e => e.ElementId == element);
            Assert.Equal(316, door.ElementTypeId);
            Assert.Equal(expectedSkills, System.Linq.Enumerable.Select(door.EnabledSkills, s => s.SkillId));
            var traversal = door.EnabledSkills[^1];
            Assert.Equal(Interactives.SkillInstanceOf(element), traversal.SkillInstanceUid);

            await pipe.DispatchAsync(new InteractiveUseRequest(door.EnabledSkills[0].SkillInstanceUid, element, null), entry);
            Assert.DoesNotContain(element, session.State.ElementsUsed);
            session.State.ElementsUsed.Add(element);
            await pipe.DispatchAsync(new InteractiveUseRequest(traversal.SkillInstanceUid, element, null), entry);

            Assert.Equal(184, (await pipe.NextEvent<InteractiveUsedEvent>()).SkillId);
            await pipe.NextEvent<InteractiveUseEndedEvent>();
            await pipe.NextEvent<StatedElementUpdatedEvent>();
            var released = (await pipe.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!;
            Assert.Equal(door.EnabledSkills, released.EnabledSkills);
            await pipe.NextEvent<MapChangeOrientationEvent>();
            Assert.Equal(new MapCurrentEvent(target), await pipe.NextEvent<MapCurrentEvent>());
            await pipe.NextEvent<TimeEvent>();
            await pipe.NextEvent<ZaapKnownListEvent>();
        }

        await Take(entrance, [361, 339, 184], workshop);
        await Take(exit, [339, 184], street);
    }

    [Theory]
    [InlineData(212601347L, 522050, 212600322L, 251)]
    [InlineData(212600325L, 522046, 212599811L, 539)]
    [InlineData(212600837L, 522048, 212600323L, 510)]
    [InlineData(159650312L, 523340, 212602885L, 278)]
    [InlineData(159777807L, 523343, 212599303L, 434)]
    [InlineData(216269574L, 523671, 212599809L, 537)]
    [InlineData(216270594L, 523672, 212601858L, 225)]
    public async Task Bonta_passages_take_the_player_to_the_configured_cell(long from, int element, long to, int cell)
    {
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        InteractiveRegistry.Initialize();
        const long character = 8_853_200_005;
        await using var pipe = await ClientPipe.OpenAsync(character, character, from);
        var session = pipe.Session;
        var entry = new GameEntryService(session, new GameEntryBackend());
        using var scope = SessionContext.Push(session);
        var door = Assert.Single(MapInteractiveMessages.Snapshot(from, session.AccountId).Elements, e => e.ElementId == element);
        var skill = Assert.Single(door.EnabledSkills, s => s.SkillId == 184);

        session.State.ElementsUsed.Add(element);
        await pipe.DispatchAsync(new InteractiveUseRequest(skill.SkillInstanceUid, element, null), entry);
        Assert.Equal((to, cell), (session.MapId, session.State.CellId));
        if (element == 522046) Assert.DoesNotContain(cell, MapManager.GetFightWalkable(to)!);
    }

    [Theory]
    [InlineData(212601347L, 420, 212600835, 212600322L, null)]
    [InlineData(212599811L, 542, 212599812, 212600325L, 246)]
    public async Task Bonta_border_crossings_use_the_authored_route(
        long from, int departure, int requested, long destination, int? landing)
    {
        MapManager.Initialize();
        const long character = 8_853_200_006;
        await using var pipe = await ClientPipe.OpenAsync(character, character, from);
        var session = pipe.Session;
        var entry = new GameEntryService(session, new GameEntryBackend());
        session.State.CellId = departure;

        await pipe.DispatchAsync(new MapChangeRequest(requested, false), entry);
        await pipe.NextEvent<MapChangeOrientationEvent>();
        Assert.Equal(new MapCurrentEvent(destination), await pipe.NextEvent<MapCurrentEvent>());
        Assert.Equal(destination, session.MapId);
        if (landing.HasValue) Assert.Equal(landing.Value, session.State.CellId);
    }

    [Fact]
    public async Task Released_door_is_still_advertised_and_can_be_taken_again_on_return()
    {
        const long street = 54173997, house = 54534177;
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        InteractiveRegistry.Initialize();
        await using var pipe = await ClientPipe.OpenAsync(8_853_200_001, 8_853_200_001, street);
        var session = pipe.Session;
        var entry = new GameEntryService(session, new GameEntryBackend());
        using var scope = SessionContext.Push(session);
        async Task Take(int elementId, long destination)
        {
            var door = Assert.Single(MapInteractiveMessages.Snapshot(session.MapId, session.AccountId).Elements, e => e.ElementId == elementId);
            var skill = Assert.Single(door.EnabledSkills);
            session.State.ElementsUsed.Add(elementId); // this fixture doesn't own persistent character history
            await pipe.DispatchAsync(new InteractiveUseRequest(skill.SkillInstanceUid, elementId, null), entry);
            Assert.Equal(new InteractiveUsedEvent(true, elementId, 0, skill.SkillId, session.CharacterId), await pipe.NextEvent<InteractiveUsedEvent>());
            await pipe.NextEvent<InteractiveUseEndedEvent>();
            var placement = (await pipe.NextEvent<StatedElementUpdatedEvent>()).StatedElement!;
            Assert.Equal((elementId, 0, true), (placement.ElementId, placement.State, placement.OnCurrentMap));
            var available = (await pipe.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!;
            Assert.Equal((elementId, door.ElementTypeId, skill), (available.ElementId, available.ElementTypeId, Assert.Single(available.EnabledSkills)));
            await pipe.NextEvent<MapChangeOrientationEvent>();
            Assert.Equal(new MapCurrentEvent(destination), await pipe.NextEvent<MapCurrentEvent>());
            await pipe.NextEvent<TimeEvent>();
            await pipe.NextEvent<ZaapKnownListEvent>();
            Assert.Equal(destination, session.MapId);
        }

        await Take(457182, house);
        await Take(504218, street);
        await Take(457182, house);
    }
}
