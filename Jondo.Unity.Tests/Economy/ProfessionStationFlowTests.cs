using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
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
    public async Task Directory_toggle_and_settings_update_the_reader_and_persist_the_artisans_preferences()
    {
        const long id = 8_810_100_095;
        const int job = 28;
        if (!JobManager.TryGet(job, out _)) JobManager.Initialize();
        if (SkillManager.Count == 0) SkillManager.Initialize();
        await using var reader = await ClientPipe.OpenAsync(id + 1, id + 1, 54530069);
        await using var artisan = await ClientPipe.OpenAsync(id, id, 54530069, "Farmer");
        var entry = new GameEntryService(artisan.Session, new GameEntryBackend());
        try
        {
            await reader.DispatchAsync(new JobCrafterDirectoryListRequest(job), new(reader.Session, new GameEntryBackend()));
            await reader.NextEvent<JobCrafterDirectoryListEvent>();
            await artisan.DispatchAsync(new JobBookSubscriptionRequest([job]), entry);
            Assert.Equal(new JobBookSubscription(job, true), Assert.Single((await artisan.NextEvent<JobBookSubscriptionEvent>()).Subscriptions));
            Assert.Equal(id, (await reader.NextEvent<JobCrafterDirectoryEntryUpdateEvent>()).Entry!.Player!.PlayerId);

            await artisan.DispatchAsync(new JobCrafterDirectorySettingsRequest(new(job, false, 210)), entry);
            var settings = await artisan.NextEvent<JobCrafterDirectorySettingsEvent>();
            Assert.Contains(new JobCrafterDirectorySettings(job, false, 200), settings.Settings);
            Assert.Equal(200, (await reader.NextEvent<JobCrafterDirectoryEntryUpdateEvent>()).Entry!.Job!.MinLevel);

            await artisan.DispatchAsync(new JobBookSubscriptionRequest([job]), entry);
            Assert.Equal(new JobBookSubscription(job, false), Assert.Single((await artisan.NextEvent<JobBookSubscriptionEvent>()).Subscriptions));
            Assert.Equal(new JobCrafterDirectoryEntryRemoveEvent(id), await reader.NextEvent<JobCrafterDirectoryEntryRemoveEvent>());
            Assert.Equal(new ArtisanHandler.Setting(200, false, false), DatabaseManager.LoadCrafterSettings(id)[job]);
        }
        finally
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cleanup = db.CreateCommand();
            cleanup.CommandText = "DELETE FROM CharacterCrafterSettings WHERE CharacterId=$id";
            cleanup.Parameters.AddWithValue("$id", id);
            cleanup.ExecuteNonQuery();
        }
    }

    [Fact]
    public async Task Commission_offers_are_mirrored_and_only_the_customer_sets_the_payment()
    {
        await using var magus = await ClientPipe.OpenAsync(8_810_100_097, 8_810_100_097, 54530069);
        await using var customer = await ClientPipe.OpenAsync(8_810_100_098, 8_810_100_098, 54530069);
        Interactives.Initialize();
        Workshops.Initialize();
        if (SkillManager.Count == 0) SkillManager.Initialize();
        InteractiveRegistry.Initialize();
        int skill = InteractiveRegistry.OnMap(magus.Session.MapId).SelectMany(i => i.Actions)
            .First(a => a.Kind == InteractiveActionKind.Workshop && SkillManager.TryGet(a.SkillId, out var s) && s.IsForgemagus).SkillId;
        customer.Session.State.Kamas = 250;
        const int uid = 78765;
        customer.Session.State.EquipmentItems[uid] = new() { Template = Forgemagic.SignatureRune, Position = Equipment.Bag, Uid = uid, Quantity = 2 };
        var entry = new GameEntryService(customer.Session, new GameEntryBackend());
        var crafterEntry = new GameEntryService(magus.Session, new GameEntryBackend());
        await customer.DispatchAsync(new ExchangeMultiCraftRequest(magus.Session.CharacterId, skill, ExchangeType.MulticraftCustomer), entry);
        Assert.Equal(new ExchangeMultiCraftRequestedEvent(magus.Session.CharacterId, ExchangeType.MulticraftCustomer, customer.Session.CharacterId),
            await customer.NextEvent<ExchangeMultiCraftRequestedEvent>());
        Assert.Equal(new ExchangeMultiCraftRequestedEvent(customer.Session.CharacterId, ExchangeType.MulticraftCrafter, customer.Session.CharacterId),
            await magus.NextEvent<ExchangeMultiCraftRequestedEvent>());
#if !JONDO_MODERN_PROTOCOL
        await customer.NextEvent<TagStoragesRefreshEvent>();
        await magus.NextEvent<TagStoragesRefreshEvent>();
#endif
        await magus.DispatchAsync(new ExchangeAcceptRequest(), crafterEntry);
        var job = await customer.NextEvent<JobExperienceOtherPlayerUpdateEvent>();
        Assert.Equal(magus.Session.CharacterId, job.PlayerId);
        Assert.Equal(new ExchangeMultiCraftParticipantStartedEvent(job.Experience!.JobLevel, skill),
            await customer.NextEvent<ExchangeMultiCraftParticipantStartedEvent>());
        Assert.Equal(new ExchangeMultiCraftSkillStartedEvent(skill), await magus.NextEvent<ExchangeMultiCraftSkillStartedEvent>());
        await customer.DispatchAsync(new ExchangeObjectMoveRequest(1, uid), entry);
        var local = await customer.NextEvent<ExchangeObjectAddedToBagEvent>();
        await customer.TheMoveIsAnsweredAsync();
        var remote = await magus.NextEvent<ExchangeObjectAddedToBagEvent>();
        Assert.False(local.Remote);
        Assert.True(remote.Remote);
        Assert.Equal(uid, remote.Object!.Item.Uid);
        Assert.Equal(1, remote.Object.Item.Quantity);

        await magus.DispatchAsync(new ExchangeObjectMoveFromBagRequest(1, uid), crafterEntry);
        foreach (var side in new[] { magus, customer })
        {
            Assert.Equal(uid, (await side.NextEvent<ExchangeObjectRemovedFromBagEvent>()).ObjectUid);
            var added = await side.NextEvent<ExchangeObjectsAddedEvent>();
            Assert.Equal(side == customer, added.Remote);
            Assert.Equal(uid, Assert.Single(added.Objects).Item.Uid);
#if !JONDO_MODERN_PROTOCOL
            Assert.Null(added.FmPower);
#endif
        }
        await customer.DispatchAsync(new ExchangeReadyRequest(true), entry);
        await customer.DispatchAsync(new ExchangeMoveKamaRequest(999), entry);
        foreach (var side in new[] { magus, customer })
        {
            Assert.Equal(new ExchangeReadyEvent(true, customer.Session.CharacterId), await side.NextEvent<ExchangeReadyEvent>());
            Assert.Equal(new ExchangeReadyEvent(false, customer.Session.CharacterId), await side.NextEvent<ExchangeReadyEvent>());
            Assert.Equal(new ExchangeCraftPaymentModifiedEvent(250), await side.NextEvent<ExchangeCraftPaymentModifiedEvent>());
        }
    }

    [Fact]
    public async Task Direct_signature_rune_updates_the_stack_and_returns_the_signed_item()
    {
        const long id = 8_810_100_099;
        await using var pipe = await ClientPipe.OpenAsync(id, id, 54530069, "Signer");
        try
        {
            using var actor = SessionContext.Push(pipe.Session);
            var boots = Equipment.Create(pipe.Session, 8229, 1, [])!;
            var rune = Equipment.Create(pipe.Session, Forgemagic.SignatureRune, 2, [])!;
            pipe.Session.State.Workshop = new() { Magus = true, Item = boots.Uid };
            const int requestUid = -731;
            await pipe.DispatchAsync(new ExchangeSmithMagicRuneRequest(checked((int)rune.Uid)), new(pipe.Session, new GameEntryBackend()), requestUid);
            var added = await pipe.NextEvent<ExchangeObjectsAddedEvent>();
            Assert.Equal(rune.Uid, Assert.Single(added.Objects).Item.Uid);
            Assert.Equal(0f, added.FmPower);
            var remainder = await pipe.NextEvent<ObjectQuantityEvent>();
            Assert.Equal(new ObjectUidWithQuantity(checked((int)rune.Uid), 1), remainder.Object);
            Assert.Equal(new ObjectStorageQuantity(1, ObjectStorage.Inventory), Assert.Single(remainder.StorageQuantities));
            Assert.Equal(rune.Uid, (await pipe.NextEvent<ExchangeObjectRemovedEvent>()).ObjectUid);
            var result = await pipe.NextEvent<ExchangeCraftResultEvent>();
            Assert.Equal(CraftResult.Success, result.Result);
            var description = Assert.IsType<ExchangeCraftResultEventComplementCaseObject>(result.ComplementCase).Value;
            Assert.Equal(MagicPoolStatus.NoChange, description.MagicPoolStatus);
            Assert.Equal(boots.Uid, description.Object.Uid);
            var changed = Assert.Single((await pipe.NextEvent<ExchangeObjectsModifiedEvent>()).Objects);
            Assert.Contains(changed.Item.Effects, e => e.Action == Forgemagic.ModifiedBy && e.EffectCase is ObjectEffectCaseValueString { Value: "Signer" });
            var bag = (await pipe.NextEvent<ObjectModifiedEvent>()).Object!.Item;
            Assert.Equal(boots.Uid, bag.Uid);
            Assert.Contains(bag.Effects, e => e.Action == Forgemagic.ModifiedBy && e.EffectCase is ObjectEffectCaseValueString { Value: "Signer" });
            await pipe.NextEvent<InventoryWeightEvent>();
            await pipe.NextResponse<ExchangeObjectMoveAndSetReadyResponse>(requestUid);
        }
        finally { RecyclingTests.ClearBag(id); }
    }

    [Fact]
    public async Task Applying_a_slotted_rune_via_ready_finishes_without_a_direct_rune_response()
    {
        const long id = 8_810_100_100;
        await using var pipe = await ClientPipe.OpenAsync(id, id, 54530069);
        try
        {
            using var actor = SessionContext.Push(pipe.Session);
            var boots = Equipment.Create(pipe.Session, 8229, 1, [])!;
            Forgemagic.Initialize();
            var rune = Equipment.Create(pipe.Session, 1519, 2, [])!;
            Assert.NotNull(Forgemagic.RuneOf(rune.Template));
            pipe.Session.State.ForgeGod = true;
            pipe.Session.State.Workshop = new() { Magus = true, Item = boots.Uid };
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            await pipe.DispatchAsync(new ExchangeObjectMoveRequest(1, checked((int)rune.Uid)), entry);
            await pipe.NextEvent<ExchangeObjectsAddedEvent>();
            await pipe.TheMoveIsAnsweredAsync();
            await pipe.DispatchAsync(new ExchangeReadyRequest(true), entry);
            await pipe.NextEvent<ObjectQuantityEvent>();
            await pipe.NextEvent<ExchangeObjectRemovedEvent>();
            Assert.Equal(CraftResult.Success, (await pipe.NextEvent<ExchangeCraftResultEvent>()).Result);
            await pipe.NextEvent<ExchangeObjectsModifiedEvent>();
            Assert.Equal(boots.Uid, (await pipe.NextEvent<ObjectModifiedEvent>()).Object!.Item.Uid);
            await pipe.NextEvent<InventoryWeightEvent>();
            await pipe.Quiet();
        }
        finally { RecyclingTests.ClearBag(id); }
    }

    [Fact]
    public async Task A_rune_on_a_stack_changes_one_item_and_leaves_the_rest_as_it_was()
    {
        // A stack of identical items on the magus table: the rune changes the one on the table,
        // which keeps the uid the table shows, and the rest stays a stack with the old effects.
        // The whole stack used to take the rune's result, and the bag was never told of it.
        const long id = 8_810_100_101;
        await using var pipe = await ClientPipe.OpenAsync(id, id, 54530069);
        try
        {
            using var actor = SessionContext.Push(pipe.Session);
            var boots = Equipment.Create(pipe.Session, 8229, 3, [])!;
            Forgemagic.Initialize();
            var rune = Equipment.Create(pipe.Session, 1519, 1, [])!;
            var stat = Forgemagic.RuneOf(rune.Template)!.Value;
            pipe.Session.State.ForgeGod = true;
            pipe.Session.State.Workshop = new() { Magus = true, Item = boots.Uid };
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            await pipe.DispatchAsync(new ExchangeObjectMoveRequest(1, checked((int)rune.Uid)), entry);
            await pipe.NextEvent<ExchangeObjectsAddedEvent>();
            await pipe.TheMoveIsAnsweredAsync();
            await pipe.DispatchAsync(new ExchangeReadyRequest(true), entry);
            await pipe.NextEvent<ObjectDeletedEvent>();
            await pipe.NextEvent<ExchangeObjectRemovedEvent>();
            Assert.Equal(CraftResult.Success, (await pipe.NextEvent<ExchangeCraftResultEvent>()).Result);
            await pipe.NextEvent<ExchangeObjectsModifiedEvent>();

            var rest = (await pipe.NextEvent<ObjectAddedEvent>()).Object.Item;
            Assert.NotEqual(boots.Uid, rest.Uid);
            Assert.Equal(2, rest.Quantity);
            Assert.Empty(rest.Effects);
            var changed = (await pipe.NextEvent<ObjectModifiedEvent>()).Object!.Item;
            Assert.Equal(boots.Uid, changed.Uid);
            Assert.Equal(1, changed.Quantity);
            Assert.Contains(changed.Effects, e => e.Action == stat.Effect);
            await pipe.NextEvent<InventoryWeightEvent>();
            await pipe.Quiet();

            // The database says the same: two rows, one changed item and the untouched rest.
            Equipment.LoadFrom(pipe.Session);
            var stored = Equipment.All(pipe.Session).Where(i => i.Template == 8229).ToList();
            Assert.Equal(2, stored.Count);
            var one = Assert.Single(stored, i => i.Uid == boots.Uid);
            Assert.Equal(1, one.Quantity);
            Assert.Contains(one.Effects, e => e.Effect == stat.Effect);
            var others = Assert.Single(stored, i => i.Uid == rest.Uid);
            Assert.Equal(2, others.Quantity);
            Assert.Empty(others.Effects);
        }
        finally { RecyclingTests.ClearBag(id); }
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
#if !JONDO_MODERN_PROTOCOL
            await crafter.NextEvent<TagStoragesRefreshEvent>();
#endif
        }
        await Inventory();
        Assert.Equal(new ExchangeCraftStartedEvent(121), await crafter.NextEvent<ExchangeCraftStartedEvent>());
        Assert.Equal(121, crafter.Session.State.Workshop!.SkillId);
        Assert.True(breaker.Session.State.Workshop!.Breaker);
        await crafter.DispatchAsync(new ExchangeCraftCountRequest(3), craftEntry);
        Assert.Equal(new ExchangeCraftCountModifiedEvent(3), await crafter.NextEvent<ExchangeCraftCountModifiedEvent>());
        await crafter.DispatchAsync(new ExchangeReadyRequest(true), craftEntry);
        var failed = await crafter.NextEvent<ExchangeCraftResultEvent>();
        Assert.Equal(CraftResult.Impossible, failed.Result);
        Assert.IsType<ExchangeCraftResultEventComplementCaseNone>(failed.ComplementCase);
        await crafter.DispatchAsync(new InventorySourceSelectionRequest([], InventorySourceContext.Craft), craftEntry);
        await Inventory();
#if JONDO_MODERN_PROTOCOL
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
