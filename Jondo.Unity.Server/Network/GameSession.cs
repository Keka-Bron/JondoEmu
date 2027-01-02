using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Network
{
    /// <summary>One connected game client and all state that belongs exclusively to it.</summary>
    public sealed partial class GameSession : ICharacterSession
    {
        private static readonly IGameCodec DefaultCodec = new GameCodec();
        private static long _nextHaapiSessionUid;
        private readonly IGameCodec _codec = DefaultCodec;
        private readonly Func<byte[], Task>? _sendPacket;

        public GameSession(NetworkStream stream) : this(stream, DefaultCodec) { }

        public GameSession(NetworkStream stream, IGameCodec codec)
        {
            Stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
        }

        // An isolated transport sink for tests; production sends still use the framed socket writer.
        internal GameSession(IGameCodec codec, Func<byte[], Task> sendPacket)
        {
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
            _sendPacket = sendPacket ?? throw new ArgumentNullException(nameof(sendPacket));
        }

        private GameSession() { }

        /// <summary>
        /// A session with no client behind it, for what runs outside a connection: startup,
        /// background threads and tests. It keeps state and sends nothing.
        /// </summary>
        public static GameSession SinSocket() => new GameSession();

        /// <summary>
        /// This session's turn: one at a time.
        ///
        /// What arrives from the client and the fight timers ask for it, so that they do not
        /// trample the fight state mid-burst. It belongs TO THE SESSION on purpose.
        ///
        /// It was in FightHandler as a static SemaphoreSlim, one for the eight connections, and
        /// it is held during the write to the socket: a slow client —or one that decides
        /// not to read— left all the others unable to make a move in their own fight until
        /// that one finished. The reason that justified it was that NetworkMessage split each
        /// frame into two writes, the length and the body; today WriteSerializedAsync builds the
        /// whole frame in an array and writes it in one go, behind a lock PER SOCKET, so
        /// that reason no longer exists.
        ///
        /// It keeps ONE connection from trampling itself, not a fight shared by several: that is
        /// the fight's own turn, FightInstance.Turno, taken after this one and never before it.
        /// </summary>
        public SemaphoreSlim UnoCadaVez { get; } = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Takes this session's turn; disposing the result gives it back, and a second dispose does
        /// nothing. The packet loop holds it for each packet it serves and gives it back before
        /// waiting for the next one.
        /// </summary>
        public async Task<IDisposable> EnterTurnAsync()
        {
            await UnoCadaVez.WaitAsync();
            return new TurnHold(UnoCadaVez);
        }

        /// <summary>Returns null if the session is still busy when the timeout expires.</summary>
        internal async Task<IDisposable?> TryEnterTurnAsync(TimeSpan timeout)
            => await UnoCadaVez.WaitAsync(timeout) ? new TurnHold(UnoCadaVez) : null;

        private sealed class TurnHold : IDisposable
        {
            private SemaphoreSlim? _turn;
            public TurnHold(SemaphoreSlim turn) => _turn = turn;
            public void Dispose() => Interlocked.Exchange(ref _turn, null)?.Release();
        }

        public Guid Id { get; } = Guid.NewGuid();
        internal string DiagnosticAction { get; set; } = "";
        // The client parses the HAAPI identity as Int64. Keep this process-local
        // connection identity across character changes, independently of the registry GUID.
        internal long HaapiSessionUid { get; } = Interlocked.Increment(ref _nextHaapiSessionUid);
        public NetworkStream? Stream { get; }
        internal bool HasTransport => Stream != null || _sendPacket != null;

        public SessionState State { get; } = new SessionState();
        internal Task? ArchmonsterFairyUse { get; set; }
        /// <summary>Captures this owner's current human combat totals, independent of the ambient session.</summary>
        public CombatCharacteristics Combat => new(this);
        public long AccountId { get; private set; }
        public int ServerId { get; private set; }
        public long CharacterId => State.CharacterId;
        public long MapId => State.MapId;

        private sealed record SupersededMap(long Id, long UntilMs);
        private SupersededMap? _supersededMap;

        /// <summary>The client can still acknowledge the map just announced by combat settlement.</summary>
        internal void AllowSupersededMapAcknowledgements()
            => _supersededMap = new(MapId, Environment.TickCount64 + 15_000);

        internal bool IsSupersededMap(long mapId)
            => _supersededMap is { } old && old.Id == mapId && Environment.TickCount64 < old.UntilMs;

        public bool IsAuthenticated => AccountId > 0;
        public bool HasCharacter => CharacterId > 0;
        public bool IsInWorld { get; private set; }
        internal bool WatchingLobbyBoard { get; set; }

        string ICharacterSession.CharacterName => State.CharacterName ?? "";
        bool ICharacterSession.IsInFight => State.IsInFight;
        bool ICharacterSession.HasClient => Stream != null;

        CharacterPosition ICharacterSession.Position
        {
            get => new(State.MapId, State.CellId, State.Orientation);
            set
            {
                State.MapId = value.MapId;
                State.CellId = value.CellId;
                State.Orientation = value.Orientation;
            }
        }

        /// <summary>
        /// A simulated player's: what is logged while serving it goes nowhere
        /// (ConsoleLogBuffer.Quiet), wherever it is served from -- its socket, a fight's clock.
        /// </summary>
        public bool Quiet { get; set; }

        /// <summary>
        /// Where what is logged while serving it goes as well, line by line, while the test harness
        /// acts in its name (ControlApiTest.cs); null otherwise.
        /// </summary>
        internal List<string>? Capture { get; set; }

        /// <summary>Captures this session's current map instance. Safe to retain across an await or map change.</summary>
        public GameMapAudience Map => new(MapAudienceScope.Capture(State), _codec);

        /// <summary>
        /// Whether his bag changed since he was last told what he carries. A reward, a drop, a
        /// conversation: each hands items over its own way, and the ones that forgot the weight left
        /// it as it was until he connected again. It is settled once the request is served.
        /// </summary>
        internal bool OwesWeight { get; private set; }

        /// <summary>
        /// Whether something the NPCs' quest marks hang on changed since they were last told: an item, a level, an
        /// oath, a quest given up. Settled as the weight is (<see cref="QuestStateService.MarkOwedAsync"/>).
        /// </summary>
        internal bool OwesMarks { get; set; }

        /// <summary>Whether the bag alone changed since: looked at with the changes that follow it, not one by one.</summary>
        internal bool OwesMarksForItems { get; set; }

        public async Task SendAsync(GameEvent message)
        {
            ArgumentNullException.ThrowIfNull(message);
            if (Managers.InvisibleItems.Hides(message)) return;

            if (message is InventoryWeightEvent) OwesWeight = false;
            else if (InventoryMessages.ChangesWeight(message)) OwesWeight = true;
            if (QuestStateService.ChangesMarks(message)) OwesMarks = true;
            else if (InventoryMessages.ChangesWeight(message)) OwesMarksForItems = true;
            if (await HoldsSequenceAsync(message)) return;
            await SendAsync(_codec.Encode(new GameFrame(message)));

            if (message is InventoryWeightEvent)
                await Handlers.OverloadRestriction.SyncAsync(this);

            await Handlers.ItemBarHandler.FollowNewStacksAsync(this, message);
        }

        public Task SendAsync(GameResponse message, int uid)
            => SendAsync(_codec.Encode(new GameFrame(message ?? throw new ArgumentNullException(nameof(message)), uid)));

        /// <summary>Answers a request only when this client version has the message: older ones expect none.</summary>
        internal Task SendIfCarriedAsync(GameResponse message, int uid)
            => GameBindings.Carries(message) ? SendAsync(message, uid) : Task.CompletedTask;

        internal GameFrame Decode(ReadOnlySpan<byte> payload) => _codec.Decode(payload);
        internal byte[] Encode(GameEvent message) => _codec.Encode(new GameFrame(message));

        /// <summary>
        /// Sends a packet to this client. If the session has no socket —the fallback one— it does
        /// nothing, instead of blowing up.
        /// </summary>
        public Task SendAsync(byte[] packet)
        {
            // The same filter as the frame writer's, for the sessions that do not write to a stream.
            if (_sendPacket != null)
                return Jondo.Unity.Server.Managers.InvisibleItems.Hides(packet) ? Task.CompletedTask : _sendPacket(packet);
            if (Stream != null) return Jondo.Protocol.NetworkMessage.WriteFrameAsync(Stream, packet, untold: ConsoleLogBuffer.QuietFor(this));
            Jondo.Protocol.NetworkMessage.FrameTap?.Invoke(packet);
            return Task.CompletedTask;
        }

        public void BindAccount(long accountId, int serverId, string language = "es")
        {
            if (accountId <= 0) throw new ArgumentOutOfRangeException(nameof(accountId));
            AccountId = accountId;
            ServerId = serverId;
            State.Language = string.IsNullOrWhiteSpace(language) ? "es" : language;
        }

        public void EnterWorld()
        {
            if (!IsAuthenticated || !HasCharacter)
                throw new InvalidOperationException("A session needs an account and character before entering the world.");
            IsInWorld = true;
            Managers.PlayTime.Entered(Id, CharacterId);
        }

        public void LeaveWorld()
        {
            WatchingLobbyBoard = false;
            State.ListeningPlayerRaids = false;
            State.ListeningRaidLadder = false;
            State.WatchedRunningRaid = null;
            QuestStateService.ClearProgress(this);
            State.LeaveMap();
            IsInWorld = false;
            Managers.PlayTime.Left(Id);
        }
    }

    /// <summary>
    /// Carries a session through the asynchronous handler pipeline. It contains no shared player
    /// state: AsyncLocal gives each connection flow its own GameSession.
    /// </summary>
    public static class SessionContext
    {
        private static readonly AsyncLocal<GameSession?> CurrentSlot = new AsyncLocal<GameSession?>();

        /// <summary>
        /// The session bound to this thread, or <c>null</c> if there is none.
        ///
        /// What is outside a connection exists and is normal: the server's startup, the turn
        /// clock thread, the one that repopulates the monsters, the test tools. All
        /// those build packets without having a client behind them.
        /// </summary>
        public static GameSession? Actual => CurrentSlot.Value;

        /// <summary>
        /// This thread's session. If none is bound it returns a LOOSE one, without a socket, instead
        /// of blowing up.
        ///
        /// Here there was a <c>throw</c>, and with 295 places asking for the state it was enough for ONE to
        /// be called outside a connection's thread to bring down whatever it touched. The earlier global
        /// could not fail like that because there was always something to read, so the change turned
        /// routes that worked into fatal ones.
        ///
        /// Whoever really needs a client behind must look at <see cref="Actual"/> and decide;
        /// whoever only wants to read or write state gets an empty drawer and carries on.
        /// </summary>
        public static GameSession Current => CurrentSlot.Value ?? Suelta;
        public static SessionState State => Current.State;

        /// <summary>
        /// The fallback session, without a socket. Nothing can be sent to it —<see cref="GameSession.SendAsync"/>
        /// rejects it— but its state is read and written without getting in the way.
        /// </summary>
        private static readonly GameSession Suelta = GameSession.SinSocket();

        public static IDisposable Push(GameSession session)
        {
            var previous = CurrentSlot.Value;
            CurrentSlot.Value = session;
            return new Scope(previous);
        }

        private sealed class Scope : IDisposable
        {
            private readonly GameSession? _previous;
            private bool _disposed;
            public Scope(GameSession? previous) => _previous = previous;
            public void Dispose()
            {
                if (_disposed) return;
                CurrentSlot.Value = _previous;
                _disposed = true;
            }
        }
    }
}
