using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>The bot's real wire requests pass through the normal entry state machine.</summary>
public sealed class PlayerbotEntryTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly GameCodec Codec = new();
    private static long _identity = 91_800_000;
    private static readonly ConcurrentDictionary<long, FightInstance> Active =
        (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
            .GetField("_activeFights", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    [Theory]
    [InlineData("list-first")]
    [InlineData("force-first")]
    [InlineData("concurrent")]
    public async Task Returning_fighter_requests_the_missing_list_and_resumes_exactly_once(string order)
    {
        await using var h = await WireHarness.Create(resumable: true);
        await h.Begin();
        Assert.False(h.Backend.WelcomeHadList);
        Assert.Collection(h.Events, list => Assert.IsType<CharacterListEvent>(Codec.Decode(list).Content),
            force => Assert.IsType<CharacterForceSelectionEvent>(Codec.Decode(force).Content));
        await h.Deliver(h.Events[0]);

        // A list continuation can run before the reader reaches Kvd, or after it.
        // Exercise both orders and the concurrent arrival through the actual bot methods.
        if (order == "list-first")
        {
            await h.Select();
            await h.Deliver(h.Events[1]);
        }
        else if (order == "force-first")
        {
            await h.Deliver(h.Events[1]);
            await h.Select();
        }
        else await Task.WhenAll(h.Select(), h.Deliver(h.Events[1]));
        // A repeated force-selection notice must not produce a second Kwb either.
        await h.Deliver(h.Events[1]);

        var selection = await h.Read();
        Assert.IsType<CharacterForceSelectionReadyRequest>(Codec.Decode(selection).Content);
        await h.Dispatch(selection);
        Assert.True(h.Session.IsInWorld);
        Assert.True(h.Session.State.IsInFight);
        Assert.Equal(1, h.Backend.Resumes);
        Assert.Equal(0, h.Backend.Abandons);
        Assert.Same(h.Fight, FightHandler.FightToRejoin(h.Character.Id));
        Assert.True(h.Fight!.Buscar(h.Character.Id)!.IsAlive);
        await h.AssertNoExtraSelection();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ordinary_welcome_still_selects_once_without_replaying_its_list(bool fallenFighter)
    {
        await using var h = await WireHarness.Create(resumable: fallenFighter);
        if (fallenFighter) h.Fight!.Buscar(h.Character.Id)!.CurrentHP = 0;
        await h.Begin();
        Assert.True(h.Backend.WelcomeHadList);
        Assert.IsType<CharacterListEvent>(Codec.Decode(Assert.Single(h.Events)).Content);
        await h.Deliver(h.Events[0]);
        await h.Select();
        await h.Select();

        var selection = await h.Read();
        var request = Assert.IsType<CharacterSelectionRequest>(Codec.Decode(selection).Content);
        Assert.Equal(h.Character.Id, request.CharacterId);
        await h.Dispatch(selection);
        Assert.True(h.Session.IsInWorld);
        Assert.False(h.Session.State.IsInFight);
        Assert.Equal(0, h.Backend.Resumes);
        Assert.Equal(1, h.Backend.Abandons); // The ordinary native selection policy is unchanged.
        await h.AssertNoExtraSelection();
    }

    private sealed class WireHarness : IAsyncDisposable
    {
        private readonly TcpClient _client;
        private readonly TcpClient _server;
        private readonly ClientGameProtocol _game;
        public GameSession Session { get; }
        public GameEntryService Service { get; }
        public EntryBackend Backend { get; }
        public DbCharacter Character { get; }
        public FightInstance? Fight { get; }
        public List<byte[]> Events { get; } = [];

        private WireHarness(TcpClient client, TcpClient server, bool resumable)
        {
            _client = client;
            _server = server;
            long id = Interlocked.Increment(ref _identity);
            Character = new() { Id = id, AccountId = id + 100_000, ServerId = 290, Name = "Jondobot-Iv" };
            _game = new(bytes => Jondo.Protocol.NetworkMessage.WriteFrameAsync(client.GetStream(), bytes));
            Session = new GameSession(Codec, packet => { Events.Add(packet); return Task.CompletedTask; });
            Backend = new EntryBackend(Character);
            Service = new GameEntryService(Session, Backend);
            if (resumable)
            {
                Fight = new FightInstance(id + 200_000, 154010371);
                Fight.AddPlayer(new Fighter { Id = id, Name = Character.Name, CurrentHP = 100, MaxHP = 100 });
                Assert.True(Active.TryAdd(Fight.FightId, Fight));
            }
        }

        public static async Task<WireHarness> Create(bool resumable)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                var connection = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
                var server = await listener.AcceptTcpClientAsync().WaitAsync(Timeout);
                await connection.WaitAsync(Timeout);
                return new(client, server, resumable);
            }
            catch { client.Dispose(); throw; }
            finally { listener.Stop(); }
        }

        public async Task Dispatch(byte[] bytes)
        {
            Assert.Equal(-1, Codec.ReadEnvelope(bytes).Uid);
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(Session, bytes, Service,
                () => throw new InvalidOperationException("Unexpected raw fallback")));
        }

        public async Task Begin()
        {
            var ticket = SessionRegistry.Issue(Character.AccountId, Character.ServerId, "fr");
            await _game.BeginAsync(ticket.Value);
            var identify = await Read();
            Assert.Equal(new IdentificationRequest(ticket.Value, "es"), Codec.Decode(identify).Content);
            await Dispatch(identify);
            var flag = await Read();
            Assert.IsType<ModdedClientFlagRequest>(Codec.Decode(flag).Content);
            await Dispatch(flag);
            var list = await Read();
            Assert.IsType<CharacterListRequest>(Codec.Decode(list).Content);
            await Dispatch(list);
        }

        public async Task Select()
        {
            var card = Assert.Single(await _game.Characters.WaitAsync(Timeout));
            Assert.Equal((Character.Id, Character.Name), card);
            await _game.SelectAsync(card.Id);
        }
        public Task Deliver(byte[] frame) => _game.HandleAsync(ClientGameProtocol.Read(frame)!);

        public async Task<byte[]> Read()
            => await Jondo.Protocol.NetworkMessage.ReadFrameAsync(_server.GetStream()).WaitAsync(Timeout);

        public async Task AssertNoExtraSelection()
        {
            // A sentinel travels through the same guarded writer. If Kvw or a second Kwb
            // escaped, it will be read here before the heartbeat, without timing guesses.
            await Deliver(Events.Last());
            Assert.Equal(Character.Id, await _game.Selected.WaitAsync(Timeout));
            await _game.SendAsync(new PingRequest(true));
            Assert.Equal(new GameFrame(new PingRequest(true), -1), Codec.Decode(await Read()));
        }

        public ValueTask DisposeAsync()
        {
            if (Fight != null) Active.TryRemove(Fight.FightId, out _);
            _client.Dispose();
            _server.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    // Only persistence/world loading is replaced. Request decoding, phase validation,
    // welcome-list suppression and force-selection policy use the production service.
    private sealed class EntryBackend(DbCharacter character) : IGameEntryBackend
    {
        private static readonly EntityLook Look = new([], 0, 1, [], [], []);
        private static readonly CharacterListMessages Cards = new(_ => Look);
        public bool WelcomeHadList { get; private set; }
        public int Resumes { get; private set; }
        public int Abandons { get; private set; }
        public string WelcomeMessage => "";
        public bool BindTicket(GameSession session, IdentificationRequest request)
            => GameEntryDispatch.BindTicket(session, request);
        public Task CloseOtherSessionsAsync(GameSession session) => Task.CompletedTask;
        public IReadOnlyList<DbCharacter> GetCharacters(GameSession session)
            => session.AccountId == character.AccountId && session.ServerId == character.ServerId ? [character] : [];
        public bool CanResumeFight(long characterId) => FightHandler.FightToRejoin(characterId) != null;
        public bool SelectCharacter(GameSession session, long characterId)
        {
            if (characterId != character.Id || GetCharacters(session).Count != 1) return false;
            session.State.CharacterId = characterId;
            session.State.MapId = 154010371;
            return true;
        }
        public bool ResumeFight(GameSession session, long characterId)
        {
            if (!CanResumeFight(characterId) || !SelectCharacter(session, characterId)) return false;
            Resumes++;
            session.State.IsInFight = true;
            return true;
        }
        public Task AbandonFightAsync(long characterId) { Abandons++; return Task.CompletedTask; }
        public Task SendWelcomeAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withList)
        {
            WelcomeHadList = withList;
            return withList ? session.SendAsync(Cards.Snapshot(characters)) : Task.CompletedTask;
        }
        public Task SendCharacterListAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withInitialization)
            => session.SendAsync(Cards.Snapshot(characters));
        public DbCharacter? FindCharacter(long characterId) => characterId == character.Id ? character : null;
        public void LoadCharacterState(GameSession session, DbCharacter selected) { }
        public Task AnnounceMapPresenceAsync(GameSession session, DbCharacter selected) => Task.CompletedTask;
        public Task SendInitialStateAsync(GameSession session, DbCharacter selected)
            => session.SendAsync(CharacterSelectionMessages.Success(selected, Look));
        public Task RestoreGuildRaidAsync(GameSession session) => Task.CompletedTask;
        public Task NotifyGuildConnectionAsync(long characterId) => Task.CompletedTask;
        public Task NotifyFriendsAsync(long accountId) => Task.CompletedTask;
        public Task RestoreRemodelAsync(GameSession session, DbCharacter selected) => Task.CompletedTask;
        public Task SendMapInitializationAsync(GameSession session, DbCharacter selected) => Task.CompletedTask;
        public Task<bool> TrySendFightMapAsync(GameSession session, GameRequest request) => Task.FromResult(false);
        public Task SendMapInformationAsync(GameSession session, DbCharacter selected) => Task.CompletedTask;
        public Task TickAlterationsAsync(GameSession session) => Task.CompletedTask;
        public Task SendReturnToSelectionAsync(GameSession session) => Task.CompletedTask;
        public void PrepareReturnToSelection(GameSession session) { }
        public Task RemoveFromMapAsync(GameSession session) => Task.CompletedTask;
    }
}
