using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

[Collection("MapManager")]
public sealed class PropertyServiceFlowTests
{
    private static Task Click(ClientPipe pipe, int element, InteractiveActionKind kind)
    {
        var station = InteractiveRegistry.OnMap(pipe.Session.MapId).Single(i => i.Element.Id == element);
        var skill = station.Actions.Single(a => a.Kind == kind);
        pipe.Session.State.ElementsUsed.Add(element);
        return pipe.DispatchAsync(new InteractiveUseRequest(skill.SkillInstanceId, element, null), new(pipe.Session, new GameEntryBackend()));
    }

    [Fact]
    public async Task Haven_bag_chest_is_private_even_on_the_same_map()
    {
        Interactives.Initialize();
        Merkasako.Initialize();
        InteractiveRegistry.Initialize();
        const long map = 162795538, host = 8_810_100_081;
        int element = Merkasako.ChestOf(map).Id;
        await using var owner = await ClientPipe.OpenAsync(host, host, map);
        await using var guest = await ClientPipe.OpenAsync(host + 1, host + 1, map);
        guest.Session.State.HavenBagOwnerId = host;
        await Click(owner, element, InteractiveActionKind.Chest);
        await owner.NextEvent<InteractiveUsedEvent>();
        Assert.Equal(new ExchangeStartedWithStorageEvent(int.MaxValue, ExchangeType.Havenbag), await owner.NextEvent<ExchangeStartedWithStorageEvent>());
        await owner.NextEvent<StorageInventoryContentEvent>();
        await Click(guest, element, InteractiveActionKind.Chest);
        Assert.Equal(710, (await guest.NextEvent<TextInformationEvent>()).MessageId);
        Assert.False(guest.Session.State.IsChestOpen);
        Assert.True(owner.Session.State.IsChestOpen);
        owner.Session.State.HavenBagOwnerId = host + 1;
        Assert.False(owner.Session.State.IsChestOpen);
    }

    [Fact]
    public async Task Market_broadcasts_the_click_but_opens_the_buyer_window_only_for_the_shopper()
    {
        Interactives.Initialize();
        Marketplaces.Initialize();
        InteractiveRegistry.Initialize();
        const long map = 212600325, account = 8_810_100_083;
        await using var shopper = await ClientPipe.OpenAsync(account, account, map);
        await using var observer = await ClientPipe.OpenAsync(account + 1, account + 1, map);
        await Click(shopper, 522691, InteractiveActionKind.Marketplace);
        var used = await shopper.NextEvent<InteractiveUsedEvent>();
        Assert.Equal(shopper.Session.CharacterId, used.EntityId);
        Assert.Equal(used, await observer.NextEvent<InteractiveUsedEvent>());
        Assert.Equal(1262, (await shopper.NextEvent<ExchangeBidBuyerStartedEvent>()).SellingConditions.BidId);
        await shopper.NextEvent<InventoryContentEvent>();
        Assert.Null(observer.Session.State.Marketplace);
        await observer.Quiet();
    }

    [Fact]
    public async Task Locked_paddock_refuses_the_breeder_before_opening_a_window()
    {
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        var gate = Breeding.Paddocks.First(p => p.MinLevel > 1 && p.MapId != 0);
        const long id = 8_810_100_086;
        await using var pipe = await ClientPipe.OpenAsync(id, id, gate.MapId);
        await Click(pipe, gate.Element, InteractiveActionKind.PaddockGate);
        Assert.Equal(InfoMessages.JobLevelTooLow, (await pipe.NextEvent<TextInformationEvent>()).MessageId);
        await pipe.Quiet();
    }

    [Fact]
    public async Task Guild_altar_opens_the_editor_and_alliance_door_enforces_its_requirement()
    {
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        const long id = 8_810_100_085;
        await using var pipe = await ClientPipe.OpenAsync(id, id, GuildHandler.FoundingMap);
        await Click(pipe, GuildHandler.FoundingAltar, InteractiveActionKind.GuildFounding);
        await pipe.NextEvent<InteractiveUsedEvent>();
        await pipe.NextEvent<GuildCreationStartedEvent>();
        pipe.Session.State.MapId = AllianceHandler.TempleMap;
        await Click(pipe, AllianceHandler.TempleDoor, InteractiveActionKind.AllianceFounding);
        await pipe.NextEvent<InteractiveUsedEvent>();
        Assert.Equal(AllianceHandler.DoorRefused, (await pipe.NextEvent<TextInformationEvent>()).MessageId);
        Assert.Equal(AllianceHandler.TempleMap, pipe.Session.MapId);
    }
}
