using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Connection;
using Jondo.Unity.Protocol.Connection.Wire;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Bots
{
    /// <summary>
    /// One simulated player: a client without a screen. It comes in as the client does and then
    /// lives in the world over its own socket (see <see cref="SimulatedPlayers"/>).
    /// </summary>
    /// <remarks>
    /// Its eyes are the server's state: its session, the monsters and resources of its map, its
    /// fight's board. Its hands are only the socket.
    /// </remarks>
    internal sealed partial class SimulatedPlayer
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

        private readonly int _number;
        private readonly long _accountId;
        private readonly string _name;
        private string? _selectedDisplayName;
        private string _characterName => _selectedDisplayName ??
            (IsPlayerbotManaged ? PlayerbotIdentity.NameOf(_number) : _name);
        private readonly Random _dice;
        private readonly SemaphoreSlim _writing = new(1, 1);

        private TcpClient? _tcp;
        private NetworkStream? _stream;
        private long _characterId;
        private DateTime _leaveAt = DateTime.MaxValue;

        /// <summary>
        /// Where it was called to stand (SimulatedPlayers.Call): it goes there and stays, doing
        /// nothing else and never leaving of itself, until it is dismissed.
        /// </summary>
        internal (long Map, int Cell)? Post { get; init; }
        private volatile bool _leaving;
        private volatile bool _closed;

        // What the reader hands to whoever is waiting for it.
        private readonly ClientGameProtocol _game;
        private TaskCompletionSource<Game.CharacterCreationResult>? _created;
        private TaskCompletionSource<long>? _arrived;

        public SimulatedPlayer(int number, long accountId)
        {
            _number = number;
            _game = new(WriteFrameAsync, map => _arrived?.TrySetResult(map));
            _accountId = accountId;
            _name = SimulatedPlayers.NameOf(number);
            _dice = new Random(Guid.NewGuid().GetHashCode());
        }

        /// <summary>Its connection is over: it left, or was dropped.</summary>
        public bool Finished { get; private set; }

        /// <summary>It is on its way out: it leaves once it is not fighting.</summary>
        public bool Leaving => _leaving;

        /// <summary>Its character's session on the server, as long as it is in.</summary>
        private GameSession? _observedSession;
        internal GameSession? Session
        {
            get
            {
                if (_characterId == 0) return null;
                var cached = Volatile.Read(ref _observedSession);
                if (cached?.CharacterId == _characterId && SessionRegistry.TryGet(cached.Id, out var current)
                    && ReferenceEquals(cached, current)) return cached;
                var found = SessionRegistry.FindByCharacter(_characterId);
                Volatile.Write(ref _observedSession, found);
                return found;
            }
        }

        /// <summary>Leaves as soon as it is free.</summary>
        public void LeaveSoon()
        {
            if (!IsPlayerbotManaged || !HasPartyCommitment) _leaving = true;
        }

        /// <summary>Its life: in, a while in the world, out.</summary>
        public async Task RunAsync(CancellationToken stop)
        {
            _playerbotLifetime = stop;
            // What it does is not logged: a hundred and fifty of them filled the window.
            ConsoleLogBuffer.QuietFromHere();
            try
            {
                string? ticket = await TicketAsync(stop);
                if (ticket == null) return;

                _tcp = await SimulatedPlayers.DialAsync(stop, IsPlayerbotManaged);
                _ = ReadAsync(_tcp.GetStream(), stop);

                if (!await EnterAsync(ticket, stop)) return;
                // A session as players have them: a quarter of an hour to an hour and a half.
                _leaveAt = IsLobbyBot ? DateTime.MaxValue : DateTime.UtcNow + TimeSpan.FromMinutes(_dice.Next(15, 91));
                Console.WriteLine($"[Bots] {_name} is in the world.");
                _ = Task.Run(() => HeartbeatAsync(stop));
                await LiveAsync(stop);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is SocketException or System.IO.IOException or ObjectDisposedException)
            {
                Program.LogDebug($"[Bots] {_name} lost its connection: {ex.Message}");
            }
            catch (Exception ex)
            {
                SimulatedPlayers.Journal($"{_name} stopped: {ex}");
            }
            finally
            {
                Disconnect();
                Finished = true;
            }
        }

        /// <summary>Closes its socket; the server saves and lets the character go, as for anybody.</summary>
        public void Disconnect()
        {
            _closed = true;
            SimulatedPlayers.Hangup(_tcp);
        }

        // ─── The way in ──────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The connection server's half: a token the launcher would have given, the identification,
        /// the server picked, and the ticket that opens the game socket.
        /// </summary>
        private async Task<string?> TicketAsync(CancellationToken stop)
        {
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            ClientLaunchRegistry.RegisterToken(_accountId, token);
            _token = token;

            var tcp = await SimulatedPlayers.DialAsync(stop, IsPlayerbotManaged);
            using var cancelled = stop.Register(() => SimulatedPlayers.Hangup(tcp));
            try
            {
                return await TicketOverAsync(tcp.GetStream(), token);
            }
            finally
            {
                SimulatedPlayers.Hangup(tcp);
            }
        }

        /// <summary>The connection server's exchange, over its socket.</summary>
        private async Task<string?> TicketOverAsync(NetworkStream stream, string token)
        {
            var codec = new ConnectionCodec();

            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, codec.Encode(new ConnectionRequest("1",
                new IdentificationRequest(_name, new TokenIdentification(token, null)))));
            if (await ReplyAsync(stream, codec) is not IdentificationResponse { Result: IdentificationSuccess })
            {
                Console.WriteLine($"[Bots] {_name} was not identified.");
                return null;
            }

            int server = ServerToJoin();
            if (server == 0) return null;
            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, codec.Encode(new ConnectionRequest("2",
                new SelectServerRequest(server))));
            return await ReplyAsync(stream, codec) is SelectServerResponse { Result: SelectServerSuccess selected }
                ? selected.Ticket
                : null;
        }

        /// <summary>The server players are put on: the default one if it takes players, or the first that does.</summary>
        private static int ServerToJoin()
        {
            if (DatabaseManager.IsServerJoinable(DatabaseManager.DefaultServerId)) return DatabaseManager.DefaultServerId;
            return DatabaseManager.GetServers().Select(s => s.Id).FirstOrDefault(DatabaseManager.IsServerJoinable);
        }

        private static async Task<ResponseContent?> ReplyAsync(NetworkStream stream, ConnectionCodec codec)
        {
            var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(stream);
            if (await Task.WhenAny(read, Task.Delay(Patience)) != read) return null;
            byte[] frame = await read;
            if (frame == null) return null;
            return codec.Decode(frame) is ConnectionResponse response ? response.Content : null;
        }

        /// <summary>
        /// The game socket's half: the ticket, the list, the character -- made the first time, of a
        /// class drawn at random --, its selection and the first map.
        /// </summary>
        private async Task<bool> EnterAsync(string ticket, CancellationToken stop)
        {
            await _game.BeginAsync(ticket);

            var characters = await WithinAsync(_game.Characters);
            if (characters == null || _closed) return false;
            // Its character, or the one an earlier version made under the old name (JondoBot-001).
            string legacy = SimulatedPlayers.LegacyNameOf(_number);
            var mine = characters.FirstOrDefault(c => c.Name == _characterName
                || (IsPlayerbotManaged && c.Name.StartsWith(PlayerbotIdentity.NameOf(_number) + "-",
                    StringComparison.OrdinalIgnoreCase))
                || c.Name == _name || c.Name == legacy);
            bool born = false;
            if (mine.Id == 0)
            {
                if (IsPlayerbotManaged)
                {
                    for (int attempt = -1; attempt < 26; attempt++)
                    {
                        string candidate = attempt < 0 ? PlayerbotIdentity.NameOf(_number)
                            : PlayerbotIdentity.Alternative(_number, attempt);
                        if (!Managers.CharacterNames.IsValid(candidate)
                            || DatabaseManager.CharacterIdOfName(candidate) != 0) continue;
                        _selectedDisplayName = candidate;
                        break;
                    }
                }
                _game.ExpectNewList();
                _created = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await SendAsync(Creation());
                var result = await WithinAsync(_created.Task, Game.CharacterCreationResult.CreateErrorNoReason);
                if (result != Game.CharacterCreationResult.CreateOk)
                {
                    Console.WriteLine($"[Bots] {_name} could not be created (reason {result}).");
                    return false;
                }
                characters = await WithinAsync(_game.Characters);
                mine = characters?.FirstOrDefault(c => c.Name == _characterName) ?? default;
                if (mine.Id == 0) return false;
                born = true;
            }
            _characterId = mine.Id;
            if (IsPlayerbotManaged && mine.Name != _name && mine.Name != legacy)
                _selectedDisplayName = mine.Name;
            if (IsPlayerbotManaged && (mine.Name == _name || mine.Name == legacy)
                && PlayerbotNameMigration.MayRename(_number, _accountId, mine.Id, mine.Name, PlayerbotIdentity.NameOf(_number)))
            {
                // Character belongs to the bot's own authenticated account; keep its ID,
                // equipment, quests and guild. Only change the display name once, before entering.
                for (int attempt = -1; attempt < 26; attempt++)
                {
                    string candidate = attempt < 0 ? PlayerbotIdentity.NameOf(_number)
                        : PlayerbotIdentity.Alternative(_number, attempt);
                    if (!Managers.CharacterNames.IsValid(candidate)
                        || !PlayerbotNameMigration.Rename(_number, _accountId, mine.Id, mine.Name, candidate)) continue;
                    _selectedDisplayName = candidate;
                    Program.LogDebug($"[Playerbots] Character {mine.Id} renamed from its old bot label.");
                    break;
                }
            }

            // Born at a level drawn from the whole range, so that there is somebody for every
            // Koliseo bracket; the capital it brings is spent in the world, as a player does.
            int level = DatabaseManager.GetCharacterById(_characterId)?.Level ?? 1;
            if (born)
            {
                var population = PlayerbotOptions;
                level = IsPlayerbotManaged && population != null
                    ? population.InitialMinimumLevel + (_number - 1) % (population.InitialMaximumLevel - population.InitialMinimumLevel + 1)
                    : _dice.Next(1, 201);
                DatabaseManager.SetLevelOffline(_characterId, level);
                if (IsPlayerbotManaged && population?.SpawnInAstrub == true)
                {
                    // The initial population is born in the ordinary open world. No tutorial
                    // quest is marked complete, and existing characters keep their saved place.
                    var place = PlayerbotBirthplace(_number);
                    DatabaseManager.SetPlaceOffline(_characterId, place.Map, place.Cell);
                }
                Console.WriteLine($"[Bots] {_name} is born at level {level}.");
            }
            // Temporary announcement bots can reuse their existing bot account, but must always
            // match the new owner's advertised minimum level and spawn beside that owner.
            if (IsLobbyBot && LobbyStartingLevel is >= 1 and <= 200)
            {
                DatabaseManager.SetLevelOffline(_characterId, LobbyStartingLevel.Value);
                if (LobbyStartingMap != 0)
                    DatabaseManager.SetPlaceOffline(_characterId, LobbyStartingMap, LobbyStartingCell);
            }
            if (IsPlayerbotManaged) _range = HomeArea.Value;
            else
            {
                JoinTheWar(level);
                RaiseTradesOffline(_characterId, Orders.Trade > 0 ? Orders.Trade : level);
            }

            await _game.SelectAsync(_characterId);
            if (await WithinAsync(_game.Selected) != _characterId) return false;
            await SendAsync(new Game.SequenceNumberRequest(1));

            for (int waited = 0; waited < 300; waited++)
            {
                if (Session?.IsInWorld == true) break;
                await Task.Delay(100, stop);
            }
            if (Session?.IsInWorld != true) return false;

            await SpendCapitalAsync();
            if (IsPlayerbotManaged)
                await EnsurePartyFightOptionsAsync();
            if (IsPlayerbotManaged && Session is { } equippedSession)
                await EnsureStarterEquipmentAsync(equippedSession, stop);
            await WingsAsync();
            return true;
        }

        private Game.CharacterCreationRequest Creation()
        {
            var classes = SpellTable.ClassBreeds;
            int breed = IsLobbyBot && LobbyStartingBreed is int chosen && classes.Contains(chosen)
                ? chosen : classes.Count > 0 ? classes[_dice.Next(classes.Count)] : 8;
            int sex = _dice.Next(2);
            var heads = HeadTable.OfferedAtCreation(breed, sex);
            int head = heads.Count > 0 ? heads[_dice.Next(heads.Count)] : HeadTable.DefaultHeadId(breed, sex);
            var colors = Enumerable.Range(0, 5)
                .Select(_ => _dice.Next(2) == 0 ? -1 : _dice.Next(0x1000000))
                .ToList();
            return new(new(_characterName, head, colors, null, 0, sex == 0 ? Game.Gender.Male : Game.Gender.Female, breed));
        }

        // ─── The socket ──────────────────────────────────────────────────────────────────────

        private Task UseInteractiveAsync(int skillInstanceId, int elementId)
            => SendAsync(new Game.InteractiveUseRequest(skillInstanceId, elementId, null));

        private Task SendAsync(Game.GameRequest request) => _game.SendAsync(request);

        private async Task WriteFrameAsync(byte[] frame)
        {
            var stream = _stream;
            if (stream == null || _closed) return;
            await _writing.WaitAsync();
            try { await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, frame); }
            finally { _writing.Release(); }
        }

        /// <summary>What the server sends, read as long as the socket lasts: nothing it writes is left unread.</summary>
        internal async Task ReadAsync(NetworkStream stream, CancellationToken stop)
        {
            _stream = stream;
            string ended = "stopped";
            try
            {
                while (!stop.IsCancellationRequested && !_closed)
                {
                    byte[] frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(stream);
                    if (frame == null) { ended = "end of stream"; break; }
                    try
                    {
                        if (ClientGameProtocol.Read(frame) is { } content) await OnFrameAsync(content);
                    }
                    catch (Exception ex) { Program.LogDebug($"[Bots] {_name} frame: {ex.GetType().Name}"); }
                }
            }
            catch (Exception ex) { ended = "read exception " + ex.GetType().Name; }
            finally
            {
                if (stop.IsCancellationRequested) ended = "cancelled";
                else if (_closed) ended = "socket closed";
                _closed = true;
                _game.Close();
                _created?.TrySetResult(Game.CharacterCreationResult.CreateErrorNoReason);
                _arrived?.TrySetResult(0);
                // No packet, ticket, token or exception message belongs in this diagnostic.
                if (IsPlayerbotManaged)
                    SimulatedPlayers.Journal($"{_name} reader ended: {ended}; character {_characterId}.");
            }
        }

        /// <summary>What it answers, and what it hands to whoever waits for it.</summary>
        internal async Task OnFrameAsync(Game.GamePayload content)
        {
            if (IsPlayerbotManaged)
            {
                if (OnMatchmakingFrame(content) || OnPartyFrame(content)) return;
                OnQuestFrame(content);
                if (OnSocialFrame(content)) return;
            }
            switch (content)
            {
                case Game.CharacterCreationResultEvent created:
                    _created?.TrySetResult(created.Result);
                    break;
                case Game.PlayerFightFriendlyRequestedEvent duel:
                    if (duel.TargetId == _characterId) _ = Task.Run(() => AcceptDuelAsync(duel.FightId));
                    break;
                case Game.ArenaFightPropositionEvent:
                    _ = Task.Run(AcceptKoliseoAsync);
                    break;
                case Game.ArenaRegistrationStatusEvent { Registered: false }:
                    _queuedSince = null;
                    break;
                case Game.FightStartingEvent:
                    _ = Task.Run(ReadyAsync);
                    break;
                case Game.FightTurnEvent turn:
                    _ = Task.Run(() => TurnAsync(turn.CharacterId));
                    break;
                case Game.FightEndEvent:
                    _ = Task.Run(AfterTheFightAsync);
                    break;
                default:
                    await _game.HandleAsync(content);
                    break;
            }
        }

        /// <summary>The client's heartbeat, every five seconds while it is in.</summary>
        private async Task HeartbeatAsync(CancellationToken stop)
        {
            try
            {
                while (!stop.IsCancellationRequested && !_closed)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stop);
                    await SendAsync(new Game.PingRequest(Quiet: true));
                }
            }
            catch (Exception) { }
        }

        /// <summary>Waits for what the reader hands over, as long as the server takes to answer.</summary>
        private static async Task<T?> WithinAsync<T>(Task<T> task, T? otherwise = default)
            => await Task.WhenAny(task, Task.Delay(Patience)) == task ? await task : otherwise;
    }
}
