using System.Collections.Concurrent;
using System.Reflection;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

// Prism changes broadcast to the entire world; the existing conquest collection
// owns that global fanout and the temporary alliance/prism store overrides.
[Collection("conquests")]
public sealed class CollectorPrismPresenceTests : IDisposable
{
    private const long Map = 91_966_001, Owner = 9_966_000_001, Account = 8_966_000_001;
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"jondo-actor-presence-{Guid.NewGuid():N}.db");

    public CollectorPrismPresenceTests()
    {
        AllianceStore.ConnectionStringOverride = $"Data Source={_file}";
        TaxCollectorStore.ConnectionStringOverride = $"Data Source={_file}";
        PrismStore.ConnectionStringOverride = $"Data Source={_file}";
        SetMap(838);
    }

    public void Dispose()
    {
        MapManager.Maps.Remove(Map);
        TaxCollectorStore.ConnectionStringOverride = null;
        PrismStore.ConnectionStringOverride = null;
        AllianceStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(_file);
        try { File.Delete(_file); } catch (IOException) { }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Placement_spends_the_item_then_sends_own_actor_peers_and_feature_notice_with_own_failure_stopping_fanout(
        bool prism, bool ownFailure)
    {
        MapManager.Initialize();
        Interactives.Initialize();
        var area = MapManager.Maps.Values.First(map => Interactives.IsCapturable(map.SubAreaId)
            && Interactives.AreaOfSubArea(map.SubAreaId) != 45);
        SetMap(area.SubAreaId);
        var alliance = Alliance();
        int template = PlacementTemplate(prism, area.SubAreaId);
        var item = DatabaseManager.AddPieceToInventory(Owner, template, "[]")!;
        Assert.NotNull(item);
        var codec = new RecordingCodec { FailShow = ownFailure };
        await using var own = await ClientPipe.OpenAsync(Account, Owner, Map, "Placer", codec);
        using var peer = new Recipient(Owner + 1, Map);
        using var fighter = new Recipient(Owner + 2, Map, fightId: 77);
        using var elsewhere = new Recipient(Owner + 3, Map + 1);
        try
        {
            using (SessionContext.Push(own.Session))
            using (await own.Session.EnterTurnAsync())
            using (await peer.Session.EnterTurnAsync())
            {
                own.Session.State.CellId = 312;
                own.Session.State.Orientation = 7;
                Equipment.Add(own.Session, item.Uid, template, 1, Equipment.Bag, null);
                var placing = prism
                    ? PrismHandler.TryPlaceAsync(own.Session, Equipment.ByUid(own.Session, item.Uid)!)
                    : TaxCollectorHandler.TryPlaceAsync(own.Session, Equipment.ByUid(own.Session, item.Uid)!);
                if (ownFailure) await Assert.ThrowsAsync<IOException>(() => placing);
                else Assert.True(await placing.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Null(Equipment.ByUid(own.Session, item.Uid));
            }
            // The spent item leaves and the bag is weighed, both typed through the same codec, before
            // the own actor; a failure on the actor still stops everything after it.
            Assert.Equal(new byte[] { 0x71, 1 }, await Read(own));
            Assert.Equal(checked((int)item.Uid), Assert.IsType<ObjectDeletedEvent>(codec.Frames[0].Content).ObjectUid);
            Assert.Equal(new byte[] { 0x71, 2 }, await Read(own));
            Assert.IsType<InventoryWeightEvent>(codec.Frames[1].Content);
            Assert.Equal(ownFailure ? 3 : 4, codec.Frames.Count);
            var actor = Show(codec.Frames[2]);
            Assert.Equal(312, actor.Disposition.CellId);
            Assert.Equal(Direction.NorthEast, actor.Disposition.Direction);
            Assert.Equal(prism ? PrismStore.OnMap(Map)!.ContextId : TaxCollectorStore.OnMap(Map)!.ContextId, actor.ActorId);
            if (ownFailure)
            {
                Assert.False(own.FromServer.DataAvailable);
                Assert.Empty(peer.Packets);
                Assert.Empty(fighter.Packets);
                Assert.Empty(elsewhere.Packets);
            }
            else
            {
                Assert.Equal(new byte[] { 0x71, 3 }, await Read(own));
                Assert.Equal(new byte[] { 0x71, 4 }, await Read(own));
                if (prism)
                    Assert.Equal(4, Assert.IsType<PrismAddOrUpdateEvent>(codec.Frames[3].Content).PrismLocalizedInformation!.Prism!.CristalNumberLeft);
                else
                {
                    Assert.Equal(TaxCollectorStore.OnMap(Map)!.Uuid, Assert.IsType<TaxCollectorAddedEvent>(codec.Frames[3].Content).TaxCollector!.Uid);
                }
                Assert.Equal(prism ? new[] { "typed-show", nameof(PrismAddOrUpdateEvent) } : new[] { "typed-show" }, peer.Labels);
                if (prism) OwnAndForeign(codec.Frames[2], peer.Codec.Frames[0]);
                else Assert.Same(codec.Frames[2].Content, peer.Codec.Frames[0].Content);
                Assert.Equal(prism ? new[] { nameof(PrismAddOrUpdateEvent) } : [], fighter.Labels);
                Assert.Equal(prism ? new[] { nameof(PrismAddOrUpdateEvent) } : [], elsewhere.Labels);
            }
        }
        finally
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var clean = db.CreateCommand();
            clean.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $owner;";
            clean.Parameters.AddWithValue("$owner", Owner);
            clean.ExecuteNonQuery();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Fight_survival_restores_a_typed_actor_after_feature_notices_and_isolates_failed_map_recipients(
        bool prism, bool transportFailure)
    {
        var alliance = Alliance();
        var collector = prism ? null : TaxCollectorStore.Place(alliance.Id, Owner, "Owner", Map, 838, 312, 5, 78, 241);
        var standing = prism ? PrismStore.Place(alliance.Id, 838, Map, 312, 5) : null;
        long actorId = standing?.ContextId ?? collector!.ContextId;
        var fight = new FightInstance(7_966_001, Map, Map + 9)
        {
            DefenderLeaderId = actorId, TaxCollectorUuid = collector?.Uuid,
        };
        using var own = new Recipient(Owner, Map);
        using var peer = new Recipient(Owner + 1, Map);
        using var broken = new Recipient(Owner + 2, Map, failTransport: transportFailure);
        broken.Codec.Fail = !transportFailure;
        using var fighter = new Recipient(Owner + 3, Map, fightId: fight.FightId + 1);
        using var elsewhere = new Recipient(Owner + 4, Map + 1);
        using (SessionContext.Push(elsewhere.Session))
        using (await peer.Session.EnterTurnAsync())
        {
            if (prism) await PrismHandler.FightEndedAsync(fight, attackersWon: false);
            else await TaxCollectorHandler.FightEndedAsync(fight, attackersWon: false);
            Assert.Same(elsewhere.Session, SessionContext.Actual);
        }
        Assert.Equal(prism ? new[] { nameof(PrismAttackResultEvent), "typed-show" } : new[] { nameof(TaxCollectorAttackResultEvent), nameof(TaxCollectorStateUpdateEvent), "typed-show" }, own.Labels);
        if (prism)
            Assert.Equal(PrismAttackResult.DefendersWin, Assert.IsType<PrismAttackResultEvent>(own.Codec.Frames[0].Content).PrismAttackResult);
        else
        {
            Assert.False(Assert.IsType<TaxCollectorAttackResultEvent>(own.Codec.Frames[0].Content).Dead);
            Assert.Equal(new TaxCollectorStateUpdateEvent(collector!.Uuid, TaxCollectorState.StateCollecting), own.Codec.Frames[1].Content);
        }
        Assert.Equal(actorId, Show(own.Codec.Frames[^1]).ActorId);
        Assert.Equal(actorId, Show(Assert.Single(peer.Codec.Frames)).ActorId);
        if (prism) OwnAndForeign(own.Codec.Frames[^1], peer.Codec.Frames[0]);
        else Assert.Same(own.Codec.Frames[^1].Content, peer.Codec.Frames[0].Content);
        Assert.Empty(broken.Packets);
        Assert.Single(broken.Codec.Frames);
        Assert.Empty(fighter.Packets);
        Assert.Empty(elsewhere.Packets);
        Assert.True(SessionRegistry.TryGet(broken.Session.Id, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Alliance_dissolution_removes_the_actor_only_from_roleplay_then_sends_the_prism_world_notice(bool prism)
    {
        var alliance = Alliance();
        var collector = prism ? null : TaxCollectorStore.Place(alliance.Id, Owner, "Owner", Map, 838, 312, 5, 78, 241);
        var standing = prism ? PrismStore.Place(alliance.Id, 838, Map, 312, 5) : null;
        long actorId = standing?.ContextId ?? collector!.ContextId;
        using var own = new Recipient(Owner, Map);
        using var peer = new Recipient(Owner + 1, Map);
        using var fighter = new Recipient(Owner + 2, Map, fightId: 77);
        using var elsewhere = new Recipient(Owner + 3, Map + 1);
        if (prism) await PrismHandler.AllianceDissolvedAsync(alliance.Id);
        else await TaxCollectorHandler.AllianceDissolvedAsync(alliance.Id);
        Assert.Equal(new ContextRemoveElementEvent(actorId), own.Codec.Frames[0].Content);
        Assert.Equal(new ContextRemoveElementEvent(actorId), peer.Codec.Frames[0].Content);
        Assert.Equal(prism ? new[] { "typed-remove", nameof(PrismRemoveEvent) } : new[] { "typed-remove" }, own.Labels);
        Assert.Equal(own.Labels, peer.Labels);
        Assert.Equal(prism ? new[] { nameof(PrismRemoveEvent) } : [], fighter.Labels);
        Assert.Equal(prism ? new[] { nameof(PrismRemoveEvent) } : [], elsewhere.Labels);
        Assert.Null(PrismStore.OnMap(Map));
        Assert.Null(TaxCollectorStore.OnMap(Map));
    }

    [Fact]
    public async Task Collected_collector_sends_collection_before_typed_removal_and_member_list_updates()
    {
        var alliance = Alliance();
        var collector = TaxCollectorStore.Place(alliance.Id, Owner, "Owner", Map, 838, 312, 5, 78, 241)!;
        using var own = new Recipient(Owner, Map);
        using var peer = new Recipient(Owner + 1, Map);
        using (SessionContext.Push(own.Session))
            await TaxCollectorHandler.CollectAsync(own.Session, collector.Uuid);
        Assert.Collection(own.Codec.Frames,
            frame => Assert.Empty(Assert.IsType<ExchangeTaxCollectorGetEvent>(frame.Content).Objects),
            frame => Assert.Equal(new ContextRemoveElementEvent(collector.ContextId), frame.Content),
            frame => Assert.Equal(Owner, Assert.IsType<TaxCollectorHarvestedEvent>(frame.Content).HarvesterId),
            frame => Assert.Equal(new TaxCollectorRemovedEvent(collector.Uuid), frame.Content));
        Assert.Equal(new[] { "typed-remove" }, peer.Labels);
        Assert.Null(TaxCollectorStore.OnMap(Map));
    }

    [Fact]
    public async Task Defeated_collector_sends_fight_result_before_typed_removal_list_update_and_owner_notice()
    {
        var alliance = Alliance();
        var collector = TaxCollectorStore.Place(alliance.Id, Owner, "Owner", Map, 838, 312, 5, 78, 241)!;
        using var own = new Recipient(Owner, Map);
        using var peer = new Recipient(Owner + 1, Map);
        var fight = new FightInstance(7_966_003, Map, Map + 9) { TaxCollectorUuid = collector.Uuid };
        await TaxCollectorHandler.FightEndedAsync(fight, attackersWon: true);
        Assert.Collection(own.Codec.Frames,
            frame => Assert.True(Assert.IsType<TaxCollectorAttackResultEvent>(frame.Content).Dead),
            frame => Assert.Equal(new ContextRemoveElementEvent(collector.ContextId), frame.Content),
            frame => Assert.Equal(new TaxCollectorRemovedEvent(collector.Uuid), frame.Content),
            frame => Assert.Equal(1579, Assert.IsType<TextInformationEvent>(frame.Content).MessageId));
        Assert.Equal(new[] { "typed-remove" }, peer.Labels);
        Assert.Null(TaxCollectorStore.OnMap(Map));
    }

    [Fact]
    public async Task Conquest_change_sends_world_information_before_a_detached_typed_actor_and_hides_the_actor_while_fighting()
    {
        var alliance = Alliance();
        var prism = PrismStore.Place(alliance.Id, 838, Map, 312, 5)!;
        using var own = new Recipient(Owner, Map);
        using var peer = new Recipient(Owner + 1, Map);
        using var fighter = new Recipient(Owner + 2, Map, fightId: 77);
        using var elsewhere = new Recipient(Owner + 3, Map + 1);
        const long next = 1_800_123_456_789;
        await ConquestHandler.ChangeStateAsync(prism, PrismStore.Pacified, next);
        Assert.Equal(new[] { nameof(PrismAddOrUpdateEvent), "typed-show" }, own.Labels);
        Assert.Equal(own.Labels, peer.Labels);
        Assert.Equal(new[] { nameof(PrismAddOrUpdateEvent) }, fighter.Labels);
        Assert.Equal(fighter.Labels, elsewhere.Labels);
        var ours = Assert.IsType<PrismAddOrUpdateEvent>(own.Codec.Frames[0].Content).PrismLocalizedInformation!.Prism!;
        Assert.Equal(4, ours.CristalNumberLeft);
        Assert.Equal(0, ours.Cristal!.CristalObject.Item.Gid);
        var theirs = Assert.IsType<PrismAddOrUpdateEvent>(peer.Codec.Frames[0].Content).PrismLocalizedInformation!.Prism!;
        Assert.Null(theirs.CristalNumberLeft);
        Assert.Null(theirs.Cristal);
        var actor = Show(own.Codec.Frames[1]);
        var state = Assert.IsType<RolePlayActorCasePrismActor>(Roleplay(actor).ActorCase).Value;
        Assert.Equal(PrismState.Protected, state.State);
        Assert.Equal(next, state.NextEvolutionDate);
        Assert.Equal(prism.PlacedUtcMs / 1000, state.PlacementDate);
        OwnAndForeign(own.Codec.Frames[1], peer.Codec.Frames[1]);
        var active = (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
            .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var fight = new FightInstance(7_966_002, Map) { DefenderLeaderId = prism.ContextId };
        Assert.True(active.TryAdd(fight.FightId, fight));
        try { await ConquestHandler.ChangeStateAsync(prism, PrismStore.Weakened, next + 90_000); }
        finally { active.TryRemove(fight.FightId, out _); }
        Assert.Equal(new[] { nameof(PrismAddOrUpdateEvent), "typed-show", nameof(PrismAddOrUpdateEvent) }, own.Labels);
        Assert.Equal(own.Labels, peer.Labels);
        Assert.Equal(PrismState.Protected, state.State);
        Assert.Equal(next, state.NextEvolutionDate);
    }

    [Fact]
    public async Task Prism_defence_announces_the_entity_first_and_updates_members_after_the_tab_closes()
    {
        var alliance = Alliance();
        var prism = PrismStore.Place(alliance.Id, 838, Map, 312, 5)!;
        var fight = new FightInstance(7_966_004, Map)
        {
            Reglas = FightRules.ContraPrisma, DefenderLeaderId = prism.ContextId
        };
        fight.Azul.Add(new Fighter { Id = Owner + 7, Name = "Attacker" });
        await using var member = await ClientPipe.OpenAsync(Account, Owner, Map + 1);
        await using var outsider = await ClientPipe.OpenAsync(Account + 7, Owner + 7, Map);
        await member.DispatchAsync(new AllianceFightListenStopRequest());
        PrismHandler.OnFightCreated(fight);
        var key = new SocialFightInformation(SocialFightType.Prism, Map, (int)fight.FightId);
        try
        {
            await AllianceFights.AnnounceAsync(fight);
            var start = await member.NextEvent<AllianceFightStartedEvent>();
            Assert.Equal(key, start.FightInformation);
            Assert.Equal(FightPhase.JoiningPhase, start.Phase!.Phase);
            Assert.True(start.Phase.PhaseEndTimestamp > 0);
            var first = await member.NextEvent<AllianceFightFighterAddedEvent>();
            Assert.Equal(Team.Defender, first.Team);
            Assert.Equal(prism.ContextId, first.Fighter!.Id);
            var basic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(first.Fighter.ComplementCase).Value;
            Assert.Equal("3451", basic.Name);
            Assert.Equal(-2, Assert.IsType<CharacterBasicInformationComplementCaseCharacterLook>(basic.ComplementCase).Value.BreedId);
            var attacker = await member.NextEvent<AllianceFightFighterAddedEvent>();
            Assert.Equal(Team.Challenger, attacker.Team);
            Assert.Equal(Owner + 7, attacker.Fighter!.Id);
            await AllianceFights.StartedAsync(fight);
            Assert.Equal(new AllianceFightPhaseUpdateEvent(key, new(0, FightPhase.PositioningPhase)),
                await member.NextEvent<AllianceFightPhaseUpdateEvent>());
        }
        finally { await AllianceFights.CloseAsync(fight); }
        Assert.Equal(new AllianceFightFinishedEvent(key), await member.NextEvent<AllianceFightFinishedEvent>());
        await outsider.Quiet();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Remote_alliance_defender_leaves_the_captured_map_before_the_alliance_list_notice(bool failOwnTeam)
    {
        MapManager.Initialize();
        Interactives.Initialize();
        const long fightId = 7_966_003, oldMap = Map + 20, arena = Map + 30;
        var alliance = Alliance();
        var active = (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
            .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var fight = new FightInstance(fightId, Map, arena)
        {
            Reglas = FightRules.ContraRecaudador, DefenderLeaderId = -20006, TaxCollectorUuid = "presence-collector",
        };
        fight.SetPlacementCells([312, 313], [352, 353]);
        fight.AddPlayer(new() { Id = Owner + 50, Name = "Attacker", CurrentHP = 100, MaxHP = 100 });
        fight.AddMonster(new() { Id = -1, IsMonster = true, CurrentHP = 100, MaxHP = 100, TaxCollectorFirstName = 35, TaxCollectorLastName = 109 });
        var collector = TaxCollectorStore.Place(alliance.Id, Owner, "Owner", Map, 838, 312, 5, 35, 109)!;
        AllianceFights.Open(fight, SocialFightType.TaxCollector, Map, alliance.Id,
            () => AllianceFightMessages.Collector(collector, alliance));
        Assert.True(active.TryAdd(fightId, fight));
        var codec = new RecordingCodec { FailTeam = failOwnTeam, UseWireEncoding = true };
        await using var own = await ClientPipe.OpenAsync(Account, Owner, oldMap, "Defender", codec);
        using var oldPeer = new Recipient(Owner + 1, oldMap);
        using var otherFight = new Recipient(Owner + 2, oldMap, fightId: fightId + 1);
        using var roleplay = new Recipient(Owner + 3, Map);
        AllianceStore.Join(Owner + 1, alliance.Id);
        try
        {
            using (SessionContext.Push(own.Session))
            using (await own.Session.EnterTurnAsync())
            using (await oldPeer.Session.EnterTurnAsync())
            {
                await own.DispatchAsync(new AllianceFightListenStartRequest());
                var line = Assert.Single((await own.NextEvent<AllianceFightsInformationEvent>()).AllianceFights);
                Assert.Equal(new SocialFightInformation(SocialFightType.TaxCollector, Map, (int)fightId), line.SocialFightInfo);
                Assert.Equal(FightPhase.JoiningPhase, line.Phase!.Phase);
                Assert.Equal(Owner + 50, Assert.Single(line.Attackers).Id);
                var basic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(Assert.Single(line.Defenders).ComplementCase).Value;
                Assert.Equal("z,31", basic.Name);
                var appearance = Assert.IsType<CharacterBasicInformationComplementCaseCharacterLook>(basic.ComplementCase).Value;
                Assert.Equal(-5, appearance.BreedId);
                Assert.IsType<CharacterLookComplementCaseNone>(appearance.ComplementCase);
                await own.DispatchAsync(new AllianceFightJoinRequest(null));
                await own.DispatchAsync(new AllianceFightJoinRequest(line.SocialFightInfo! with { MapId = oldMap }));
                await own.DispatchAsync(new AllianceFightReplaceRequest(line.SocialFightInfo, Owner));
                await own.DispatchAsync(new AllianceFightLeaveRequest(null));
                await own.DispatchAsync(new AllianceFightListenStopRequest());
                Assert.Equal(0, own.Session.State.FightId);
                Assert.False(own.FromServer.DataAvailable);
                await own.DispatchAsync(new AllianceFightJoinRequest(line.SocialFightInfo), uid: -8).WaitAsync(TimeSpan.FromSeconds(10));
            }
            // A failed mirrored fight-team delivery is isolated; the completed join still
            // removes the defender from his old map before notifying alliance observers.
            var removal = new GameCodec().Decode(oldPeer.Packets[0]);
            Assert.Equal(new ContextRemoveElementEvent(Owner), removal.Content);
            Assert.Null(removal.Uid);
            var joined = Assert.IsType<AllianceFightFighterAddedEvent>(Assert.Single(oldPeer.Codec.Frames).Content);
            Assert.Equal(Team.Defender, joined.Team);
            Assert.Equal(Owner, joined.Fighter!.Id);
            Assert.Single(codec.Frames, frame => frame.Content is ContextRemoveElementEvent);
            Assert.Equal(nameof(AllianceFightFighterAddedEvent), oldPeer.Labels[1]);
            Assert.Empty(otherFight.Packets);
            Assert.Equal(arena, own.Session.MapId);
            Assert.Equal(oldMap, own.Session.State.RoleplayMapId);
            Assert.Equal(fightId, own.Session.State.FightId);
            Assert.Contains(roleplay.Codec.Frames, frame => frame.Content is ContextRemoveElementEvent { ElementId: Owner });
            if (!failOwnTeam)
            {
                var key = joined.FightInformation!;
                await using var replacement = await ClientPipe.OpenAsync(Account + 4, Owner + 4, oldMap + 1, "Replacement");
                await replacement.DispatchAsync(new AllianceFightReplaceRequest(key, Owner));
                Assert.Equal(0, replacement.Session.State.FightId); // Not an alliance member.
                AllianceStore.Join(Owner + 4, alliance.Id);
                Assert.Equal(FightInstance.JoinRefusal.TeamFull, fight.CanJoin(FightInstance.Rojos, FightHandler.CapOf(fight)));
                await replacement.DispatchAsync(new AllianceFightReplaceRequest(key, Owner));
                Assert.Equal(0, own.Session.State.FightId);
                Assert.Equal(fightId, replacement.Session.State.FightId);
                await replacement.DispatchAsync(new AllianceFightLeaveRequest(key));
                Assert.Equal(0, replacement.Session.State.FightId);
                Assert.Equal(new[] { Owner, Owner + 4 }, oldPeer.Codec.Frames.Select(f => f.Content)
                    .OfType<AllianceFightFighterRemovedEvent>().Select(e => e.FighterId));
            }
        }
        finally
        {
            active.TryRemove(fightId, out _);
            await AllianceFights.CloseAsync(fight);
        }
    }

    private static AllianceStore.Alliance Alliance() => AllianceStore.Create(Owner, "Presence", "PRS", 104, 8, 12345, 97, 11862276);
    private static void SetMap(int area) => MapManager.Maps[Map] = new() { MapId = Map, SubAreaId = area, Outdoor = true };
    private static Task<byte[]> Read(ClientPipe pipe)
        => Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5));
    /// <summary>The prism on the map: its alliance's own carries its crystals and no alliance, which is how the client knows it; anybody else's, its alliance alone.</summary>
    private static void OwnAndForeign(GameFrame own, GameFrame foreign)
    {
        var ours = Assert.IsType<RolePlayActorCasePrismActor>(Roleplay(Show(own)).ActorCase).Value;
        Assert.Null(ours.AllianceInformation);
        Assert.NotNull(ours.CristalNumberLeft);
        Assert.NotNull(ours.Cristal);
        var theirs = Assert.IsType<RolePlayActorCasePrismActor>(Roleplay(Show(foreign)).ActorCase).Value;
        Assert.NotNull(theirs.AllianceInformation);
        Assert.Null(theirs.CristalNumberLeft);
        Assert.Null(theirs.Cristal);
    }

    private static ActorPositionInformation Show(GameFrame frame)
    {
        Assert.Null(frame.Uid);
        return Assert.Single(Assert.IsType<GameRolePlayShowActorsEvent>(frame.Content).Actors);
    }
    private static RolePlayActor Roleplay(ActorPositionInformation actor)
        => Assert.IsType<ActorInformationCaseRolePlayActor>(actor.ActorInformation!.ActorCase).Value;

    private static int PlacementTemplate(bool prism, int area)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT DISTINCT t.Id FROM ItemTemplates t
            JOIN json_each(t.Data, '$.possibleEffects.Array') p
            JOIN ItemEffects e ON e.Rid = json_extract(p.value, '$.rid')
            WHERE e.EffectId = $effect ORDER BY t.Id;
            """;
        query.Parameters.AddWithValue("$effect", prism ? PrismHandler.PlaceEffect : TaxCollectorHandler.PlaceEffect);
        using var rows = query.ExecuteReader();
        var candidates = new List<int>();
        while (rows.Read()) candidates.Add(rows.GetInt32(0));
        return candidates.First(id => prism
            ? PrismHandler.CriterionHolds(DatabaseManager.GetItemTemplateCriterion(id), Owner, area)
            : TaxCollectorHandler.CriterionHolds(DatabaseManager.GetItemTemplateCriterion(id), Owner, Interactives.LevelOfSubArea(area)));
    }

    private sealed class RecordingCodec : IGameCodec
    {
        internal List<GameFrame> Frames = [];
        internal bool Fail;
        internal bool FailTeam;
        internal bool FailShow;
        internal bool UseWireEncoding;
        public byte[] Encode(GameFrame frame)
        {
            Frames.Add(frame);
            if (Fail || FailTeam && frame.Content is FightTeamUpdateEvent || FailShow && frame.Content is GameRolePlayShowActorsEvent)
                throw new IOException("recipient codec failed");
            return UseWireEncoding ? new GameCodec().Encode(frame) : [0x71, checked((byte)Frames.Count)];
        }
        public GameFrame Decode(ReadOnlySpan<byte> payload) => UseWireEncoding ? new GameCodec().Decode(payload)
            : throw new InvalidOperationException("Unexpected presence decode");
    }

    private sealed class Recipient : IDisposable
    {
        internal List<byte[]> Packets = [];
        internal RecordingCodec Codec = new();
        internal GameSession Session;
        internal string[] Labels => Packets.Select(packet => packet is [0x71, var index]
            ? Codec.Frames[index - 1].Content switch
            {
                ContextRemoveElementEvent => "typed-remove",
                TextInformationEvent => "typed-notice",
                GameRolePlayShowActorsEvent => "typed-show",
                var other => other.GetType().Name,
            }
            : ConnectionProtocol.ReadOpcode(packet)!).ToArray();
        internal Recipient(long id, long map, long fightId = 0, bool failTransport = false)
        {
            Session = new(Codec, packet =>
            {
                if (failTransport && packet is [0x71, _]) throw new IOException("recipient transport failed");
                Packets.Add(packet);
                return Task.CompletedTask;
            });
            Session.BindAccount(id, 1);
            Session.State.CharacterId = id;
            Session.State.MapId = map;
            Session.State.FightId = fightId;
            Session.EnterWorld();
            Assert.True(SessionRegistry.Register(Session));
        }
        public void Dispose() => SessionRegistry.Unregister(Session);
    }
}
