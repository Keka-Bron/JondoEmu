using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ArenaDispatchTests
{
    private static readonly GameCodec Wire = new();

    private static async Task Dispatch(GameSession session, GameRequest request, int uid = 0)
    {
        var result = await GameNodeProxy.DispatchPacketAsync(session, Wire.Encode(new(request, uid)),
            new(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy routing"));
        Assert.Equal(GameEntryResult.Handled, result);
    }

    [Fact]
    public async Task Before_entry_all_character_requests_are_consumed_without_gameplay()
    {
        var session = new GameSession(Wire, _ => throw new InvalidOperationException("Unexpected delivery"));
        session.BindAccount(99_801_000, 1);
        session.State.CharacterId = session.AccountId;
        GameRequest[] requests = [new ArenaRegisterRequest(ArenaType.OneVsOne), new ArenaUnregisterRequest(),
            new ArenaFightAnswerRequest(false), new ArenaFightStatisticsAcknowledgementRequest(),
            new PlayerFightRequest(1, true, 314), new PlayerFightFriendlyAnswerRequest(1, true)];
        foreach (var request in requests) await Dispatch(session, request);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_target_can_answer_once_and_both_players_receive_only_the_pending_id(bool accept)
    {
        using var source = new Player(99_801_001);
        using var target = new Player(99_801_002);
        using var bystander = new Player(99_801_003);
        using var unrelated = SessionContext.Push(bystander.Session);
        var request = new PlayerFightRequest(target.Id, true, 140);
        await Dispatch(source.Session, new PlayerFightRequest(source.Id, true, 140));
        await Dispatch(source.Session, new PlayerFightRequest(99_801_004, true, 140));
        target.Session.State.MapId++;
        await Dispatch(source.Session, request);
        target.Session.State.MapId--;
        await Dispatch(source.Session, request);
        await Dispatch(source.Session, request); // Already busy.
        var offer = Assert.IsType<PlayerFightFriendlyRequestedEvent>(source.SingleEvent());
        Assert.Equal((source.Id, target.Id), (offer.SourceId, offer.TargetId));
        Assert.Equal(offer, target.SingleEvent());
        var answer = new PlayerFightFriendlyAnswerRequest(offer.FightId, accept);
        await Dispatch(bystander.Session, answer);
        Assert.True(Duels.Busy(source.Id));
        Assert.Empty(bystander.Packets);
        // Simulate moving away before acceptance: even a yes must recheck the map.
        if (accept) target.Session.State.MapId++;
        await Dispatch(target.Session, answer);
        await Dispatch(target.Session, answer);
        foreach (var player in new[] { source, target })
        {
            Assert.False(Duels.Busy(player.Id));
            var raw = Wire.ReadEnvelope(Assert.Single(player.Packets)).Content.Value.Span.ToArray();
            Assert.Equal(new PlayerFightFriendlyAnsweredEvent(offer.FightId), player.SingleEvent());
            var field = Assert.Single(ProtoMessage.Parse(raw).Fields);
            Assert.Equal(GameCodec.JondoVersion == "3.8.1.2" ? 1 : 2, field.FieldNumber);
            Assert.Equal(offer.FightId, field.VarIntValue);
            Assert.False(player.Session.State.IsInFight);
        }
        Assert.Same(bystander.Session, SessionContext.Actual);
        Assert.Empty(bystander.Packets);
    }

    [Fact]
    public async Task The_challenger_can_withdraw_the_offer_but_not_accept_it()
    {
        using var source = new Player(99_801_007);
        using var target = new Player(99_801_008);
        await Dispatch(source.Session, new PlayerFightRequest(target.Id, true, 140));
        var offer = Assert.IsType<PlayerFightFriendlyRequestedEvent>(source.SingleEvent());
        Assert.Equal(offer, target.SingleEvent());

        await Dispatch(source.Session, new PlayerFightFriendlyAnswerRequest(offer.FightId, true));
        Assert.True(Duels.Busy(source.Id));
        Assert.Empty(source.Packets);

        await Dispatch(source.Session, new PlayerFightFriendlyAnswerRequest(offer.FightId, false));
        foreach (var player in new[] { source, target })
        {
            Assert.False(Duels.Busy(player.Id));
            Assert.Equal(new PlayerFightFriendlyAnsweredEvent(offer.FightId), player.SingleEvent());
            Assert.False(player.Session.State.IsInFight);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public async Task Only_the_answering_player_receives_the_correlated_acknowledgement(int uid)
    {
        using var player = new Player(99_801_005);
        using var other = new Player(99_801_006);
        await Dispatch(player.Session, new ArenaFightAnswerRequest(true), uid);
        Assert.Empty(player.Packets);
        var offer = KoliseoOffers.Open(0, 1, [player.Id], [other.Id]);
        try
        {
            await Dispatch(player.Session, new ArenaFightAnswerRequest(true), uid);
            Assert.Equal(new GameFrame(new ArenaFightAnswerResponse(true), uid), Wire.Decode(Assert.Single(player.Packets)));
            Assert.Equal(new[] { other.Id }, KoliseoOffers.WhoDidNotAnswer(offer));
            Assert.Empty(other.Packets);
        }
        finally { KoliseoOffers.Close(offer); }
    }

    [Fact]
    public async Task Leaving_without_a_queue_resets_the_window_without_a_mode_or_uid()
    {
        using var player = new Player(99_801_007);
        await Dispatch(player.Session, new ArenaUnregisterRequest(), -10);
        var payload = Wire.ReadEnvelope(Assert.Single(player.Packets)).Content.Value;
        Assert.Equal(new byte[] { 0x18, 3 }, payload.ToByteArray());
        Assert.Equal(new ArenaRegistrationStatusEvent(false, ArenaRegistrationStep.Unregistered), player.SingleEvent());
    }

    private sealed class Player : IDisposable
    {
        internal List<byte[]> Packets { get; } = [];
        internal GameSession Session { get; }
        internal long Id => Session.CharacterId;

        internal Player(long id)
        {
            Session = new GameSession(Wire, packet => { Packets.Add(packet); return Task.CompletedTask; });
            Session.BindAccount(id, 1);
            Session.State.CharacterId = id;
            Session.State.MapId = 99_801_100;
            Session.EnterWorld();
            Assert.True(SessionRegistry.Register(Session));
        }

        internal GamePayload SingleEvent()
        {
            var frame = Wire.Decode(Assert.Single(Packets));
            Assert.Null(frame.Uid);
            Packets.Clear();
            return frame.Content;
        }

        public void Dispose() => SessionRegistry.Unregister(Session);
    }
}
