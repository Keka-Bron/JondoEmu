using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("Dungeon refusal fixture")]
public sealed class DungeonSessionTests
{
    private readonly DungeonManager.Dungeon _dungeon;

    public DungeonSessionTests()
    {
        if (!DungeonManager.IsLoaded) DungeonManager.Initialize();
        _dungeon = DungeonManager.Get(8)!;
        // Always: the maps are read once, and this puts back whatever a test before this one left in their place.
        MapManager.Initialize();
    }

    [Fact]
    public async Task Simultaneous_admissions_use_their_own_keys_and_save_distinct_rooms()
    {
        using var a = new MatchmakingClient(41);
        using var b = new MatchmakingClient(42);
        a.GiveKey();
        b.GiveKey();
        using var context = SessionContext.Push(b.Session);
        async Task Enter(MatchmakingClient client, long room)
        {
            using var turn = await client.Session.EnterTurnAsync();
            Assert.True(await DungeonHandler.EnterByMatchAsync(client.Session, _dungeon, room));
            client.AssertAdmitted(room);
        }

        await Task.WhenAll(Task.Run(() => Enter(a, _dungeon.FirstRoom)), Task.Run(() => Enter(b, _dungeon.Rooms[1])));
        Assert.Same(b.Session, SessionContext.Actual);
    }

    [Fact]
    public async Task An_item_entry_checks_the_user_level_and_spends_only_after_successful_travel()
    {
        using var player = new MatchmakingClient(43);
        using var other = new MatchmakingClient(44);
        player.GiveKey();
        var session = player.Session;
        long uid = Assert.Single(session.State.EquipmentItems).Key;
        using var context = SessionContext.Push(other.Session);
        using var turn = await session.EnterTurnAsync();
        session.State.CharacterLevel = 1;
        Assert.False(await DungeonHandler.EnterByItemAsync(session, _dungeon, uid, 280));
        var warning = player.Next<TextInformationEvent>();
        Assert.Equal(TextInformationType.TextInformationError, warning.MessageType);
        Assert.Equal(InfoMessages.LevelTooLow, warning.MessageId);
        Assert.Empty(warning.Parameters);
        player.AssertKeyKept();

        session.State.CharacterLevel = 200;
        var missing = new DungeonManager.Dungeon { Rooms = { long.MaxValue } };
        Assert.False(await DungeonHandler.EnterByItemAsync(session, missing, uid, 280));
        player.AssertKeyKept();
        player.Quiet();
        Assert.True(await DungeonHandler.EnterByItemAsync(session, _dungeon, uid, 280));
        player.Next<MapChangeOrientationEvent>();
        Assert.Equal(_dungeon.FirstRoom, player.Next<MapCurrentEvent>().MapId);
        player.Next<TimeEvent>();
        Assert.Equal(uid, player.Next<ObjectDeletedEvent>().ObjectUid);
        player.Next<InventoryWeightEvent>();
        Assert.Equal(_dungeon.FirstRoom, DungeonProgress.SavedRoom(player.Id, _dungeon));
        Assert.Empty(session.State.EquipmentItems);
        Assert.DoesNotContain(DatabaseManager.LoadInventory(player.Id), item => item.Uid == uid);
        other.Quiet();
    }

    [Fact]
    public async Task Expedition_level_refusal_closes_only_the_speakers_dialogue_before_the_warning()
    {
        Npcs.Initialize();
        Expeditions.Initialize();
        var offer = Expeditions.Offers.First(o => DungeonManager.Get(o.DungeonId)!.MinLevel > 1);
        using var speaker = new MatchmakingClient(54);
        using var other = new MatchmakingClient(55);
        var state = speaker.Session.State;
        state.MapId = state.OpenDialogueMapId = _dungeon.EntranceMapId;
        state.OpenDialogueNpcId = Expeditions.Npc;
        state.CharacterLevel = 1;
        using var context = SessionContext.Push(other.Session);
        using var turn = await speaker.Session.EnterTurnAsync();
        var result = await ExpeditionHandler.ReplyAsync(speaker.Session, offer.Begin);
        Assert.Equal(ExpeditionHandler.Done, result.Question);
        speaker.Next<DialogLeaveEvent>();
        Assert.Equal(InfoMessages.LevelTooLow, speaker.Next<TextInformationEvent>().MessageId);
        Assert.Equal(0, state.OpenDialogueNpcId);
        Assert.Equal(_dungeon.EntranceMapId, state.MapId);
        other.Quiet();
    }

    [Fact]
    public async Task Keyring_use_is_weekly_per_character_and_does_not_consume_the_ring()
    {
        using var owner = new MatchmakingClient(45);
        using var other = new MatchmakingClient(46);
        foreach (var client in new[] { owner, other })
        {
            using var setup = SessionContext.Push(client.Session);
            Equipment.Add(client.Session, 1, DungeonHandler.Keyring, 1, Equipment.Bag, null);
        }
        using var context = SessionContext.Push(other.Session);
        using var turn = await owner.Session.EnterTurnAsync();
        try
        {
            Assert.True(DungeonHandler.CanEnterByMatch(owner.Session, _dungeon));
            Assert.True(await DungeonHandler.EnterByMatchAsync(owner.Session, _dungeon));
            Assert.False(DungeonHandler.CanEnterByMatch(owner.Session, _dungeon));
            Assert.True(DungeonHandler.CanEnterByMatch(other.Session, _dungeon));
            Assert.Equal(1, owner.Session.State.EquipmentItems[1].Quantity);
            Assert.Equal(_dungeon.FirstRoom, owner.Session.MapId);
            other.Quiet();
        }
        finally
        {
            DungeonProgress.SetRoom(owner.Id, _dungeon, 0);
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var clear = connection.CreateCommand();
            clear.CommandText = "DELETE FROM CharacterKeyring WHERE CharacterId IN ($owner, $other) AND DungeonId = $dungeon";
            clear.Parameters.AddWithValue("$owner", owner.Id);
            clear.Parameters.AddWithValue("$other", other.Id);
            clear.Parameters.AddWithValue("$dungeon", _dungeon.Id);
            clear.ExecuteNonQuery();
        }
    }

    [Fact]
    public async Task Resume_closes_the_dialog_before_moving_to_the_speakers_checkpoint_without_charging()
    {
        const int npc = int.MaxValue - 9, reply = 24967;
        using var guardian = DungeonRefusalTests.InstallGuardian(npc, new() { Resume = reply });
        using var speaker = new MatchmakingClient(47);
        using var other = new MatchmakingClient(48);
        speaker.GiveKey();
        other.GiveKey();
        DungeonProgress.SetRoom(speaker.Id, _dungeon, _dungeon.Rooms[1]);
        DungeonProgress.SetRoom(other.Id, _dungeon, _dungeon.FirstRoom);
        var state = speaker.Session.State;
        state.MapId = state.OpenDialogueMapId = _dungeon.EntranceMapId;
        state.OpenDialogueNpcId = npc;
        using var context = SessionContext.Push(other.Session);
        await speaker.Send(new NpcDialogReplyRequest(reply));
        speaker.Next<DialogLeaveEvent>();
        speaker.Next<MapChangeOrientationEvent>();
        Assert.Equal(_dungeon.Rooms[1], speaker.Next<MapCurrentEvent>().MapId);
        Assert.Equal(_dungeon.Rooms[1], state.MapId);
        Assert.Equal(0, state.OpenDialogueNpcId);
        speaker.AssertKeyKept();
        other.Quiet();
    }

    [Fact]
    public async Task Party_call_skips_a_busy_member_and_moves_the_available_member_under_their_turn()
    {
        const int npc = int.MaxValue - 10, reply = 24968;
        using var guardian = DungeonRefusalTests.InstallGuardian(npc, new() { PartyCall = reply, PartyCalls = new HashSet<long> { reply } });
        using var speaker = new MatchmakingClient(49);
        using var busy = new MatchmakingClient(50);
        using var available = new MatchmakingClient(51);
        speaker.PartyWith(busy, available);
        var state = speaker.Session.State;
        state.MapId = state.OpenDialogueMapId = _dungeon.EntranceMapId;
        state.OpenDialogueNpcId = npc;
        long original = busy.Session.MapId;
        using var hold = await busy.Session.EnterTurnAsync();
        await speaker.Send(new NpcDialogReplyRequest(reply)).WaitAsync(TimeSpan.FromSeconds(5));
        speaker.Next<DialogLeaveEvent>();
        var notice = speaker.Next<TextInformationEvent>();
        Assert.Contains(CommandTexts.Get(state.Language, "dungeon.party_called", 1), Assert.Single(notice.Parameters));
        Assert.Equal(original, busy.Session.MapId);
        Assert.Null(await busy.Session.TryEnterTurnAsync(TimeSpan.Zero));
        busy.Quiet();
        using var released = await available.Session.TryEnterTurnAsync(TimeSpan.Zero);
        Assert.NotNull(released);
        Assert.Equal(_dungeon.EntranceMapId, available.Session.MapId);
        available.Next<MapChangeOrientationEvent>();
        Assert.Equal(_dungeon.EntranceMapId, available.Next<MapCurrentEvent>().MapId);
    }

    [Fact]
    public void Hub_destination_depends_on_the_winners_own_progress()
    {
        var caverns = DungeonManager.Get(60)!;
        var hub = caverns.Hub!;
        using var winner = new MatchmakingClient(52);
        using var other = new MatchmakingClient(53);
        using var context = SessionContext.Push(other.Session);
        long last = hub.Rooms.Keys.First();
        try
        {
            foreach (long room in hub.Rooms.Keys.Skip(1)) DungeonProgress.SetHubWin(winner.Id, caverns, room);
            Assert.Equal(hub.Then, DungeonHandler.AfterAWinIn(winner.Id, last).Map);
            Assert.Equal(hub.Room, DungeonHandler.AfterAWinIn(other.Id, last).Map);
        }
        finally { DungeonProgress.SetHubWin(winner.Id, caverns, 0); }
    }
}
