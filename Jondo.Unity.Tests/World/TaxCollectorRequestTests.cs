using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("alliances")]
public sealed class TaxCollectorRequestTests : IDisposable
{
    private const long Leader = 9_972_601_001, Member = Leader + 1, Map = 191105026;
    private readonly string file = Path.Combine(Path.GetTempPath(), $"collector-requests-{Guid.NewGuid():N}.db");
    private readonly AllianceStore.Alliance alliance;
    private readonly TaxCollectorStore.TaxCollector collector;

    public TaxCollectorRequestTests()
    {
        AllianceStore.ConnectionStringOverride = TaxCollectorStore.ConnectionStringOverride =
            PrismStore.ConnectionStringOverride = $"Data Source={file}";
        alliance = AllianceStore.Create(Leader, "Night Owls", "OWL", 101, 202, 0x123456, 0, 0xabcdef);
        AllianceStore.Join(Member, alliance.Id);
        collector = TaxCollectorStore.Place(alliance.Id, Leader, "Leader", Map, 95, 312, 5, 78, 241);
    }

    public void Dispose()
    {
        AllianceStore.ConnectionStringOverride = TaxCollectorStore.ConnectionStringOverride = PrismStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(file);
        File.Delete(file);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Talk_and_collect_target_different_identities_and_only_members_get_the_harvest(bool loot)
    {
        await using var owner = await ClientPipe.OpenAsync(Leader, Leader, Map, "Leader");
        await using var member = await ClientPipe.OpenAsync(Member, Member, Map + 1);
        await using var outsider = await ClientPipe.OpenAsync(Member + 1, Member + 1, Map);
        await owner.DispatchAsync(new TaxCollectorFightRequest()); // Own alliance.
        await owner.DispatchAsync(new TaxCollectorCollectRequest(""));
        Assert.Equal(TaxCollectorErrorReason.TaxCollectorErrorUnknown, (await owner.NextEvent<TaxCollectorErrorEvent>()).Reason);
        await outsider.DispatchAsync(new TaxCollectorCollectRequest(collector.Uuid));
        Assert.Equal(TaxCollectorErrorReason.TaxCollectorNotOwned, (await outsider.NextEvent<TaxCollectorErrorEvent>()).Reason);
        await member.DispatchAsync(new TaxCollectorCollectRequest(collector.Uuid));
        Assert.Equal(TaxCollectorErrorReason.TaxCollectorErrorUnknown, (await member.NextEvent<TaxCollectorErrorEvent>()).Reason);

        int context = checked((int)collector.ContextId);
        await owner.DispatchAsync(new NpcGenericActionRequest(3, Map, context));
        Assert.Equal(new NpcDialogCreationEvent(Map, context), await owner.NextEvent<NpcDialogCreationEvent>());
        var question = await owner.NextEvent<TaxCollectorDialogQuestionEvent>();
        Assert.Equal((1000, 200, 1, alliance.Uuid), (question.MaxPods, question.Prospecting, question.TaxCollectorsCount, question.AllianceInformation!.Uid));
        Assert.Null(question.PossibleAttack);
        await owner.DispatchAsync(new DialogLeaveRequest());
        await owner.NextEvent<DialogLeaveEvent>();

        if (loot) TaxCollectorStore.AddItem(collector, 303, 4);
        await owner.DispatchAsync(new TaxCollectorCollectRequest(collector.Uuid), uid: -8);
        if (loot)
        {
            var opened = await owner.NextEvent<ExchangeRecycleStartedEvent>();
            Assert.Equal((50, 50), (opened.PercentToPlayer, opened.PercentToAlliance));
            var item = Assert.Single(opened.Items);
            Assert.Equal((Equipment.Bag, 303, 4, 2_100_000_000), (item.Position, item.Item.Gid, item.Item.Quantity, item.Item.Uid));
            var bench = owner.Session.State.Workshop!.Recycle!;
            Assert.Equal(bench.Possessed, opened.AdjacentSubareasPossessed);
            Assert.Equal(bench.Unpossessed, opened.AdjacentSubareasNotPossessed);
        }
        foreach (var recipient in new[] { owner, member })
        {
            var notice = await recipient.NextEvent<ExchangeTaxCollectorGetEvent>();
            Assert.Equal((Map, 95, collector.Uuid, "Leader"), (notice.Coordinates!.MapId, notice.Coordinates.SubAreaId, notice.CollectorName, notice.UserName));
            Assert.Equal(loot ? 4 * DatabaseManager.GetItemRealWeight(303) : 0, notice.Pods);
            Assert.Equal(7312, notice.Look!.Bones);
            if (loot) Assert.Equal(new ObjectGidWithQuantity(303, 4), Assert.Single(notice.Objects));
            else Assert.Empty(notice.Objects);
            if (recipient == owner) Assert.Equal(collector.ContextId, (await owner.NextEvent<ContextRemoveElementEvent>()).ElementId);
            Assert.Equal(new TaxCollectorHarvestedEvent(collector.Uuid, Leader, "Leader"), await recipient.NextEvent<TaxCollectorHarvestedEvent>());
            Assert.Equal(new TaxCollectorRemovedEvent(collector.Uuid), await recipient.NextEvent<TaxCollectorRemovedEvent>());
        }
        Assert.Equal(collector.ContextId, (await outsider.NextEvent<ContextRemoveElementEvent>()).ElementId);
        if (loot)
        {
            var bench = owner.Session.State.Workshop!;
            await owner.DispatchAsync(new DialogLeaveRequest());
            await owner.NextEvent<ExchangeLeaveEvent>();
            Assert.Null(owner.Session.State.Workshop);
            Assert.Empty(bench.Slots);
            Assert.Empty(bench.Recycle!.Loot);
        }
        await outsider.Quiet();
        await owner.DispatchAsync(new TaxCollectorCollectRequest(collector.Uuid));
        Assert.Equal(TaxCollectorErrorReason.TaxCollectorErrorUnknown, (await owner.NextEvent<TaxCollectorErrorEvent>()).Reason);
    }

    [Fact]
    public async Task Member_harvest_identifies_both_players_and_records_the_offline_placers_report_once()
    {
        AllianceStore.SetRank(Member, AllianceStore.RankLeader);
        await using var harvester = await ClientPipe.OpenAsync(Member, Member, Map, "Harvester");
        await harvester.DispatchAsync(new TaxCollectorCollectRequest(collector.Uuid));
        var notice = await harvester.NextEvent<ExchangeTaxCollectorGetEvent>();
        Assert.Equal((Leader, "Leader", "Harvester"), (notice.CallerId, notice.CallerName, notice.UserName));
        await harvester.NextEvent<ContextRemoveElementEvent>();
        Assert.Equal(Member, (await harvester.NextEvent<TaxCollectorHarvestedEvent>()).HarvesterId);
        await harvester.NextEvent<TaxCollectorRemovedEvent>();
        await using var owner = await ClientPipe.OpenAsync(Leader, Leader, Map);
        await TaxCollectorHandler.OnWorldEntryAsync(owner.Session);
        var report = Assert.Single((await owner.NextEvent<TaxCollectorMovementsOfflineEvent>()).Movements);
        Assert.Equal((Member, "Harvester", TaxCollectorMovementType.TaxCollectorHarvested),
            (report.PlayerId, report.PlayerName, report.MovementType));
        Assert.Empty(TaxCollectorStore.TakeAbsences(Leader));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Attack_and_settlement_notify_members_in_order_even_away_from_the_map(bool defeated)
    {
        await using var member = await ClientPipe.OpenAsync(Member, Member, Map + 1);
        await using var outsider = await ClientPipe.OpenAsync(Member + 1, Member + 1, Map + 1);
        var fight = new FightInstance(7_972_601, Map) { TaxCollectorUuid = collector.Uuid };
        await TaxCollectorHandler.AttackedAsync(fight, collector, alliance);
        await TaxCollectorHandler.FightStartedAsync(fight);
        await TaxCollectorHandler.FightEndedAsync(fight, defeated);
        var attack = await member.NextEvent<TaxCollectorAttackedEvent>();
        Assert.Equal((Map, 95, 78, 241), (attack.Coordinates!.MapId, attack.Coordinates.SubAreaId, attack.FirstNameId, attack.LastNameId));
        Assert.Equal(new TaxCollectorStateUpdateEvent(collector.Uuid, TaxCollectorState.StateWaitingForHelp), await member.NextEvent<TaxCollectorStateUpdateEvent>());
        Assert.Equal(new TaxCollectorStateUpdateEvent(collector.Uuid, TaxCollectorState.StateFighting), await member.NextEvent<TaxCollectorStateUpdateEvent>());
        Assert.Equal(new TaxCollectorAttackResultEvent(attack.Coordinates, defeated, 78, 241), await member.NextEvent<TaxCollectorAttackResultEvent>());
        if (defeated)
        {
            Assert.Equal(collector.Uuid, (await member.NextEvent<TaxCollectorRemovedEvent>()).TaxCollectorUid);
            Assert.Equal(TaxCollectorStore.AbsenceDefeated, Assert.Single(TaxCollectorStore.TakeAbsences(Leader)).Kind);
        }
        else Assert.Equal(new TaxCollectorStateUpdateEvent(collector.Uuid, TaxCollectorState.StateCollecting), await member.NextEvent<TaxCollectorStateUpdateEvent>());
        await outsider.Quiet();
    }

    [Fact]
    public async Task Consultation_is_read_only_edits_are_private_until_close_and_preset_edits_reach_members()
    {
        await using var owner = await ClientPipe.OpenAsync(Leader, Leader, Map + 1);
        await using var member = await ClientPipe.OpenAsync(Member, Member, Map);
        var uid = collector.Uuid;
        await member.DispatchAsync(new TaxCollectorUpdatesListenStartRequest(uid));
        Assert.Equal(uid, (await member.NextEvent<TaxCollectorUpdatesListeningConfirmationEvent>()).Information!.Uid);
        await member.DispatchAsync(new ExchangeTaxCollectorEquipmentRequest(uid));
        Assert.Equal(TaxCollectorErrorReason.TaxCollectorNoRights, (await member.NextEvent<TaxCollectorErrorEvent>()).Reason);
        await member.DispatchAsync(new TaxCollectorCollectRequest(uid));
        Assert.Equal(TaxCollectorErrorReason.TaxCollectorNoRights, (await member.NextEvent<TaxCollectorErrorEvent>()).Reason);
        await owner.DispatchAsync(new ExchangeTaxCollectorEquipmentRequest(uid));
        await owner.NextEvent<TaxCollectorUpdatesListeningConfirmationEvent>();
        Assert.Null(owner.Session.State.TaxCollectorExchange);
        owner.Session.State.MapId = Map;
        await owner.DispatchAsync(new ExchangeTaxCollectorEquipmentRequest(uid));
        Assert.Equal(uid, (await owner.NextEvent<ExchangeTaxCollectorEquipmentStartedEvent>()).TaxCollectorInformation!.Uid);
        await owner.DispatchAsync(new TaxCollectorOrderedSpellAddRequest(uid, null));
        await owner.DispatchAsync(new TaxCollectorOrderedSpellAddRequest("wrong", new(64128, 0)));
        await owner.DispatchAsync(new TaxCollectorOrderedSpellAddRequest(uid, new(64128, 0)));
        Assert.Equal(new TaxCollectorOrderedSpell(64128, 0), Assert.Single((await owner.NextEvent<TaxCollectorOrderedSpellUpdatedEvent>()).Spells));
        await owner.DispatchAsync(new TaxCollectorOrderedSpellAddRequest(uid, new(64128, 6)));
        await owner.DispatchAsync(new TaxCollectorOrderedSpellMoveRequest(uid, 0, 5));
        Assert.Equal(new TaxCollectorOrderedSpell(64128, 5), Assert.Single((await owner.NextEvent<TaxCollectorOrderedSpellUpdatedEvent>()).Spells));
        await owner.DispatchAsync(new TaxCollectorOrderedSpellRemoveRequest(uid, 5));
        Assert.Empty((await owner.NextEvent<TaxCollectorOrderedSpellUpdatedEvent>()).Spells);
        await owner.DispatchAsync(new DialogLeaveRequest());
        await owner.NextEvent<ExchangeLeaveEvent>();
        foreach (var recipient in new[] { owner, member })
            Assert.Empty((await recipient.NextEvent<TaxCollectorAddedEvent>()).TaxCollector!.Spells);
        await owner.DispatchAsync(new TaxCollectorOrderedSpellAddRequest(uid, new(64128, 0)));
        Assert.Empty(TaxCollectorStore.SpellsOf(collector));

        var preset = alliance.Uuid;
        await member.DispatchAsync(new TaxCollectorPresetSpellAddRequest(preset, new(64128, 0)));
        await owner.DispatchAsync(new TaxCollectorPresetSpellAddRequest("wrong", new(64128, 0)));
        await owner.DispatchAsync(new TaxCollectorPresetSpellAddRequest(preset, null));
        await owner.DispatchAsync(new TaxCollectorPresetSpellAddRequest(preset, new(64136, 0)));
        await owner.DispatchAsync(new TaxCollectorPresetSpellMoveRequest(preset, 0, 4));
        await owner.DispatchAsync(new TaxCollectorPresetsUpdatesListenStartRequest());
        foreach (var recipient in new[] { owner, member })
        {
            Assert.Equal(new TaxCollectorOrderedSpell(64136, 0), Assert.Single((await recipient.NextEvent<TaxCollectorPresetSpellUpdatedEvent>()).Spells));
            Assert.Equal(new TaxCollectorOrderedSpell(64136, 4), Assert.Single((await recipient.NextEvent<TaxCollectorPresetSpellUpdatedEvent>()).Spells));
        }
        var saved = Assert.Single((await owner.NextEvent<TaxCollectorPresetsEvent>()).Presets);
        Assert.Equal(preset, saved.PresetUid);
        Assert.Equal(new TaxCollectorOrderedSpell(64136, 4), Assert.Single(saved.Spells));
        await owner.DispatchAsync(new TaxCollectorPresetSpellRemoveRequest(preset, 4));
        foreach (var recipient in new[] { owner, member })
            Assert.Empty((await recipient.NextEvent<TaxCollectorPresetSpellUpdatedEvent>()).Spells);
        await owner.DispatchAsync(new TaxCollectorPresetsUpdatesListenStopRequest());
        await owner.Quiet();
    }

    [Fact]
    public async Task Exchange_moves_one_piece_replaces_its_slot_and_returns_the_original_stack_before_weighing()
    {
        await using var owner = await ClientPipe.OpenAsync(Leader, Leader, Map);
        await using var member = await ClientPipe.OpenAsync(Member, Member, Map);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT MIN(Id) FROM ItemTemplates WHERE Type = 279;";
        int chest = Convert.ToInt32(query.ExecuteScalar());
        try
        {
            int stack = checked((int)DatabaseManager.AddItemToInventory(Leader, chest, 2).Uid);
            int replacement = checked((int)DatabaseManager.AddPieceToInventory(Leader, chest, "[[118,23]]").Uid);
            Equipment.LoadFrom(owner.Session);
            await owner.DispatchAsync(new ExchangeTaxCollectorEquipmentRequest(collector.Uuid));
            await owner.NextEvent<ExchangeTaxCollectorEquipmentStartedEvent>();
            await owner.DispatchAsync(new ExchangeObjectMoveRequest(1, stack), uid: -17);
            Assert.Equal(new ObjectUidWithQuantity(stack, 1), (await owner.NextEvent<ObjectQuantityEvent>()).Object);
            var first = await owner.NextEvent<TaxCollectorEquipmentUpdateEvent>();
            Assert.True(first.Added);
            Assert.Equal((collector.Uuid, 5, chest, 1), (first.TaxCollectorUid, first.Object!.Position, first.Object.Item.Gid, first.Object.Item.Quantity));
            var weight = await owner.NextEvent<InventoryWeightEvent>();
            await owner.TheMoveIsAnsweredAsync(-17);

            await owner.DispatchAsync(new ExchangeObjectMoveRequest(1, replacement));
            Assert.Equal(new ObjectUidWithQuantity(stack, 2), (await owner.NextEvent<ObjectQuantityEvent>()).Object);
            var removed = await owner.NextEvent<TaxCollectorEquipmentUpdateEvent>();
            Assert.False(removed.Added);
            Assert.Equal(first.Object.Item.Uid, removed.Object!.Item.Uid);
            Assert.Equal(replacement, (await owner.NextEvent<ObjectDeletedEvent>()).ObjectUid);
            var second = await owner.NextEvent<TaxCollectorEquipmentUpdateEvent>();
            Assert.True(second.Added);
            Assert.Single(second.Object!.Item.Effects);
            Assert.Equal(weight, await owner.NextEvent<InventoryWeightEvent>());
            await owner.TheMoveIsAnsweredAsync();

            await owner.DispatchAsync(new ExchangeObjectMoveRequest(-1, second.Object.Item.Uid));
            Assert.Equal(chest, (await owner.NextEvent<ObjectAddedEvent>()).Object.Item.Gid);
            Assert.False((await owner.NextEvent<TaxCollectorEquipmentUpdateEvent>()).Added);
            Assert.Equal(weight.InventoryWeight + DatabaseManager.GetItemRealWeight(chest), (await owner.NextEvent<InventoryWeightEvent>()).InventoryWeight);
            await owner.TheMoveIsAnsweredAsync();
            Assert.Empty(TaxCollectorStore.EquipmentOf(collector));
            Assert.Equal(3, Equipment.All(owner.Session).Sum(i => i.Quantity));
            await member.Quiet();
        }
        finally
        {
            StorageStacks.TakeAll(TaxCollectorStore.EquipmentPrefix(collector));
            query.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $owner;";
            query.Parameters.AddWithValue("$owner", Leader);
            query.ExecuteNonQuery();
        }
    }
}
