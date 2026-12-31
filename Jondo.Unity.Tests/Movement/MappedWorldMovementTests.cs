using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Movement;

[Collection("MapManager")]
public sealed class MappedWorldMovementTests
{
    private const long MapId = 192937990;
    private static readonly GameCodec Codec = new();

    private static void LoadWorld()
    {
        if (MapManager.GetMapInfo(MapId) == null) MapManager.Initialize();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        DatabaseManager.MoveScrollsOutOfTheBase(db);
    }

    // Independent 3.6.10.10 envelope/payload construction, including unpacked repeated
    // scalars which the old hand-written movement reader did not handle.
    private static byte[] Move(long mapId, int[] keys, bool cautious, bool unpacked)
    {
        var body = Pb.New().Var(1, mapId).VarIfNotZero(3, cautious ? 1 : 0);
        if (unpacked) foreach (int key in keys) body.Var(2, key);
        else body.Packed(2, keys.Select(k => (long)k));
        return Pb.New().Msg(2, Pb.New().Msg(1, Pb.New().Str(1, "type.ankama.com/jrw").Msg(2, body)).Var(2, -3)).Build();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Walk_broadcasts_typed_cells_to_the_map_then_notifies_followers_on_other_maps(bool cautious, bool unpacked)
    {
        LoadWorld();
        var order = new ConcurrentQueue<string>();
        using var mover = new Peer(MapId, _ => order.Enqueue("movement"));
        using var observer = new Peer(MapId, _ => order.Enqueue("movement"));
        using var follower = new Peer(MapId + 1, _ => order.Enqueue("follow"));
        var party = Parties.Create(mover.Session.CharacterId);
        try
        {
            Assert.True(Parties.Invite(party, follower.Session.CharacterId, mover.Session.CharacterId));
            Assert.True(Parties.Accept(party, follower.Session.CharacterId));
            Assert.NotNull(Parties.Follow(follower.Session.CharacterId, out _));
            mover.Session.State.CellId = 100;
            byte[] bytes = Move(MapId, [(3 << 12) | 100, (5 << 12) | 114], cautious, unpacked);
            using (SessionContext.Push(observer.Session))
            {
                using var turn = await mover.Session.EnterTurnAsync();
                Assert.True(await MovementDispatch.TryHandleAsync(mover.Session, GameNodeProxy.DecodeRequest(mover.Session, bytes)));
                Assert.Same(observer.Session, SessionContext.Actual);
            }
            Assert.Equal(114, mover.Session.State.CellId);
            Assert.Equal(5, mover.Session.State.Orientation);
            Assert.Equal(MapId, mover.Session.State.PendingMovementMapId);
            Assert.Equal(114, mover.Session.State.PendingMovementCellId);
            Assert.Equal(new[] { "movement", "movement", "follow" }, order.ToArray());
            byte[] emitted = Assert.Single(mover.Packets);
            Assert.Same(emitted, Assert.Single(observer.Packets));
            var movement = Assert.IsType<GameMapMovementEvent>(Codec.Decode(emitted).Content);
            Assert.Equal(new[] { 100, 114 }, movement.Cells);
            Assert.Equal(mover.Session.CharacterId, movement.CharacterId);
            Assert.Equal(cautious, movement.Cautious);
            // The old wire-only facing field is deliberately not invented as a stable member.
            Assert.DoesNotContain(ProtoMessage.Parse(Codec.ReadEnvelope(emitted).Content.Value.ToByteArray()).Fields,
                f => f.FieldNumber == 2);
            Assert.Equal("ikv", Codec.ReadEnvelope(Assert.Single(follower.Packets)).Alias);
        }
        finally { Parties.Dissolve(party); }
    }

    [Fact]
    public async Task Long_walk_broadcasts_every_crossing_including_the_last_straight_run()
    {
        LoadWorld();
        using var mover = new Peer(MapId);
        mover.Session.State.CellId = 520;
        // Final movement request in the November 29 trace (uid 48).
        await WorldMoveHandler.ConfirmMovementAsync(mover.Session,
            new(MapId, [25096, 29108, 24999, 28899, 28737], false));
        var move = Assert.IsType<GameMapMovementEvent>(Codec.Decode(Assert.Single(mover.Packets)).Content);
        Assert.Equal(new[] { 520, 492, 464, 436, 423, 395, 367, 339, 311, 283, 255, 227,
            213, 200, 186, 173, 159, 146, 132, 119, 105, 92, 78, 65 }, move.Cells);
        Assert.Equal(65, mover.Session.State.PendingMovementCellId);
        Assert.Equal(7, mover.Session.State.Orientation);
    }

    [Fact]
    public async Task Cancellation_and_confirmation_clear_the_right_sessions_pending_movement()
    {
        LoadWorld();
        using var mover = new Peer(MapId);
        using var other = new Peer(MapId);
        int stop = MapManager.WalkableCells[MapId].First(c => c != 414);
        mover.Session.State.CellId = 414;
        mover.Session.State.PendingMovementMapId = MapId;
        mover.Session.State.PendingMovementCellId = 414;
        other.Session.State.PendingMovementMapId = MapId;
        other.Session.State.PendingMovementCellId = 88;
        using (SessionContext.Push(other.Session))
        {
            var bad = Codec.Encode(new(new MapMovementCancelRequest(9999), 1));
            Assert.True(await MovementDispatch.TryHandleAsync(mover.Session, GameNodeProxy.DecodeRequest(mover.Session, bad)));
            Assert.Equal(414, mover.Session.State.CellId);
            var cancel = Codec.Encode(new(new MapMovementCancelRequest(stop), 2));
            Assert.True(await MovementDispatch.TryHandleAsync(mover.Session, GameNodeProxy.DecodeRequest(mover.Session, cancel)));
            Assert.Equal(stop, mover.Session.State.CellId);
            Assert.False(WorldMoveHandler.TryTakeCompletedMovement(mover.Session.State, out _, out _));
            Assert.Empty(mover.Packets);

            var confirm = Codec.Encode(new(new MapMovementConfirmRequest(), -12));
            Assert.True(await MovementDispatch.TryHandleAsync(mover.Session, GameNodeProxy.DecodeRequest(mover.Session, confirm)));
            Assert.Equal(-12, Codec.Decode(Assert.Single(mover.Packets)).Uid);
            Assert.Equal(MapId, other.Session.State.PendingMovementMapId);
            Assert.Equal(88, other.Session.State.PendingMovementCellId);
        }
        Assert.Empty(other.Packets);
    }

    [Fact]
    public async Task Crossing_capacity_updates_the_local_cannot_run_restriction()
    {
        LoadWorld();
        using var mover = new Peer(MapId);
        mover.Session.State.CellId = 100;
        int purse = 8815;
        long heavy = ConnectionProtocol.Capacity(mover.Session.State) / Math.Max(1, DatabaseManager.GetItemRealWeight(purse)) + 1;
        if (DatabaseManager.GetItemRealWeight(purse) == 0) return;   // no item data
        mover.Session.State.EquipmentItems[1] = new Equipment.Item { Uid = 1, Template = purse, Quantity = (int)heavy };

        await WorldMoveHandler.ConfirmMovementAsync(mover.Session, new(MapId, [(3 << 12) | 100, (5 << 12) | 114], false));
        // The local client is told it cannot run.
        var told = Assert.Single(mover.Packets.Select(p => Codec.Decode(p).Content).OfType<CharacterRestrictionsEvent>());
        Assert.Equal(mover.Session.CharacterId, told.CharacterId);
        Assert.Equal(new[] { Restriction.CannotRun, Restriction.CannotAttackAsMutant }, told.Restrictions);

        // Once told, not again for the next step.
        mover.Packets.Clear();
        await WorldMoveHandler.ConfirmMovementAsync(mover.Session, new(MapId, [(7 << 12) | 114, (7 << 12) | 100], false));
        Assert.DoesNotContain(mover.Packets, p => Codec.Decode(p).Content is CharacterRestrictionsEvent);

        mover.Session.State.EquipmentItems.Clear();
        mover.Packets.Clear();
        await WorldMoveHandler.ConfirmMovementAsync(mover.Session, new(MapId, [(3 << 12) | 100, (5 << 12) | 114], false));
        // Under again: told he can run, with every player's restriction left -- the whole list.
        var free = Assert.Single(mover.Packets.Select(p => Codec.Decode(p).Content).OfType<CharacterRestrictionsEvent>());
        Assert.Equal(new[] { Restriction.CannotAttackAsMutant }, free.Restrictions);
    }

    /// <summary>
    /// A mount takes the place of a pet that gives strength, and with it goes what one could carry: whoever then carries too
    /// much walks, and is told why. The mount itself, of any kind, slows nobody down.
    /// </summary>
    [Theory]
    [InlineData(97)]    // dragoturkey
    [InlineData(196)]   // seemyool
    [InlineData(207)]   // rhineetle
    [InlineData(121)]   // petsmount
    public async Task Changing_a_strong_pet_for_a_mount_says_why_he_walks(int kind)
    {
        LoadWorld();
        using var mover = new Peer(MapId);
        var state = mover.Session.State;
        state.CellId = 100;
        const int purse = 8815;
        int weight = DatabaseManager.GetItemRealWeight(purse), mount = ItemOf(kind);
        Assert.True(weight > 0);
        Assert.True(Mounts.IsRideable(mount));

        var pet = new Equipment.Item { Uid = 2, Template = 6894, Quantity = 1, Position = 8, Effects = { new Equipment.ItemEffect(118, 600, 0, 0) } };
        state.EquipmentItems[2] = pet;
        long strong = ConnectionProtocol.Capacity(state);
        state.EquipmentItems.Remove(2);
        long usual = ConnectionProtocol.Capacity(state);
        Assert.Equal(5 * 600, strong - usual);

        async Task<GamePayload[]> Step()
        {
            mover.Packets.Clear();
            state.CellId = 100;
            await WorldMoveHandler.ConfirmMovementAsync(mover.Session, new(MapId, [(3 << 12) | 100, (5 << 12) | 114], false));
            return [.. mover.Packets.Select(p => Codec.Decode(p).Content)];
        }
        void Wear(int item) => state.EquipmentItems[2] = new Equipment.Item { Uid = 2, Template = item, Quantity = 1, Position = 8 };

        // Light: he runs on it, and nothing is said.
        Wear(mount);
        Assert.False(OverloadRestriction.IsOverloaded(state));
        Assert.DoesNotContain(await Step(), said => said is CharacterRestrictionsEvent or TextInformationEvent);

        state.EquipmentItems[1] = new Equipment.Item { Uid = 1, Template = purse, Quantity = checked((int)((usual + strong) / 2 / weight)) };
        state.EquipmentItems[2] = pet;
        Assert.DoesNotContain(await Step(), said => said is CharacterRestrictionsEvent or TextInformationEvent);

        Wear(mount);
        var told = await Step();
        Assert.Contains(Restriction.CannotRun, Assert.Single(told.OfType<CharacterRestrictionsEvent>()).Restrictions);
        Assert.Contains(ConnectionProtocol.Capacity(state).ToString(), Assert.Single(Assert.Single(told.OfType<TextInformationEvent>()).Parameters));
        Assert.DoesNotContain(await Step(), said => said is TextInformationEvent);

        state.EquipmentItems[2] = pet;
        Assert.DoesNotContain(Restriction.CannotRun, Assert.Single((await Step()).OfType<CharacterRestrictionsEvent>()).Restrictions);
    }

    private static int ItemOf(int kind)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT MIN(Id) FROM ItemTemplates WHERE Type = $kind;";
        command.Parameters.AddWithValue("$kind", kind);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    /// <summary>
    /// The actor block's restrictions (its f7) say the same: sent on every map, the plain 0x0b
    /// put an overloaded character back to running.
    /// </summary>
    [Fact]
    public void The_actor_block_carries_cannot_run_while_overloaded()
    {
        Assert.Equal(new[] { Restriction.CannotAttackAsMutant }, OverloadRestriction.ForActor(-424242));

        LoadWorld();
        using var mover = new Peer(MapId);
        int weight = DatabaseManager.GetItemRealWeight(8815);
        Assert.True(weight > 0);
        mover.Session.State.EquipmentItems[1] = new Equipment.Item
        {
            Uid = 1, Template = 8815,
            Quantity = checked((int)(ConnectionProtocol.Capacity(mover.Session.State) / weight + 1)),
        };
        HumanoidInformation Human() => Assert.IsType<NamedActorCaseHumanoidInformation>(
            Assert.IsType<RolePlayActorCaseNamedActor>(Assert.IsType<ActorInformationCaseRolePlayActor>(
                MapActorMessages.Player(new() { Id = mover.Session.CharacterId, Name = "Walker" }, 100, 0, 1,
                    new([], 3, 1, [], [], []), null, null, []).ActorInformation!.ActorCase).Value.ActorCase).Value.ActorCase).Value;

        Assert.Equal(new[] { Restriction.CannotRun, Restriction.CannotAttackAsMutant }, Human().Restrictions);
        Assert.True(mover.Session.State.ToldOverloaded);
        mover.Session.State.EquipmentItems.Clear();
        Assert.Equal(new[] { Restriction.CannotAttackAsMutant }, Human().Restrictions);
        Assert.False(mover.Session.State.ToldOverloaded);
    }

    [Fact]
    public async Task A_weight_refresh_only_clears_the_recipients_overload_after_sending_weight()
    {
        LoadWorld();
        using var mover = new Peer(MapId);
        using var other = new Peer(MapId);
        mover.Session.State.ToldOverloaded = other.Session.State.ToldOverloaded = true;
        using (SessionContext.Push(other.Session))
        {
            await InventoryMessages.WeighAsync(mover.Session);
            await InventoryMessages.WeighAsync(mover.Session);
        }
        Assert.Collection(mover.Packets.Select(p => Codec.Decode(p).Content),
            e => Assert.IsType<InventoryWeightEvent>(e),
            e => Assert.Equal(new[] { Restriction.CannotAttackAsMutant }, Assert.IsType<CharacterRestrictionsEvent>(e).Restrictions),
            e => Assert.IsType<InventoryWeightEvent>(e));
        Assert.False(mover.Session.State.ToldOverloaded);
        Assert.True(other.Session.State.ToldOverloaded);
        Assert.Empty(other.Packets);
    }

    [Fact]
    public async Task Cell_zero_and_invalid_facing_preserve_proto3_and_existing_orientation_semantics()
    {
        LoadWorld();
        using var mover = new Peer(MapId);
        mover.Session.State.Orientation = 6;
        await WorldMoveHandler.ConfirmMovementAsync(mover.Session, new(MapId, [8 << 12], false));
        Assert.Equal(0, mover.Session.State.CellId);
        Assert.Equal(6, mover.Session.State.Orientation);
        Assert.Equal(0, mover.Session.State.PendingMovementCellId);
        Assert.Equal(new[] { 0 }, Assert.IsType<GameMapMovementEvent>(Codec.Decode(Assert.Single(mover.Packets)).Content).Cells);
    }

    [Fact]
    public async Task Haven_bag_audience_is_bound_to_the_owner_not_the_ambient_session()
    {
        LoadWorld();
        Merkasako.Initialize();
        Assert.NotEmpty(Merkasako.Themes);
        long mapId = Merkasako.MapOfTheme(Merkasako.Themes[0]);
        using var host = new Peer(mapId);
        using var guest = new Peer(mapId);
        using var stranger = new Peer(mapId);
        guest.Session.State.HavenBagOwnerId = host.Session.CharacterId;
        var audience = host.Session.Map;
        using (SessionContext.Push(stranger.Session))
            Assert.Equal(2, await audience.SendAsync(new PongEvent(false)));
        Assert.Single(host.Packets);
        Assert.Single(guest.Packets);
        Assert.Empty(stranger.Packets);

        host.Session.State.HavenBagOwnerId = stranger.Session.CharacterId;
        Assert.Equal(1, await audience.SendAsync(new PongEvent(false)));
        Assert.Equal(2, guest.Packets.Count);
        Assert.Single(host.Packets);
        Assert.Empty(stranger.Packets);
    }

    [Fact]
    public async Task House_audience_retains_the_captured_door_and_instance()
    {
        LoadWorld();
        Houses.Initialize();
        Assert.True(Houses.TryGetDoor(212601864, 522653, out var door));
        Assert.True(door.HasCopy(2));
        using var host = new Peer(door.InteriorMapId);
        using var guest = new Peer(door.InteriorMapId);
        using var stranger = new Peer(door.InteriorMapId);
        foreach (var peer in new[] { host, guest, stranger })
        {
            peer.Session.State.HouseEntryMapId = door.MapId;
            peer.Session.State.HouseEntryElementId = door.ElementId;
            peer.Session.State.HouseEntryInstance = peer == stranger ? 2 : 1;
        }
        Assert.NotEqual(HouseHandler.HouseOf(host.Session.State), HouseHandler.HouseOf(stranger.Session.State));
        var audience = host.Session.Map;
        using (SessionContext.Push(stranger.Session))
            Assert.Equal(2, await audience.SendAsync(new PongEvent(false)));
        Assert.Single(host.Packets);
        Assert.Single(guest.Packets);
        Assert.Empty(stranger.Packets);
        host.Session.State.HouseEntryInstance = 2;
        Assert.Equal(1, await audience.SendAsync(new PongEvent(false)));
        Assert.Equal(2, guest.Packets.Count);
        Assert.Single(host.Packets);
        Assert.Empty(stranger.Packets);
    }

    private sealed class Peer : IDisposable
    {
        private static long _nextId = 91_000_000_000;
        internal ConcurrentQueue<byte[]> Packets { get; } = new();
        internal GameSession Session { get; }
        internal Peer(long mapId, Action<byte[]>? sent = null)
        {
            Session = new GameSession(Codec, bytes => { Packets.Enqueue(bytes); sent?.Invoke(bytes); return Task.CompletedTask; });
            long id = Interlocked.Increment(ref _nextId);
            Session.BindAccount(id, 1);
            Session.State.CharacterId = id;
            Session.State.MapId = mapId;
            Session.EnterWorld();
            Assert.True(SessionRegistry.Register(Session));
        }
        public void Dispose() => SessionRegistry.Unregister(Session);
    }
}
