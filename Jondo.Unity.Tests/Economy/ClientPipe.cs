using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// A session with a real socket behind it, and the client's end to read what the server sends
    /// -- the way BankVisitTests walks the bank capture -- for the storage and house tests.
    /// </summary>
    internal sealed class ClientPipe : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly TcpClient _client;
        private readonly TcpClient _server;

        public GameSession Session { get; }
        public NetworkStream ToClient { get; }
        public NetworkStream FromServer { get; }

        private ClientPipe(TcpListener listener, TcpClient client, TcpClient server, IGameCodec? codec)
        {
            _listener = listener;
            _client = client;
            _server = server;
            ToClient = server.GetStream();
            FromServer = client.GetStream();
            Session = codec == null ? new GameSession(ToClient) : new GameSession(ToClient, codec);
        }

        public static async Task<ClientPipe> OpenAsync(long accountId, long characterId, long mapId, string name = "", IGameCodec? codec = null,
                                                       bool enterWorld = true, int serverId = 1)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            var server = await listener.AcceptTcpClientAsync();

            var pipe = new ClientPipe(listener, client, server, codec);
            pipe.Session.BindAccount(accountId, serverId);
            pipe.Session.State.CharacterId = characterId;
            pipe.Session.State.CharacterName = name;
            pipe.Session.State.MapId = mapId;
            if (enterWorld) pipe.Session.EnterWorld();
            Assert.True(SessionRegistry.Register(pipe.Session));
            return pipe;
        }

        /// <summary>The next frame, which has to be that opcode: its payload.</summary>
        public async Task<byte[]> Next(string opcode)
        {
            var (got, payload) = await NextAny();
            Assert.True(got == opcode, $"{opcode} was expected and {got} came");
            return payload;
        }

        private static readonly Jondo.Unity.Protocol.Game.Wire.GameCodec GameCodec = new();

        public async Task<T> NextEvent<T>() where T : GameEvent
        {
            var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            var frame = GameCodec.Decode(bytes);
            Assert.Null(frame.Uid);
            return Assert.IsType<T>(frame.Content);
        }

        /// <summary>The next event of that kind, whatever comes before it.</summary>
        public async Task<T> Until<T>() where T : GameEvent
        {
            while (true)
            {
                var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(FromServer).WaitAsync(TimeSpan.FromSeconds(10));
                if (GameCodec.Decode(bytes).Content is T wanted) return wanted;
            }
        }

        public async Task<T> NextResponse<T>(int uid) where T : GameResponse
        {
            var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            var frame = GameCodec.Decode(bytes);
            Assert.Equal(uid, frame.Uid);
            return Assert.IsType<T>(frame.Content);
        }

        public async Task DispatchAsync(GameRequest request, GameEntryService? entry = null, int uid = 0)
            => Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(Session,
                GameCodec.Encode(new(request, uid)), entry ?? new GameEntryService(Session, new GameEntryBackend()),
                () => throw new InvalidOperationException("Unexpected legacy dispatch")));

        /// <summary>The answer to a laid object, in the protocols whose client waits for one.</summary>
        public Task TheMoveIsAnsweredAsync(int uid = 0)
            => Jondo.Unity.Protocol.Game.Wire.GameBindings.Carries(new ExchangeObjectMoveResponse(true))
                ? NextResponse<ExchangeObjectMoveResponse>(uid) : Task.CompletedTask;

        /// <summary>The next frame, whatever it is: its opcode and payload.</summary>
        public async Task<(string Opcode, byte[] Payload)> NextAny()
        {
            var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(FromServer);
            var first = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.True(first == read, "nothing arrived");

            byte[] frame = await read;
            Assert.NotNull(frame);
            string opcode = ConnectionProtocol.ReadOpcode(frame) ?? "";
            return (opcode, ConnectionProtocol.ReadPayload(frame, opcode) ?? Array.Empty<byte>());
        }

        /// <summary>The opcodes of the next <paramref name="count"/> frames.</summary>
        public async Task<List<(string Opcode, byte[] Payload)>> Take(int count)
        {
            var frames = new List<(string, byte[])>();
            for (int i = 0; i < count; i++) frames.Add(await NextAny());
            return frames;
        }

        /// <summary>Nothing more has arrived within a short while.</summary>
        public async Task Quiet()
        {
            var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(FromServer);
            var first = await Task.WhenAny(read, Task.Delay(TimeSpan.FromMilliseconds(300)));
            Assert.False(first == read, "a frame arrived where nothing was expected");
        }

        public ValueTask DisposeAsync()
        {
            SessionRegistry.Unregister(Session);
            _client.Dispose();
            _server.Dispose();
            _listener.Stop();
            return ValueTask.CompletedTask;
        }
    }
}
