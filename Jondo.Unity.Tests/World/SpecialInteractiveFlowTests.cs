using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class SpecialInteractiveFlowTests
{
    private const long Actor = 8_810_630_001;

    private static Task Click(ClientPipe actor, int element, int skill)
    {
        var source = InteractiveRegistry.OnMap(actor.Session.MapId).Single(i => i.Element.Id == element);
        var action = source.Actions.Single(a => a.SkillId == skill);
        actor.Session.State.ElementsUsed.Add(element);
        return actor.DispatchAsync(new InteractiveUseRequest(action.SkillInstanceId, element, null), new(actor.Session, new GameEntryBackend()));
    }

    [Fact]
    public async Task Tower_room_teleporter_shows_the_move_to_its_map_but_only_repositions_the_actor()
    {
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        var room = TravelersTower.RoomOf(453);
        await using var actor = await ClientPipe.OpenAsync(Actor, Actor, room.MapId);
        await using var viewer = await ClientPipe.OpenAsync(Actor + 1, Actor + 1, room.MapId);
        await using var elsewhere = await ClientPipe.OpenAsync(Actor + 2, Actor + 2, TravelersTower.FissureRoom);
        viewer.Session.State.CellId = 101;
        await Click(actor, room.Teleporter, room.Skill);
        foreach (var recipient in new[] { actor, viewer })
        {
            Assert.Equal(new InteractiveUsedEvent(true, room.Teleporter, 0, room.Skill, Actor), await recipient.NextEvent<InteractiveUsedEvent>());
            Assert.Equal(TravelersTower.TeleporterStaging, (await recipient.NextEvent<StagingEvent>()).StagingId);
            Assert.Equal(new MapTeleportOnSameEvent(Actor, room.Cell), await recipient.NextEvent<MapTeleportOnSameEvent>());
        }
        Assert.Equal(room.Cell, actor.Session.State.CellId);
        Assert.Equal(101, viewer.Session.State.CellId);
        await elsewhere.Quiet();
    }

    [Fact]
    public async Task Tower_portal_rechecks_each_viewers_access_and_releases_the_original_room()
    {
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        const long map = TravelersTower.PortalRoom;
        await using var opener = await ClientPipe.OpenAsync(Actor, Actor, map);
        await using var viewer = await ClientPipe.OpenAsync(Actor + 1, Actor + 1, map);
        var dimension = TravelersTower.Dimensions[0];
        var creator = InteractiveRegistry.OnMap(map).Single(i => i.Element.Id == TravelersTower.Creator);
        var open = creator.Actions.Single(a => a.SkillNameId == dimension.OpenName);
        TravelersTower.Reset();
        try
        {
            Assert.NotNull(Alterations.Gain(Actor, dimension.Alteration, DateTime.UtcNow));
            using var wrongContext = SessionContext.Push(viewer.Session);
            await TravelersTowerHandler.UseCreatorAsync(opener.Session, creator, open);
            foreach (var recipient in new[] { opener, viewer })
            {
                Assert.Equal(Actor, (await recipient.NextEvent<InteractiveUsedEvent>()).EntityId);
                var declaration = (await recipient.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!;
                Assert.Equal(TravelersTower.Portal, declaration.ElementId);
                if (recipient == opener) Assert.Equal(TravelersTower.UseSkill, Assert.Single(declaration.EnabledSkills).SkillId);
                else Assert.Empty(declaration.EnabledSkills);
                Assert.Equal(TravelersTower.ConsoleStaging, (await recipient.NextEvent<StagingEvent>()).StagingId);
                Assert.Equal(dimension.Staging, (await recipient.NextEvent<StagingEvent>()).StagingId);
            }
            var portal = InteractiveRegistry.OnMap(map).Single(i => i.Element.Id == TravelersTower.Portal);
            await TravelersTowerHandler.UsePortalAsync(viewer.Session, portal, portal.Actions.Single());
            Assert.Equal(map, viewer.Session.MapId);
            opener.Session.State.MapId = TravelersTower.FissureRoom;
            var released = (await viewer.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!;
            Assert.Equal(TravelersTower.Creator, released.ElementId);
            Assert.Equal(TravelersTower.CloseName, Assert.Single(released.EnabledSkills).NameId);
            await opener.Quiet();
        }
        finally
        {
            TravelersTower.Reset();
            Alterations.Lose(Actor, dimension.Alteration);
        }
    }

    [Fact]
    public async Task Refused_fissure_click_identifies_the_legendary_hunt()
    {
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        await using var hunter = await ClientPipe.OpenAsync(Actor, Actor, TravelersTower.FissureRoom);
        hunter.Session.State.CharacterLevel = TravelersTower.LocateLevel - 1;
        await Click(hunter, TravelersTower.Dimensions[0].Model, TravelersTower.UseSkill);
        await hunter.NextEvent<InteractiveUsedEvent>();
        Assert.Equal(new TreasureHuntAnswerEvent(TreasureHuntType.Legendary, TreasureHuntAnswerResult.ErrorNotAvailable),
            await hunter.NextEvent<TreasureHuntAnswerEvent>());
    }

    [Fact]
    public async Task Opening_a_paddock_identifies_the_selected_gate()
    {
        var paddock = Breeding.Paddocks.First(p => p.MinLevel == 1);
        await using var breeder = await ClientPipe.OpenAsync(Actor, Actor, paddock.MapId);
        await BreedingHandler.UseGateAsync(breeder.Session, paddock.Element, paddock.Skill);
        await breeder.NextEvent<InteractiveUsedEvent>();
        Assert.Equal(paddock.Id, (await breeder.NextEvent<PaddockBreedingOpenEvent>()).PaddockId);
    }

    [Fact]
    public async Task Planning_table_offers_hunts_only_to_the_hunter()
    {
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        await using var hunter = await ClientPipe.OpenAsync(Actor, Actor, TreasureQuests.Room);
        await using var viewer = await ClientPipe.OpenAsync(Actor + 1, Actor + 1, TreasureQuests.Room);
        await Click(hunter, TreasureQuests.PlanningTable, TreasureQuests.LegendarySkill);
        Assert.Equal(await hunter.NextEvent<InteractiveUsedEvent>(), await viewer.NextEvent<InteractiveUsedEvent>());
        var offered = (await hunter.NextEvent<TreasureHuntLegendaryEvent>()).AvailableLegendaryIds;
        Assert.NotEmpty(offered);
        Assert.DoesNotContain(TravelersTower.Dimensions[0].Legendary, offered);
        await viewer.Quiet();
    }

    [Fact]
    public async Task Anomaly_clock_answers_only_the_reader_even_under_another_session_context()
    {
        await using var reader = await ClientPipe.OpenAsync(Actor, Actor, 100);
        await using var viewer = await ClientPipe.OpenAsync(Actor + 1, Actor + 1, 100);
        using var scope = SessionContext.Push(viewer.Session);
        await AnomalyHandler.ClockAsync(reader.Session, new(123, 200, AnomalyPlaces.WrongClock), 184);
        Assert.Equal(new InteractiveUsedEvent(true, 123, 0, 184, Actor), await reader.NextEvent<InteractiveUsedEvent>());
        Assert.Equal(AnomalyHandler.WrongClockSays, (await reader.NextEvent<TextInformationEvent>()).MessageId);
        await viewer.Quiet();
    }

    [Fact]
    public async Task Lantern_ends_for_the_clicker_and_shows_changed_fish_only_to_the_raid()
    {
        Interactives.Initialize();
        var board = GuildRaidLuminarium.BoardOf(Raids.Of(Raids.Gigalodon))!.Value;
        await using var actor = await ClientPipe.OpenAsync(Actor, Actor, board.MapId);
        await using var member = await ClientPipe.OpenAsync(Actor + 1, Actor + 1, board.MapId);
        await using var outsider = await ClientPipe.OpenAsync(Actor + 2, Actor + 2, board.MapId);
        var raid = new RaidInstance(63001, Raids.Gigalodon, 1, Actor, DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
        raid.Add(Actor);
        raid.Add(Actor + 1);
        var lit = new bool[board.Fish.Count];
        GuildRaidLuminarium.Set(raid, lit);
        try
        {
            Assert.True(await GuildRaidLuminarium.PressAsync(actor.Session, raid, board.MapId, board.Fish[0].Id, GuildRaidLuminarium.FishSkill));
            await actor.NextEvent<InteractiveUseEndedEvent>();
            Assert.Equal(new[] { 0, 1, 4 }, Enumerable.Range(0, lit.Length).Where(i => lit[i]));
            foreach (var (index, halo) in new[] { (0, 113), (1, 109), (4, 114) })
            {
                var fish = board.Fish[index];
                foreach (var recipient in new[] { actor, member })
                {
                    Assert.Equal(new StatedElement(fish.Id, fish.Cell, GuildRaidLuminarium.Lit, false),
                        (await recipient.NextEvent<StatedElementUpdatedEvent>()).StatedElement);
                    Assert.Equal(new StagingEvent(0, 100, halo), await recipient.NextEvent<StagingEvent>());
                }
            }
            await outsider.Quiet();
        }
        finally { GuildRaidLuminarium.Forget(raid); GuildRaidStagings.Forget(raid); }
    }

    [Fact]
    public async Task Wabbit_gate_updates_its_cells_and_elements_for_players_on_that_map()
    {
        Interactives.Initialize();
        const long map = 106694162;
        await using var local = await ClientPipe.OpenAsync(Actor, Actor, map);
        await using var remote = await ClientPipe.OpenAsync(Actor + 1, Actor + 1, map + 1);
        PlateGates.Forget();
        try
        {
            Assert.True(await PlateGates.ForceOpenAsync(map));
            var opened = await local.NextEvent<MapObstacleUpdateEvent>();
            Assert.Equal(new[] { new MapObstacle(269, MapObstacleState.ObstacleOpened), new MapObstacle(284, MapObstacleState.ObstacleOpened) }, opened.Obstacles);
            foreach (int id in new[] { 482595, 482596 })
                Assert.Equal(new StatedElement(id, Interactives.ByElementId(map, id).Cell, PlateGates.Open, false),
                    (await local.NextEvent<StatedElementUpdatedEvent>()).StatedElement);
            await remote.Quiet();
        }
        finally { PlateGates.Forget(); }
    }
}
