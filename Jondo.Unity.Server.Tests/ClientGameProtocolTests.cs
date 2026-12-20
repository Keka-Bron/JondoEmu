using System.Net;
using System.Net.Sockets;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ClientGameProtocolTests
{
    private static readonly GameCodec Codec = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Concurrent_bot_and_headless_readers_keep_their_own_map_context_and_sequence_ids()
    {
        await Task.WhenAll(Enumerable.Range(1, 24).Select(Exercise));

        static async Task Exercise(int number)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            using var peer = await listener.AcceptTcpClientAsync().WaitAsync(Timeout);
            await connecting.WaitAsync(Timeout);
            var stream = peer.GetStream();
            var bot = new SimulatedPlayer(number, 91900000 + number)
            {
                IsPlayerbotManaged = number % 4 == 1, IsLobbyBot = number % 4 == 2,
            };
            var reader = number % 4 == 3
                ? new HeadlessClient(number, 91900000 + number, "test", "", false).ReadAsync(client.GetStream())
                : bot.ReadAsync(client.GetStream(), CancellationToken.None);
            Task Send(GameEvent message) => Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, Codec.Encode(new(message)));
            async Task Expect(GameRequest request)
            {
                var packet = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(stream).WaitAsync(Timeout);
                Assert.Equal(new GameFrame(request, -1), Codec.Decode(packet));
            }
            try
            {
                int map = 42000 + number;
                bool fight = number % 3 == 0;
                await Send(new ContextCreationEvent(fight ? GameContext.Fight : GameContext.RolePlay));
                await Send(new CharacterExperienceGainEvent(0));
                await Send(new QuestStepValidatedEvent(101, 2));
                await Send(new MapCurrentEvent(map));
                await Send(new SequenceEndEvent(number, -number));
                if (fight) await Expect(new FightPingsRequest());
                await Expect(new ContextReadyRequest(map));
                if (!fight) await Expect(new MapInformationRequest(map));
                await Expect(new GameActionAcknowledgementRequest(true, number));
                Assert.Equal(bot.IsPlayerbotManaged ? 1 : 0, bot.QuestProgressCount);
            }
            finally
            {
                peer.Close();
                await reader.WaitAsync(Timeout);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Headless_reader_responds_in_order_and_keeps_diagnostics_independent(bool autoReady)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        var connecting = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var peer = await listener.AcceptTcpClientAsync().WaitAsync(Timeout);
        await connecting.WaitAsync(Timeout);
        var stream = peer.GetStream();
        var headless = new HeadlessClient(1, 91_800_001, "test", "", autoReady);
        var reader = headless.ReadAsync(client.GetStream());
        Task Write(byte[] bytes) => Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, bytes);
        Task Send(GameEvent message) => Write(Codec.Encode(new(message)));
        async Task Expect(GameRequest request)
        {
            var packet = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(stream).WaitAsync(Timeout);
            Assert.Equal(new GameFrame(request, -1), Codec.Decode(packet));
        }

        try
        {
            await Write([0xff]); // A malformed frame must not stop the reader.
            await Send(new ContextCreationEvent(GameContext.RolePlay));
            await Send(new MapCurrentEvent(42001));
            await Expect(new ContextReadyRequest(42001));
            await Expect(new MapInformationRequest(42001));
            await Send(new ContextCreationEvent(GameContext.Fight));
            await Send(new MapCurrentEvent(42002));
            await Expect(new FightPingsRequest());
            await Expect(new ContextReadyRequest(42002));
            await Send(new FightIsTurnReadyEvent());
            await Expect(new FightTurnReadyRequest(true));
            await Send(new SequenceEndEvent(781, 91_800_001));
            await Expect(new GameActionAcknowledgementRequest(true, 781));
            await Send(new FightStartingEvent(false, FightType.Challenge, [], 42, 91_800_001));
            if (autoReady) await Expect(new FightReadyRequest(true));
            else await Task.Delay(650);
            var raw = Codec.Encode(new(new QueueStatusEvent(5, 6)));
            await Write(raw);
            await Send(new SequenceEndEvent(0, 0));
            await Expect(new GameActionAcknowledgementRequest(true, 0));
            var capture = headless.FramesSince(7);
            Assert.Equal(new long[] { 8, 9 }, capture.Select(f => f.Id));
            var queue = Codec.ReadEnvelope(raw);
            Assert.Equal(queue.Alias, capture[0].Op);
            Assert.Equal(queue.Content.Value.ToByteArray(), capture[0].Payload);

            await headless.SendRawAsync("test-only", [8, 99]);
            var injection = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(stream).WaitAsync(Timeout);
            Assert.Equal(new byte[] { 8, 99 }, ConnectionProtocol.ReadPayload(injection, "test-only"));
        }
        finally
        {
            peer.Close();
            await reader.WaitAsync(Timeout);
        }
        Assert.False(headless.Connected);
    }

    [Fact]
    public async Task Selection_errors_and_disconnect_release_waiters_without_a_character()
    {
        var game = new ClientGameProtocol(_ => throw new InvalidOperationException("Unexpected send"));
        var error = ClientGameProtocol.Read(Codec.Encode(new(new CharacterSelectionEventCaseError(new()))));
        await game.HandleAsync(Assert.IsType<CharacterSelectionEventCaseError>(error));
        Assert.Equal(0, await game.Selected.WaitAsync(Timeout));
        game.Close();
        Assert.Empty(await game.Characters.WaitAsync(Timeout));
    }

    [Fact]
    public void Chat_and_fight_end_use_their_own_events_not_queue_or_experience_notifications()
    {
        GamePayload? Read(GameEvent message) => ClientGameProtocol.Read(Codec.Encode(new(message)));
        Assert.Null(Read(new QueueStatusEvent(1, 2)));
        Assert.Null(Read(new CharacterExperienceGainEvent(0)));
        Assert.Null(Read(new CharacterExperienceGainEvent(457)));
        Assert.IsType<FightEndEvent>(Read(new FightEndEvent(null, [], [], 500, 0, null, -1)));
        const long sender = 8_000_123_456;
        var chat = Assert.IsType<ChatChannelMessageEvent>(Read(new ChatChannelMessageEvent(null, "", "", "Human",
            sender, sender + 1, "Hola Alyria!", ChatChannel.General, false)));
        Assert.Equal(sender, chat.SenderCharacterId);
        Assert.True(SimulatedPlayer.IsGreeting(chat.Content, "alyria"));
        Assert.False(SimulatedPlayer.IsGreeting(chat.Content, "Jondobot-Aa"));
        Assert.False(SimulatedPlayer.IsGreeting("Alyria", "Alyria"));
    }

    [Fact]
    public async Task Login_requests_are_consumed_by_the_typed_path_and_never_reach_the_unhandled_raw_log()
    {
        // krv (the launcher token), lrd (the shop key), kpb and koc (two Options toggles) come on
        // every login. The raw fallback is where the "UNHANDLED CLIENT PACKET" dump is printed.
        var session = new GameSession(Codec, _ => throw new InvalidOperationException("Unexpected delivery"));
        GameRequest[] requests = [new TokenValidationRequest("token"), new BakApiTokenRequest(),
            new ContactWarnOnAchievementCompleteSetRequest(true), new ContactWarnOnPermanentDeathSetRequest(false)];
        foreach (var request in requests)
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session,
                Codec.Encode(new(request, -1)), new GameEntryService(session, new GameEntryBackend()),
                () => throw new InvalidOperationException($"Unexpected raw fallback for {request.GetType().Name}")));
    }

    [Fact]
    public async Task Guild_requests_are_consumed_even_before_selection()
    {
        var session = new GameSession(Codec, _ => throw new InvalidOperationException("Unexpected delivery"));
        session.BindAccount(91900001, 1);
        GameRequest[] requests = [new GuildJoinAutomaticallyRequest(7), new GuildInvitationAnswerRequest(false),
            new GuildCreationValidRequest(null, ""), new GuildRecruitmentUpdateRequest(null),
            new GuildActivityTierSelectRequest(1, new([], [])), new GuildContributionRequest(0)];
        foreach (var request in requests)
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session,
                Codec.Encode(new(request, -1)), new GameEntryService(session, new GameEntryBackend()),
                () => throw new InvalidOperationException("Unexpected raw fallback")));
    }
}
