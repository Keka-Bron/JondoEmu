using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class SocialDeliveryTests
{
    private static readonly GameCodec Wire = new();

    private static async Task Dispatch(GameSession owner, GameRequest request)
        => Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(owner,
            Wire.Encode(new(request, -1)), new(owner, new GameEntryBackend()),
            () => throw new InvalidOperationException($"{request.GetType().Name} reached legacy dispatch")));

    [Fact]
    public async Task All_social_requests_are_claimed_before_authentication_without_sending()
    {
        var owner = new GameSession(Wire, _ => throw new InvalidOperationException("Unexpected send"));
        GameRequest[] requests = [new BlockListRequest(), new FriendAddRequest(null), new FriendDeleteRequest(4),
            new BlockRequest(null), new UnBlockRequest(4), new IgnoreRequest(null), new UnIgnoreRequest(4),
            new FriendSetWarnOnConnectionRequest(true), new WhoIsRequest(null, true),
            new ChatPrivateMessageRequest("hello", null, new ChatPrivateMessageRequestCaseNone()),
            new EntityPingRequest(1, 4), new PvpEnableSetRequest(false), new PlayerCardRequest(4),
            new PlayerCardTabRequest(PlayerCardTab.Equipment, 4), new PlayerCardSetJobsRequest([]),
            new PlayerCardSetBackgroundRequest(0), new EmotePlayRequest(1, false), new SmileyRequest(1),
            new SetMoodRequest(0), new ConsoleCommand("help")];
        foreach (var request in requests) await Dispatch(owner, request);
    }

    [Fact]
    public async Task Each_map_listener_encodes_its_own_smiley_but_only_the_actor_encodes_the_mood()
    {
        using var a = new Listener(99_725_101);
        using var b = new Listener(99_725_102);
        using var ambient = SessionContext.Push(b.Session);
        await Dispatch(a.Session, new SmileyRequest(29));
        await Dispatch(a.Session, new SetMoodRequest(0));
        var smiley = new SmileyEvent(null, a.Session.CharacterId, a.Session.AccountId, 29);
        Assert.Equal(new GameFrame(smiley), Assert.Single(b.Encoded));
        Assert.Collection(a.Encoded,
            frame => Assert.Equal(new GameFrame(smiley), frame),
            frame => Assert.Equal(new GameFrame(new SetMoodEvent(SetMoodResult.Ok, 0)), frame));
        Assert.Equal(a.Encoded, a.Delivered);
        Assert.Equal(b.Encoded, b.Delivered);
    }

    [Fact]
    public async Task The_mood_smiley_is_kept_for_the_friends_list_until_cleared()
    {
        using var a = new Listener(99_725_111);
        await Dispatch(a.Session, new SetMoodRequest(17));
        Assert.Equal(17, a.Session.State.MoodSmileyId);
        await Dispatch(a.Session, new SetMoodRequest(-1));
        Assert.Equal(0, a.Session.State.MoodSmileyId);
        Assert.Equal(new GameFrame(new SetMoodEvent(SetMoodResult.Ok, 0)), a.Encoded[^1]);
    }

    private sealed class Listener : IGameCodec, IDisposable
    {
        internal List<GameFrame> Encoded { get; } = [];
        internal List<GameFrame> Delivered { get; } = [];
        internal GameSession Session { get; }
        internal Listener(long id)
        {
            Session = new GameSession(this, packet => { Delivered.Add(Wire.Decode(packet)); return Task.CompletedTask; });
            Session.BindAccount(id, 1);
            Session.State.CharacterId = id + 100;
            Session.State.MapId = 99_725_103;
            Session.EnterWorld();
            Assert.True(SessionRegistry.Register(Session));
        }

        public GameFrame Decode(ReadOnlySpan<byte> packet) => Wire.Decode(packet);
        public byte[] Encode(GameFrame frame)
        {
            Encoded.Add(frame);
            return Wire.Encode(frame);
        }
        public void Dispose() => SessionRegistry.Unregister(Session);
    }
}
