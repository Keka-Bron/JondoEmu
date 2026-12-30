#if JONDO_PROTOCOL_3_8_1_2
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Network.Connection;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class NovemberProtocolTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unhandled_or_undecodable_November_requests_never_reach_August_routing(bool valid)
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => Task.CompletedTask);
        byte[] request = valid ? codec.Encode(new GameFrame(new FriendSetStatusShareRequest(true), 7)) : [0xff];

        var result = await GameNodeProxy.DispatchPacketAsync(session, request,
            new GameEntryService(session, new GameEntryBackend()),
            () => throw new InvalidOperationException("August dispatcher called for a November packet"));
        Assert.Equal(GameEntryResult.Unhandled, result);
    }

    [Fact]
    public async Task November_prism_attack_is_claimed_before_world_entry_despite_the_August_preset_alias()
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected reply"));
        var request = codec.Encode(new GameFrame(new PrismAttackRequest(), 7));
        Assert.Equal("ifu", codec.ReadEnvelope(request).Alias); // August's preset item removal.
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new GameEntryService(session, new GameEntryBackend()),
            () => throw new InvalidOperationException("Unexpected August fallback")));
    }

    [Fact]
    public async Task Gift_claims_can_be_answered_at_character_selection_but_hunt_flags_require_world_entry()
    {
        var codec = new GameCodec();
        var sent = new List<GameFrame>();
        var session = new GameSession(codec, packet => { sent.Add(codec.Decode(packet)); return Task.CompletedTask; });
        session.BindAccount(99_000_017, 1);
        var entry = new GameEntryService(session, new GameEntryBackend());
        GameRequest[] requests = [new TreasureHuntFlagRequest(TreasureHuntType.Classic, 2),
            new TreasureHuntFlagRemoveRequest(2, TreasureHuntType.Classic),
            new GameActionItemConsumeRequest(4, 0)]; // Invalid recipient: the list again, nothing granted.
        foreach (var request in requests)
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, codec.Encode(new(request, 0)),
                entry, () => throw new InvalidOperationException("Unexpected August fallback")));
        Assert.IsType<GameActionItemListEvent>(Assert.Single(sent).Content);
    }

    [Fact]
    public void November_server_selection_can_list_a_breed_21_character()
    {
        var servers = ConnectionAccountProjection.ServerList(
            [new DatabaseManager.DbServer { Id = 290, Type = 1, Joinable = true }],
            [new DbCharacter { ServerId = 290, Name = "Novembre", Breed = 21, Sex = 1, Level = 2 }],
            DateTimeOffset.UnixEpoch);
        var character = Assert.Single(Assert.Single(servers.Servers).Characters);
        Assert.Equal("Novembre", character.Name);
        Assert.Equal(21, character.Breed);
    }

    [Fact]
    public async Task A_November_movement_confirmation_reaches_the_typed_handler()
    {
        byte[] request = Pb.New().Msg(1,
            Pb.New().Var(1, 42).Msg(2, Pb.New().Str(1, "type.ankama.com/jsv"))).Build();
        byte[] expected = Pb.New().Msg(3,
            Pb.New().Msg(1, Pb.New().Str(1, "type.ankama.com/jry")).Var(2, 42)).Build();
        var packets = new List<byte[]>();
        var session = new GameSession(new GameCodec(), packet => { packets.Add(packet); return Task.CompletedTask; });
        session.BindAccount(99_000_001, 1);
        session.State.CharacterId = 99_000_001;
        session.State.MapId = session.State.PendingMovementMapId = 12_000_020;
        session.State.CellId = session.State.PendingMovementCellId = 42;
        session.EnterWorld();

        var frame = GameNodeProxy.DecodeRequest(session, request);
        Assert.IsType<MapMovementConfirmRequest>(frame?.Content);
        Assert.True(await MovementDispatch.TryHandleAsync(session, frame));
        Assert.Equal(expected, Assert.Single(packets));
        Assert.Equal(0, session.State.PendingMovementMapId);
    }
}
#endif
