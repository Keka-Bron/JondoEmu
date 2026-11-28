using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

[Collection("MapManager")]
public sealed class ProfessionStationFlowTests
{
    [Fact]
    public async Task Opening_the_magus_directory_lists_its_six_jobs()
    {
        const long map = 54530069;
        Interactives.Initialize();
        Workshops.Initialize();
        InteractiveRegistry.Initialize();
        var book = Assert.Single(InteractiveRegistry.OnMap(map), i => i.Actions.Any(a => a.SkillId == Workshops.BookSkill));
        var skill = Assert.Single(book.Actions);
        await using var pipe = await ClientPipe.OpenAsync(8_810_100_094, 8_810_100_094, map);
        pipe.Session.State.ElementsUsed.Add(book.Element.Id);
        await pipe.DispatchAsync(new InteractiveUseRequest(skill.SkillInstanceId, book.Element.Id, null), new(pipe.Session, new GameEntryBackend()));
        await pipe.NextEvent<InteractiveUsedEvent>();
        Assert.Equal(new[] { 44, 48, 62, 63, 64, 74 }, (await pipe.NextEvent<JobCrafterDirectoryOpenEvent>()).Jobs);
    }

    [Fact]
    public async Task Two_players_at_one_grinder_open_the_activity_each_selected()
    {
        Interactives.Initialize();
        Workshops.Initialize();
        if (!SkillManager.TryGet(121, out _)) SkillManager.Initialize();
        if (RecipeManager.ForSkill(121).Count == 0) RecipeManager.Initialize();
        InteractiveRegistry.Initialize();
        const int element = 520562;
        var station = Assert.Single(InteractiveRegistry.OnMap(54530069), i => i.Element.Id == element);
        await using var crafter = await ClientPipe.OpenAsync(8_810_100_092, 8_810_100_092, station.MapId);
        await using var breaker = await ClientPipe.OpenAsync(8_810_100_093, 8_810_100_093, station.MapId);
        var craftEntry = new GameEntryService(crafter.Session, new GameEntryBackend());
        var breakEntry = new GameEntryService(breaker.Session, new GameEntryBackend());
        // No default action for a multi-skill element; it needs the advertised instance.
        await crafter.DispatchAsync(new InteractiveUseRequest(0, element, null), craftEntry);
        Assert.Null(crafter.Session.State.Workshop);
        Assert.DoesNotContain(element, crafter.Session.State.ElementsUsed);
        crafter.Session.State.ElementsUsed.Add(element);
        breaker.Session.State.ElementsUsed.Add(element);

        int Instance(int skill) => Assert.Single(station.Actions, a => a.SkillId == skill).SkillInstanceId;
        await breaker.DispatchAsync(new InteractiveUseRequest(Instance(Breaking.Skill), element, null), breakEntry);
        Assert.Equal(new InteractiveUsedEvent(true, element, 0, Breaking.Skill, breaker.Session.CharacterId), await breaker.NextEvent<InteractiveUsedEvent>());
        await breaker.NextEvent<ExchangeDecraftStartedEvent>();

        await crafter.DispatchAsync(new InteractiveUseRequest(Instance(121), element, null), craftEntry);
        Assert.Equal(new InteractiveUsedEvent(true, element, 0, 121, crafter.Session.CharacterId), await crafter.NextEvent<InteractiveUsedEvent>());
        async Task Inventory()
        {
            Assert.Empty((await crafter.NextEvent<InventoryContentEvent>()).Objects);
#if !JONDO_PROTOCOL_3_8_1_2
            await crafter.NextEvent<TagStoragesRefreshEvent>();
#endif
        }
        await Inventory();
        Assert.Equal(new ExchangeCraftStartedEvent(121), await crafter.NextEvent<ExchangeCraftStartedEvent>());
        Assert.Equal(121, crafter.Session.State.Workshop!.SkillId);
        Assert.True(breaker.Session.State.Workshop!.Breaker);
        await crafter.DispatchAsync(new InventorySourceSelectionRequest([], InventorySourceContext.Craft), craftEntry);
        await Inventory();
#if JONDO_PROTOCOL_3_8_1_2
        await crafter.DispatchAsync(new DialogLeaveRequest(), craftEntry);
#else
        await WorkshopHandler.CloseAsync(crafter.Session);
#endif
        Assert.Equal(new ExchangeLeaveEvent(false, DialogType.DialogExchange), await crafter.NextEvent<ExchangeLeaveEvent>());
        await Inventory();
        Assert.Null(crafter.Session.State.Workshop);
        Assert.True(breaker.Session.State.Workshop.Breaker);
    }
}
