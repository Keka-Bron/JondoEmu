using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Network;

[Collection("MapManager")]
public sealed class KoliseoEnrolTests : IDisposable
{
    private static readonly GameCodec Wire = new();
    private readonly int _seasons = KoliseoLadder.LastSeasonNumber();
    private readonly List<GameSession> _players = [];

    public KoliseoEnrolTests()
    {
        KoliseoQueue.ForgetEverything();
        KoliseoQueue.Describe = (_, _) => new(200, 1000, true);
    }

    public void Dispose()
    {
        foreach (var player in _players)
        {
            if (KoliseoOffers.Of(player.CharacterId) is { } offer) KoliseoOffers.Close(offer);
            SessionRegistry.Unregister(player);
            KoliseoLadder.Erase(player.CharacterId);
        }
        KoliseoLadder.EraseSeasonsAfter(_seasons);
        KoliseoOffers.ForgetEverything();
        KoliseoQueue.ForgetEverything();
    }

    private GameSession Player(out List<GameFrame> received, bool failOnLeave = false, int serverId = 1)
    {
        var frames = received = [];
        var session = new GameSession(Wire, bytes =>
        {
            var frame = Wire.Decode(bytes);
            if (failOnLeave && frame.Content is ArenaRegistrationStatusEvent { Registered: false })
                throw new IOException("Disconnected");
            if (frame.Content is ArenaRegistrationStatusEvent { Registered: true })
            {
                var payload = Wire.ReadEnvelope(bytes).Content.Value;
                var tag = GameCodec.JondoVersion switch { "3.8.1.2" => 2, "3.8.2.5" => 4, _ => 1 };
                Assert.Equal(new byte[] { (byte)(tag << 3), 1 }, payload.ToByteArray());
            }
            frames.Add(frame);
            return Task.CompletedTask;
        });
        long id = 8_950_001_100 + _players.Count;
        session.BindAccount(id, serverId);
        session.State.CharacterId = id;
        session.State.CharacterLevel = 200;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _players.Add(session);
        return session;
    }

#if !JONDO_MODERN_PROTOCOL
    [Fact]
    public async Task Ranked_players_in_two_worlds_of_the_same_host_share_a_match()
    {
        var first = Player(out var a, serverId: 290);
        var second = Player(out var b, serverId: 291);
        await Dispatch(first, new ArenaRegisterRequest(ArenaType.OneVsOne));
        await Dispatch(second, new ArenaRegisterRequest(ArenaType.OneVsOne));
        Assert.IsType<ArenaFightPropositionEvent>(a[1].Content);
        Assert.IsType<ArenaFightPropositionEvent>(b[1].Content);
        var offer = KoliseoOffers.Of(first.CharacterId);
        Assert.NotNull(offer);
        Assert.Same(offer, KoliseoOffers.Of(second.CharacterId));
    }
#endif

    [Theory]
    [InlineData(ArenaType.OneVsOne)]
    [InlineData(ArenaType.TwoVsTwo)]
    [InlineData(ArenaType.ThreeVsThree)]
    public async Task Ranked_registration_starts_at_level_twenty(ArenaType type)
    {
        var player = Player(out var frames);
        player.State.CharacterLevel = 19;
        await Dispatch(player, new ArenaRegisterRequest(type));
        var error = Assert.IsType<TextInformationEvent>(Assert.Single(frames).Content);
        Assert.Equal(326, error.MessageId);
        Assert.Equal("20", Assert.Single(error.Parameters));
        Assert.False(KoliseoQueue.Waits(player.CharacterId));
        player.State.CharacterLevel = 20;
        await Dispatch(player, new ArenaRegisterRequest(type));
        Assert.Contains(frames, f => f.Content is ArenaRegistrationStatusEvent { Registered: true });
    }

    [Theory]
    [InlineData(ArenaType.OneVsOne)]
    [InlineData(ArenaType.TwoVsTwo)]
    public async Task Ineligible_member_blocks_the_whole_party_before_queueing(ArenaType type)
    {
        var leader = Player(out var frames);
        var member = Player(out _);
        var party = Parties.Create(leader.CharacterId);
        try
        {
            Assert.True(Parties.Invite(party, member.CharacterId, leader.CharacterId));
            Assert.True(Parties.Accept(party, member.CharacterId));
            member.State.CharacterName = "Archer";
            member.State.CharacterLevel = 19;
            await Dispatch(leader, new ArenaRegisterRequest(type));
            var error = Assert.IsType<TextInformationEvent>(Assert.Single(frames).Content);
            Assert.Equal(327, error.MessageId);
            Assert.Equal(new[] { "Archer", "20" }, error.Parameters);
            Assert.False(KoliseoQueue.Waits(leader.CharacterId));
            Assert.False(KoliseoQueue.Waits(member.CharacterId));

            frames.Clear();
            member.State.CharacterLevel = 20;
            KoliseoOffers.Ban(member.CharacterId, DateTime.UtcNow.AddMinutes(2));
            await Dispatch(leader, new ArenaRegisterRequest(type));
            Assert.Equal(642, Assert.IsType<TextInformationEvent>(Assert.Single(frames).Content).MessageId);
            Assert.False(KoliseoQueue.Waits(leader.CharacterId));
            Assert.False(KoliseoQueue.Waits(member.CharacterId));
        }
        finally { Parties.Dissolve(party); }
    }

    private static async Task Dispatch(GameSession session, GameRequest request, int uid = -9)
    {
        var result = await GameNodeProxy.DispatchPacketAsync(session, Wire.Encode(new(request, uid)),
            new(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy routing"));
        Assert.Equal(GameEntryResult.Handled, result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public async Task Public_mode_table_and_return_keep_the_signed_request_id(int uid)
    {
        var player = Player(out var frames);
        var guest = new GameSession(Wire, bytes => { frames.Add(Wire.Decode(bytes)); return Task.CompletedTask; });
        await Dispatch(guest, new ArenaStateModeRequest(), uid);
        var table = Assert.Single(frames);
        Assert.Equal(uid, table.Uid);
        var modes = Assert.IsType<ArenaStateModeResponse>(table.Content).Modes;
        Assert.Equal(new[] { ArenaType.OneVsOne, ArenaType.TwoVsTwo, ArenaType.ThreeVsThree, ArenaType.Event },
            modes.Select(m => m.ArenaType));
        Assert.Equal(new[] { 1, 2, 3, 1 }, modes.Select(m => m.Configuration!.TeamSize));
        Assert.All(modes, mode => Assert.True(mode.Enabled));
        Assert.All(modes.Take(3), mode => Assert.True(mode.Configuration!.IsDefault));
        Assert.False(modes[3].Configuration!.IsDefault);
        Assert.EndsWith("Z", modes[3].Configuration!.End);
        frames.Clear();
        KoliseoQueue.Enrol(player.CharacterId, 2);
        await Dispatch(player, new ArenaFightStatisticsAcknowledgementRequest(), uid);
        Assert.False(KoliseoQueue.Waits(player.CharacterId));
        Assert.Collection(frames,
            f => { Assert.IsType<ArenaUpdatePlayerInformationEvent>(f.Content); Assert.Null(f.Uid); },
            f => Assert.Equal(new GameFrame(new ReadyToLeaveArenaResponse(), uid), f),
            f => Assert.Equal(new GameFrame(ArenaMessages.LeftQueue), f));
    }

    [Theory]
    [InlineData(ArenaType.TwoVsTwo, 1)]
    [InlineData(ArenaType.ThreeVsThree, 2)]
    public async Task Party_registers_together_and_leaves_even_if_one_transport_fails(ArenaType type, int index)
    {
        var leader = Player(out var first, failOnLeave: true);
        var member = Player(out var second);
        var party = Parties.Create(leader.CharacterId);
        try
        {
            Assert.True(Parties.Invite(party, member.CharacterId, leader.CharacterId));
            Assert.True(Parties.Accept(party, member.CharacterId));
            await Dispatch(leader, new ArenaRegisterRequest(type));
            Assert.Equal(2, KoliseoQueue.CountIn(index));
            Assert.Equal(new GameFrame(ArenaMessages.Searching), Assert.Single(first));
            Assert.Empty(second);
            await Dispatch(member, new ArenaUnregisterRequest());
            Assert.Equal(0, KoliseoQueue.CountIn(index));
            Assert.Equal(new GameFrame(ArenaMessages.LeftQueue), Assert.Single(second));
        }
        finally { Parties.Dissolve(party); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Default_mode_matches_and_refusal_or_timeout_only_penalizes_the_non_accepting_player(bool timeout)
    {
        var first = Player(out var accepted);
        var second = Player(out var declined);
        await Dispatch(first, new ArenaRegisterRequest(ArenaType.OneVsOne));
        await Dispatch(second, new ArenaRegisterRequest(ArenaType.OneVsOne));
        foreach (var frames in new[] { accepted, declined })
        {
            Assert.Equal(new GameFrame(ArenaMessages.Searching), frames[0]);
            var offer = Assert.IsType<ArenaFightPropositionEvent>(frames[1].Content);
            Assert.Equal(59, offer.Duration);
            Assert.Empty(offer.Allies);
            Assert.Null(frames[1].Uid);
            frames.Clear();
        }
        var match = KoliseoOffers.Of(second.CharacterId)!;
        await Dispatch(first, new ArenaFightAnswerRequest(true), 0);
        if (timeout) await KoliseoHandler.OnDeadlineAsync(match);
        else await Dispatch(second, new ArenaFightAnswerRequest(false), -25);
        await KoliseoHandler.OnDeadlineAsync(match); // A late timer must not repeat cancellation.
        Assert.Equal(new GameFrame(new ArenaFightAnswerResponse(true), 0), accepted[0]);
        if (!timeout) Assert.Equal(new GameFrame(new ArenaFightAnswerResponse(false), -25), declined[0]);
        var warning = Assert.IsType<TextInformationEvent>(declined[timeout ? 0 : 1].Content);
        Assert.Equal(TextInformationType.TextInformationError, warning.MessageType);
        Assert.Equal(503, warning.MessageId);
        Assert.Equal(new DateTimeOffset(KoliseoOffers.BannedUntil(second.CharacterId)!.Value).ToUnixTimeSeconds().ToString(),
            Assert.Single(warning.Parameters));
        Assert.Equal(3, accepted.Count);
        Assert.Equal(timeout ? 3 : 4, declined.Count);
        foreach (var frames in new[] { accepted, declined })
            Assert.Equal(new GameFrame(new ArenaFighterStatusEvent(0, 0, false)), frames[^2]);
        Assert.Equal(new GameFrame(ArenaMessages.Searching), accepted[^1]);
        Assert.Equal(new GameFrame(ArenaMessages.LeftQueue), declined[^1]);
        Assert.True(KoliseoQueue.Waits(first.CharacterId));
        Assert.False(KoliseoQueue.Waits(second.CharacterId));
        await Dispatch(second, new ArenaRegisterRequest(ArenaType.OneVsOne));
        var penalty = Assert.IsType<TextInformationEvent>(declined[^1].Content);
        Assert.Equal(642, penalty.MessageId);
        Assert.Equal(KoliseoOffers.Castigo.ToString(), Assert.Single(penalty.Parameters));
    }

    [Fact]
    public async Task Event_mode_withdrawal_cancels_the_bot_offer_without_a_penalty()
    {
        var player = Player(out var frames);
        await Dispatch(player, new ArenaRegisterRequest(ArenaType.Event));
        var bot = Assert.Single(KoliseoOffers.Of(player.CharacterId)!.Red);
        await Dispatch(player, new ArenaUnregisterRequest());
        Assert.Null(KoliseoOffers.Of(player.CharacterId));
        Assert.Null(KoliseoBots.Of(bot));
        Assert.Null(KoliseoOffers.BannedUntil(player.CharacterId));
        Assert.Collection(frames,
            f => Assert.Equal(ArenaMessages.Searching, f.Content),
            f => Assert.IsType<ArenaFightPropositionEvent>(f.Content),
            f => Assert.Equal(new ArenaFighterStatusEvent(0, 0, false), f.Content),
            f => Assert.Equal(ArenaMessages.LeftQueue, f.Content));
        Assert.All(frames, f => Assert.Null(f.Uid));
    }
}
