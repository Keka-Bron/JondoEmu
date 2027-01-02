using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Sessions;

// These tests own the process-wide listener and temporarily capture Console.Out.
[CollectionDefinition("game-node-listener", DisableParallelization = true)]
public sealed class GameNodeListenerCollection;

[Collection("game-node-listener")]
public sealed class GameNodeDispatchTests
{
    private static readonly GameCodec Wire = new();
    // The calendar week is the remaining legacy request with an observable reply.
    private static byte[] LegacyRequest() => Request("mdm", []);

    [Theory]
    [InlineData("handled")]
    [InlineData("unhandled")]
    [InlineData("decode-failure")]
    public async Task Raw_routing_only_runs_without_a_typed_handler(string scenario)
    {
        var codec = new AliasCodec(scenario == "decode-failure",
            scenario == "unhandled" ? new UnhandledRequest() : new PingRequest(false));
        await using var pipe = await Pipe.OpenAsync(codec);
        // Both routes can reply to this alias. Typed handling must claim it first.
        pipe.Start(LegacyRequest());
        if (scenario == "handled")
            Assert.Equal(new PongEvent(false), Assert.IsType<PongEvent>(Wire.Decode(await pipe.Next()).Content));
        // With a newer client's dictionary, a request that has a typed shape and does not fit it is written down as
        // rejected and goes no further; one without a typed shape is still the raw handlers' business.
        else if (scenario == "unhandled" || !RawMessages.Available || GameBindings.StableName(Wire.ReadEnvelope(LegacyRequest()).Alias) is null)
            Assert.Equal(ConnectionProtocol.UriPrefix + Letters("mdq"), Wire.ReadEnvelope(await pipe.Next()).Content.TypeUrl);
        await pipe.Finish();
        Assert.Equal(1, codec.Decodes);
        Assert.Equal(scenario == "handled" ? 1 : 0, codec.Encodes);
        Assert.False(pipe.ClientStream.DataAvailable);
    }

    [Theory]
    [InlineData("movement")]
    [InlineData("cancel")]
    [InlineData("confirm")]
    [InlineData("map-change")]
    [InlineData("upgrade")]
    [InlineData("reset")]
    [InlineData("weekly-reset")]
    public async Task Refused_typed_requests_skip_raw_routing_and_allow_the_next_packet(string kind)
    {
        GameRequest request = kind switch
        {
            "movement" => new MapMovementRequest(42, [1, 2], false),
            "cancel" => new MapMovementCancelRequest(1),
            "confirm" => new MapMovementConfirmRequest(),
            "map-change" => new MapChangeRequest(43, false),
            "upgrade" => new CharacterCharacteristicUpgradeRequest(0, 0, 1, 0, 0, 0),
            "reset" => new ResetCharacterCharacteristicsRequest(),
            _ => new GuildWeeklyResetDateRequest(),
        };
        var codec = new AliasCodec(request: request);
        await using var pipe = await Pipe.OpenAsync(codec); // Authenticated, but no selected character.
        pipe.Start(LegacyRequest());
        await pipe.Send(Request("dispatch-barrier", []));
        Assert.IsType<PongEvent>(Wire.Decode(await pipe.Next()).Content);
        await pipe.Finish();
        Assert.Equal(2, codec.Decodes);
        Assert.Equal(1, codec.Encodes);
        Assert.False(pipe.ClientStream.DataAvailable);
    }

    [Fact]
    public async Task Typed_close_skips_raw_routing()
    {
        // Re-identification closes the authenticated session before the legacy alias can reply.
        var codec = new AliasCodec(request: new IdentificationRequest("unused", "en"));
        await using var pipe = await Pipe.OpenAsync(codec);
        pipe.Start(LegacyRequest());
        await pipe.Finish();
        Assert.Equal(1, codec.Decodes);
        Assert.Equal(0, codec.Encodes);
        Assert.False(pipe.ClientStream.DataAvailable);
    }

    [Fact]
    public async Task Average_prices_request_reaches_the_live_sender_and_encodes_its_event_through_the_session_codec()
    {
        var codec = new CountingCodec();
        await using var pipe = await Pipe.OpenAsync(codec);
        pipe.Start(Wire.Encode(new(new ObjectAveragePricesRequest(), -73)));

        var reply = Wire.Decode(await pipe.Next());
        Assert.IsType<ObjectAveragePricesEvent>(reply.Content);
        Assert.Null(reply.Uid);
        await pipe.Finish();

        Assert.Equal(1, codec.Decodes);
        Assert.Equal(1, codec.Encodes);
        Assert.False(pipe.ClientStream.DataAvailable);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, -71)]
    public async Task Community_selection_sends_a_uidless_event_on_the_live_connection(int community, int uid)
    {
        var codec = new CountingCodec();
        await using var pipe = await Pipe.OpenAsync(codec);
        pipe.Start(Wire.Encode(new(new ChatCommunitySelectionRequest(community), uid)));

        var reply = Wire.Decode(await pipe.Next());
        Assert.IsType<CommunityChannelEvent>(reply.Content);
        Assert.Null(reply.Uid);
        await pipe.Finish();

        Assert.Equal(1, codec.Decodes);
        Assert.Equal(1, codec.Encodes);
        Assert.False(pipe.ClientStream.DataAvailable);
    }

    [Fact]
    public async Task Character_management_and_relogin_dispatch_typed_uidless_events()
    {
        var codec = new CountingCodec();
        await using var pipe = await Pipe.OpenAsync(codec);
        pipe.Start(Wire.Encode(new(new CharacterNameSuggestionRequest(), -7)));
        Assert.False(string.IsNullOrWhiteSpace((await ReadEvent<CharacterNameSuggestionEvent>()).Suggestion));

        // Creation without the nested remodel block must still reach the handler.
        await pipe.Send(Wire.Encode(new(new CharacterCreationRequest(new("", 0, [-1], null, 0, Gender.Male, 1)), 0)));
        Assert.Equal(CharacterCreationResult.CreateErrorNoReason, (await ReadEvent<CharacterCreationResultEvent>()).Result);

        await pipe.Send(Wire.Encode(new(new PrepareCharacterDeletionRequest(0), -8)));
        await pipe.Send(Wire.Encode(new(new CharacterDeletionRequest(0, ""), -9)));
        await pipe.Send(Wire.Encode(new(new CharacterDeletionCompletedRequest(), int.MinValue)));
        Assert.Equal(CharacterCreationResult.CreateOk, (await ReadEvent<CanCharacterBeCreatedResultEvent>()).Result);

        await pipe.Send(Wire.Encode(new(new ReloginRequest(), -10)));
        var relogin = await ReadEvent<ReloginTokenEvent>();
        Assert.True(relogin.ValidToken);
        Assert.Equal(pipe.Session.AccountId, ClientLaunchRegistry.ResolveToken(relogin.Token));
        await pipe.Finish();
        Assert.Equal(6, codec.Decodes);
        Assert.Equal(4, codec.Encodes);
        Assert.False(pipe.ClientStream.DataAvailable);

        async Task<T> ReadEvent<T>() where T : GameEvent
        {
            var frame = Wire.Decode(await pipe.Next());
            Assert.Null(frame.Uid);
            return Assert.IsType<T>(frame.Content);
        }
    }

    [Fact]
    public async Task Modded_client_flag_is_handled_before_character_selection_without_a_reply()
    {
        var codec = new CountingCodec();
        await using var pipe = await Pipe.OpenAsync(codec);
        var flag = Wire.Encode(new(new ModdedClientFlagRequest(), -1));
        var alias = Wire.ReadEnvelope(flag).Alias;
        long before = Recorded(alias);
        pipe.Start(flag);
        await pipe.Send(Wire.Encode(new(new PingRequest(false), -1)));
        Assert.IsType<PongEvent>(Wire.Decode(await pipe.Next()).Content);
        await pipe.Finish();
        Assert.Equal(1, codec.Encodes); // Only the pong.
        Assert.Equal(before, Recorded(alias));
        Assert.True(pipe.Session.IsAuthenticated);
        Assert.False(pipe.Session.HasCharacter);
    }

    [Fact]
    public async Task Only_requests_without_typed_handlers_reach_raw_diagnostics_on_each_packet()
    {
        var codec = new CountingCodec();
        await using var pipe = await Pipe.OpenAsync(codec);
        byte[] ping = Wire.Encode(new(new PingRequest(false), 1));
        // The native shop key refresh is now typed and must bypass raw diagnostics.
        byte[] refresh = Wire.Encode(new(new BakApiTokenRequest(), 2));
        string pingAlias = Wire.ReadEnvelope(ping).Alias;
        string refreshAlias = Wire.ReadEnvelope(refresh).Alias;
        long pingBefore = Recorded(pingAlias), refreshBefore = Recorded(refreshAlias);
        var original = Console.Out;
        using var capture = new StringWriter();
        try
        {
            Console.SetOut(capture);
            pipe.Start(ping);
            Assert.IsType<PongEvent>(Wire.Decode(await pipe.Next()).Content);
            await pipe.Send(refresh);
            var key = Wire.Decode(await pipe.Next());
            Assert.Null(key.Uid);
            Assert.Equal("", Assert.IsType<BakApiKeyEvent>(key.Content).Token);
            await pipe.Send(Frame(pingAlias, [0x08, 0x80])); // Invalid mapped payload still falls through.
            await pipe.Send(Request("unmapped-proxy-test", []));
            await pipe.Send(ping); // A barrier after the unhandled packets.
            Assert.IsType<PongEvent>(Wire.Decode(await pipe.Next()).Content);
            await pipe.Finish();
        }
        finally { Console.SetOut(original); }

        // Missing mappings fall back silently; the malformed mapped Ping still gets its decode diagnostic.
        string[] decodeDiagnostics = capture.ToString().Split('\n')
            .Where(line => line.Contains("[Game Node] Typed request decode unavailable:", StringComparison.Ordinal)).ToArray();
        Assert.Single(decodeDiagnostics);
        if (RawMessages.Available)
        {
            string[] rejected = capture.ToString().Split('\n')
                .Where(line => line.Contains("[Game Node] Rejected request:", StringComparison.Ordinal)).ToArray();
            Assert.Equal(2, rejected.Length);
            Assert.Single(rejected, line => line.Contains($"alias={pingAlias} ", StringComparison.Ordinal));
            Assert.Single(rejected, line => line.Contains("alias=unmapped-proxy-test ", StringComparison.Ordinal)
                && line.Contains("reason=missing_mapping", StringComparison.Ordinal));
            Assert.DoesNotContain("UNHANDLED CLIENT PACKET DETECTED:", capture.ToString(), StringComparison.Ordinal);
            Assert.Equal((pingBefore, refreshBefore), (Recorded(pingAlias), Recorded(refreshAlias)));
            Assert.Equal((5, 3), (codec.Decodes, codec.Encodes));
            Assert.False(pipe.ClientStream.DataAvailable);
            return;
        }
        Assert.DoesNotContain("Unknown mapped payload", capture.ToString(), StringComparison.Ordinal);
        string[] warnings = capture.ToString().Split('\n')
            .Where(line => line.Contains("UNHANDLED CLIENT PACKET DETECTED:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.DoesNotContain(warnings, line => line.Contains(ConnectionProtocol.UriPrefix + refreshAlias, StringComparison.Ordinal));
        Assert.Single(warnings, line => line.Contains(ConnectionProtocol.UriPrefix + pingAlias, StringComparison.Ordinal));
        Assert.Single(warnings, line => line.Contains(ConnectionProtocol.UriPrefix + "unmapped-proxy-test", StringComparison.Ordinal));
        Assert.Equal(pingBefore + 1, Recorded(pingAlias)); // Only the malformed Ping, not either handled Ping.
        Assert.Equal(refreshBefore, Recorded(refreshAlias));
        Assert.Equal(5, codec.Decodes);
        Assert.Equal(3, codec.Encodes);
        Assert.False(pipe.ClientStream.DataAvailable);
    }

    /// <summary>
    /// The login's kpb and koc and the Calendar window's mdm reach their handlers: the two
    /// options are kept on the account with nothing sent back, the week is answered with an mdq on
    /// root 3 under the request's id, and none of the three is reported unhandled any more.
    /// </summary>
    [Fact]
    public async Task Contact_warnings_and_the_calendar_week_reach_their_raw_handlers()
    {
        const long account = 9_100_870_101;
        var codec = new CountingCodec();
        await using var pipe = await Pipe.OpenAsync(codec);
        long kpb = Recorded(Letters("kpb")), koc = Recorded(Letters("koc")), mdm = Recorded(Letters("mdm"));
        try
        {
            pipe.Start(Request("kpb", [0x08, 0x01]));
            await pipe.Send(Request("koc", [0x10, 0x01]));
            await pipe.Send(Request("mdm", Pb.New().Str(1, "2026-12-14T00:00:00Z").Str(2, "2026-12-20T23:59:59Z").Build()));
            var answer = Wire.ReadEnvelope(await pipe.Next());
            Assert.Equal(ConnectionProtocol.UriPrefix + Letters("mdq"), answer.Content.TypeUrl);
            Assert.Equal(GameMessageKind.Response, answer.Kind);
            Assert.Equal(7, answer.Uid);
            await pipe.Finish();
            Assert.True(Jondo.Unity.Server.Managers.Contacts.WarnsOnAchievement(account));
            Assert.True(Jondo.Unity.Server.Managers.Contacts.WarnsOnPermanentDeath(account));
            Assert.Equal((kpb, koc, mdm), (Recorded(Letters("kpb")), Recorded(Letters("koc")), Recorded(Letters("mdm"))));
            Assert.False(pipe.ClientStream.DataAvailable);
        }
        finally
        {
            Jondo.Unity.Server.Managers.Contacts.SetWarnsOnAchievement(account, false);
            Jondo.Unity.Server.Managers.Contacts.SetWarnsOnPermanentDeath(account, false);
        }
    }

    private static long Recorded(string alias) => UnknownPackets.Top(1000)
        .Where(row => row.Opcode == alias && row.Kind == UnknownPackets.Kind.Unhandled).Sum(row => row.Occurrences);

    /// <summary>A request by its 3.6.10.10 letters, in the letters, fields and envelope of the client this build speaks to.</summary>
    private static byte[] Request(string alias, byte[] body)
        => (RawMessages.Available ? RawMessages.Ask(alias, body, 7) : null) ?? Frame(alias, body);

    /// <summary>The same letters as they come, for what no dictionary has.</summary>
    private static byte[] Frame(string alias, byte[] body)
    {
        var any = Pb.New().Str(1, ConnectionProtocol.UriPrefix + alias).Bytes(2, body);
        return Pb.New().Msg(2, RawMessages.Available ? Pb.New().Var(1, 7).Msg(2, any) : Pb.New().Msg(1, any).Var(2, 7)).Build();
    }

    private static string Letters(string old) => RawMessages.Available ? Wire.ReadEnvelope(RawMessages.Event(old, [])!).Alias : old;

    // Keep this scenario independent of newly implemented production request handlers.
    private sealed record UnhandledRequest : GameRequest;

    private class CountingCodec : IGameCodec
    {
        internal int Decodes, Encodes;
        public virtual GameFrame Decode(ReadOnlySpan<byte> payload) { Decodes++; return Wire.Decode(payload); }
        public byte[] Encode(GameFrame frame) { Encodes++; return Wire.Encode(frame); }
    }

    private sealed class AliasCodec(bool failDecode = false, GameRequest? request = null) : CountingCodec
    {
        public override GameFrame Decode(ReadOnlySpan<byte> payload)
        {
            Decodes++;
            if (failDecode) throw new GameConversionException("Unsupported injected mapping");
            var envelope = Wire.ReadEnvelope(payload);
            return new(envelope.Alias == "dispatch-barrier" ? new PingRequest(false) : request ?? new PingRequest(false),
                envelope.Uid);
        }
    }

    private sealed class Pipe(TcpListener listener, TcpClient client, TcpClient server, IGameCodec codec) : IAsyncDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
        private Task loop = Task.CompletedTask;
        internal NetworkStream ClientStream { get; } = client.GetStream();
        internal GameSession Session { get; } = new(server.GetStream(), codec);

        internal static async Task<Pipe> OpenAsync(IGameCodec codec)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port).WaitAsync(Timeout);
                var server = await listener.AcceptTcpClientAsync().WaitAsync(Timeout);
                var pipe = new Pipe(listener, client, server, codec);
                pipe.Session.BindAccount(9_100_870_101, 1);
                return pipe;
            }
            catch { client.Dispose(); listener.Stop(); throw; }
        }

        internal void Start(byte[] first)
        {
            GameNodeProxy.Start(0);
            loop = GameNodeProxy.HandleGameNodeSessionAsync(Session, server.GetStream(), first, "");
        }
        internal Task<byte[]> Next() => Jondo.Protocol.NetworkMessage.ReadFrameAsync(ClientStream).WaitAsync(Timeout);
        internal Task Send(byte[] packet) => Jondo.Protocol.NetworkMessage.WriteFrameAsync(ClientStream, packet).WaitAsync(Timeout);
        internal async Task Finish()
        {
            client.Client.Shutdown(SocketShutdown.Send);
            await loop.WaitAsync(Timeout);
        }
        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            try { await loop.WaitAsync(Timeout); }
            finally { GameNodeProxy.Stop(); server.Dispose(); listener.Stop(); }
        }
    }
}
