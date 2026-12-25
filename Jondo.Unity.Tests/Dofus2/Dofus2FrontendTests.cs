using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// Plays the 2.07 (Flash) client's side of the protocol against the 2.x frontend: login with
/// RSA, server choice, ticket, character creation and selection, entering the start map,
/// walking and map chat. Needs the 2.07 client's map files; without them it checks nothing.
/// </summary>
public sealed class Dofus2FrontendTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The output of a finished test cannot be written to.</summary>
    public void Dispose() => Dofus2Log.WarningSink = null;

    private static readonly SemaphoreSlim Once = new(1, 1);
    private static bool _started;

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    internal static async Task<bool> StartAsync()
    {
        await Once.WaitAsync();
        try
        {
            if (_started) return true;
            var client = Dofus2Maps.FindClient();
            if (client is null) return false;
            Dofus2Settings.AuthPort = FreePort();
            Dofus2Settings.GamePort = FreePort();
            Dofus2Log.Verbose = false;
            Dofus2Frontend.Start(client);
            _started = Dofus2Frontend.Running;
            return _started;
        }
        finally
        {
            Once.Release();
        }
    }

    /// <summary>A minimal 2.x client: frames out, frames in, wait for a given message.</summary>
    internal sealed class Wire : IDisposable
    {
        private readonly TcpClient _tcp = new();
        private NetworkStream _stream = null!;
        private readonly List<byte> _pending = [];
        private readonly Queue<NetworkMessage> _inbox = new();

        public async Task ConnectAsync(int port)
        {
            await _tcp.ConnectAsync(IPAddress.Loopback, port);
            _stream = _tcp.GetStream();
        }

        public Task SendAsync(NetworkMessage message) => _stream.WriteAsync(MessageFraming.Pack(message)).AsTask();

        public async Task<T> ExpectAsync<T>(int seconds = 10) where T : NetworkMessage
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            var buffer = new byte[8192];
            while (true)
            {
                while (_inbox.Count > 0)
                {
                    var next = _inbox.Dequeue();
                    if (next is T wanted) return wanted;
                }
                int read = await _stream.ReadAsync(buffer, cts.Token);
                if (read == 0) throw new IOException($"connection closed while waiting for {typeof(T).Name}");
                _pending.AddRange(buffer.AsSpan(0, read).ToArray());
                var frames = new List<(ushort Id, byte[] Body)>();
                int used = MessageFraming.Unpack(_pending.ToArray(), frames);
                _pending.RemoveRange(0, used);
                foreach (var (id, body) in frames)
                {
                    var message = MessageFraming.Read(id, body);
                    if (message is not null) _inbox.Enqueue(message);
                }
            }
        }

        public void Dispose() => _tcp.Dispose();
    }

    [Fact]
    public async Task A_flash_client_logs_in_creates_a_character_enters_the_world_walks_and_talks()
    {
        Dofus2Log.WarningSink = output.WriteLine;
        if (!await StartAsync())
        {
            output.WriteLine("No 2.07 client found; nothing checked.");
            return;
        }

        DatabaseManager.EnsureAuthDatabase(); // A fresh base, as the CI's, has no auth.db yet.
        string login = "f2test" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        Assert.True(DatabaseManager.RegisterNewAccount(login, password, login, "127.0.0.1", out var error), error);

        // Login server.
        string ticket;
        using (var auth = new Wire())
        {
            await auth.ConnectAsync(Dofus2Settings.AuthPort);
            var required = await auth.ExpectAsync<ProtocolRequired>();
            Assert.Equal(1463u, required.RequiredVersion);
            var hello = await auth.ExpectAsync<HelloConnectMessage>();
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(hello.Key.Select(b => (byte)b).ToArray(), out _);
            var credentials = rsa.Encrypt(Encoding.UTF8.GetBytes(hello.Salt + password), RSAEncryptionPadding.Pkcs1);
            await auth.SendAsync(new IdentificationMessage
            {
                Version = new VersionExtended { Major = 2, Minor = 7, Release = 6 },
                Lang = "es",
                Login = login,
                Credentials = credentials.Select(b => (int)(sbyte)b).ToList(),
                ServerId = 0,
            });
            var success = await auth.ExpectAsync<IdentificationSuccessMessage>();
            Assert.Equal(login, success.Login);
            var servers = await auth.ExpectAsync<ServersListMessage>();
            var server = Assert.Single(servers.Servers);
            Assert.Equal(ServerStatusEnum.ONLINE, server.Status);
            await auth.SendAsync(new ServerSelectionMessage { ServerId = (int)server.Id });
            var selected = await auth.ExpectAsync<SelectedServerDataMessage>();
            Assert.Equal((uint)Dofus2Settings.GamePort, selected.Port);
            ticket = selected.Ticket;
        }

        // Game server.
        using var game = new Wire();
        await game.ConnectAsync(Dofus2Settings.GamePort);
        await game.ExpectAsync<HelloGameMessage>();
        await game.SendAsync(new AuthenticationTicketMessage { Lang = "es", Ticket = ticket });
        await game.ExpectAsync<AuthenticationTicketAcceptedMessage>();
        await game.SendAsync(new CharactersListRequestMessage());
        Assert.Empty((await game.ExpectAsync<CharactersListMessage>()).Characters);

        string name = "Prueba" + string.Concat(Enumerable.Range(0, 5).Select(_ => (char)('a' + RandomNumberGenerator.GetInt32(26))));
        await game.SendAsync(new CharacterCreationRequestMessage { Name = name, Breed = 8, Sex = false, Colors = [-1, -1, -1, -1, -1] });
        Assert.Equal(CharacterCreationResultEnum.OK, (await game.ExpectAsync<CharacterCreationResultMessage>()).Result);
        var character = Assert.Single((await game.ExpectAsync<CharactersListMessage>()).Characters);
        Assert.Equal(name, character.Name);
        // The Iop's skin first; with a 2.07 client installed, Breeds.d2o adds the class's own second skin.
        Assert.Equal(80u, character.EntityLook.Skins[0]);

        try
        {
            await game.SendAsync(new CharacterSelectionMessage { Id = (int)character.Id });
            Assert.Equal(character.Id, (await game.ExpectAsync<CharacterSelectedSuccessMessage>()).Infos.Id);
            await game.ExpectAsync<CharacterStatsListMessage>();

            await game.SendAsync(new GameContextCreateRequestMessage());
            Assert.Equal(GameContextEnum.ROLE_PLAY, (await game.ExpectAsync<GameContextCreateMessage>()).Context);
            var map = await game.ExpectAsync<CurrentMapMessage>();
            Assert.Equal((uint)Dofus2Maps.Start.MapId, map.MapId);
            Assert.Equal(Dofus2World.MapKey, map.MapKey);

            await game.SendAsync(new MapInformationsRequestMessage { MapId = map.MapId });
            var info = await game.ExpectAsync<MapComplementaryInformationsDataMessage>();
            var me = Assert.Single(info.Actors, a => a.ContextualId == (int)character.Id);
            Assert.Equal(Dofus2Maps.Start.CellId, me.Disposition.CellId);
            Assert.NotEqual(0u, info.SubAreaId);

            int target = Enumerable.Range(0, 560).First(c => c != me.Disposition.CellId && Dofus2Maps.IsWalkable(map.MapId, c));
            await game.SendAsync(new GameMapMovementRequestMessage { MapId = map.MapId, KeyMovements = [(uint)(1 << 12 | target)] });
            var moved = await game.ExpectAsync<GameMapMovementMessage>();
            Assert.Equal((int)character.Id, moved.ActorId);
            await game.SendAsync(new GameMapMovementConfirmMessage());

            await game.SendAsync(new ChatClientMultiMessage { Channel = 0, Content = "hola" });
            // Other tests' characters may be talking on the same map.
            ChatServerMessage said;
            do said = await game.ExpectAsync<ChatServerMessage>(); while (said.SenderName != name);
            Assert.Equal("hola", said.Content);
            Assert.Equal(name, said.SenderName);

            await Task.Delay(200);
            Assert.Equal((Dofus2Maps.Start.MapId, target), DatabaseManager.PlaceOfOffline(Dofus2Ids.CharacterOf(character.Id)));
        }
        finally
        {
            DatabaseManager.DeleteCharacter(Dofus2Ids.CharacterOf(character.Id), DatabaseManager.AccountIdOf(login));
        }
    }
}
