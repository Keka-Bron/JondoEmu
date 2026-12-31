using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.Server.Bots
{
    /// <summary>
    /// The simulated players (<see cref="ServerSettings.SimulatedPlayers"/>): Jondobot-Aa,
    /// Jondobot-Ab... each an account of its own that comes in the way the client does -- a token,
    /// the connection server, a ticket, the character list, the world -- over a socket of its own,
    /// and then lives there (<see cref="SimulatedPlayer"/>).
    /// </summary>
    /// <remarks>
    /// Asked for on 2026-11-01: a variable number of bots that come and go, of random classes,
    /// named after their number, that walk, fight monsters now and then, gather, enrol
    /// in the Koliseo and fight there, and always accept a duel -- for a world that feels inhabited
    /// and to put the server under the load of that many players, "each with its own connection,
    /// as if it were a real player".
    ///
    /// So everything a bot does goes through its socket as the client's own messages, and the
    /// server cannot tell it from a player: the handlers, the broadcasts, the fights and the saving
    /// all run for it. What it reads to decide -- the monsters on its map, its fight's board -- it
    /// reads from the server's own state, as a client reads its screen.
    ///
    /// How many are in drifts between half of <see cref="ServerSettings.SimulatedPlayersMax"/> and
    /// all of it: one comes in or goes every few seconds, and each stays a while and then leaves,
    /// as players do. Their accounts and characters stay from one start to the next.
    /// </remarks>
    public static partial class SimulatedPlayers
    {
        /// <summary>The most the setting allows: room for them and for the people in the 500 sessions.</summary>
        public const int Most = 200;

        /// <summary>A bot's character name: Jondobot- and its number in two letters.</summary>
        public const string NamePrefix = "Jondobot-";

        /// <summary>What the bots were called before (JondoBot-001), which the naming rule refuses.</summary>
        private const string LegacyPrefix = "JondoBot-";

        private const string LoginPrefix = "jondobot-";

        private static readonly ConcurrentDictionary<int, SimulatedPlayer> _online = new();
        private static readonly ConcurrentDictionary<long, int> _accounts = new();
        private static readonly ConcurrentDictionary<int, byte> _ports = new();
        private static CancellationTokenSource? _stop;
        private static Task? _legacyLoop;
        private static readonly ConcurrentDictionary<SimulatedPlayer, Task> _legacyActors = new();

        /// <summary>The bots called to a post (Call), by number, outside the population's coming and going.</summary>
        private static readonly ConcurrentDictionary<int, SimulatedPlayer> _called = new();

        /// <summary>What ends each caller's bots, by the character they were called for.</summary>
        private static readonly Dictionary<long, CancellationTokenSource> _callers = new();

        /// <summary>How often the window hears how many are in, at most.</summary>
        private static readonly TimeSpan Summary = TimeSpan.FromMinutes(5);

        /// <summary>How many are connected now.</summary>
        public static int Online => _online.Count;

        /// <summary>For tests: whether there are any in the world, whatever is connected.</summary>
        internal static bool? InTheWorldForTests;

        /// <summary>Whether the owner has peopled the world with them.</summary>
        internal static bool InTheWorld => InTheWorldForTests ?? !_online.IsEmpty;

        /// <summary>
        /// Up to <paramref name="howMany"/> free bots of a level to meet <paramref name="level"/> sign up for a
        /// Koliseo mode, the nearest ones first. Answers how many did.
        /// </summary>
        internal static async Task<int> CallToKoliseoAsync(int mode, int level, int howMany)
        {
            if (howMany <= 0) return 0;
            var free = _online.Values.Where(b => b.CanFightKoliseo && Math.Abs(b.PartyLevel - level) <= KoliseoQueue.LevelGap)
                              .OrderBy(b => Math.Abs(b.PartyLevel - level)).Take(howMany).ToArray();
            foreach (var bot in free) await bot.EnrolForAsync(mode);
            return free.Length;
        }

        /// <summary>Whether an account is one of the bots'.</summary>
        public static bool IsSimulated(long accountId) => _accounts.ContainsKey(accountId);

        /// <summary>
        /// A bot's character name: Jondobot-Aa for the first, Jondobot-Ab, ... Jondobot-Hr for the
        /// two hundredth -- letters, not digits, which the character naming rule refuses
        /// (CharacterNames): JondoBot-001 was turned down at creation, and no bot entered the world.
        /// </summary>
        internal static string NameOf(int number)
        {
            if (number > 10_000 && number <= 10_064)
            {
                // On-demand dungeon companions need recognizable player-like names, distinct
                // from the population's legacy Jondobot-XX accounts and stable across reuse.
                string[] first = { "Aelor", "Kaelis", "Lioren", "Mavren", "Nerys", "Orion", "Rylian", "Sylora",
                                   "Thalen", "Vaelis", "Ylaris", "Zerion", "Elion", "Faelis", "Lunor", "Velys" };
                string[] last = { "Aube", "Rune", "Sola", "Venn" };
                int index = number - 10_001;
                return first[index % first.Length] + "-" + last[index / first.Length];
            }
            int n = Math.Max(0, number - 1);
            string suffix = "";
            do { suffix = (char)('a' + n % 26) + suffix; n /= 26; } while (n > 0);
            suffix = suffix.PadLeft(2, 'a');
            return NamePrefix + char.ToUpperInvariant(suffix[0]) + suffix.Substring(1);
        }

        /// <summary>The name a bot's character was made under before (JondoBot-001), still its own.</summary>
        internal static string LegacyNameOf(int number) => $"{LegacyPrefix}{number:D3}";

        /// <summary>
        /// A socket to the server for a bot, its local port known before it connects: the server
        /// recognises the connection from its first line, and logs nothing of it
        /// (<see cref="IsBotSocket"/>). The port is let go with <see cref="Hangup"/>.
        /// </summary>
        internal static async Task<TcpClient> DialAsync(CancellationToken stop, bool managed = false)
        {
            var tcp = new TcpClient(new IPEndPoint(IPAddress.Loopback, 0)) { NoDelay = true };
            int port = ((IPEndPoint)tcp.Client.LocalEndPoint!).Port;
            _ports[port] = managed ? (byte)1 : (byte)0;
            try
            {
                await tcp.ConnectAsync(IPAddress.Loopback, TemporisHost.Ports.Game, stop);
                return tcp;
            }
            catch
            {
                Hangup(tcp, port);
                throw;
            }
        }

        /// <summary>Closes a bot's socket and forgets its port, which the system may give anybody next.</summary>
        internal static void Hangup(TcpClient? tcp, int port = 0)
        {
            try
            {
                if (port == 0 && tcp?.Client?.LocalEndPoint is IPEndPoint local) port = local.Port;
            }
            catch (ObjectDisposedException) { }
            try { tcp?.Close(); } catch { }
            if (port != 0) _ports.TryRemove(port, out _);
        }

        private static readonly object JournalLock = new();

        /// <summary>
        /// A line of the bots' own journal, logs/simulated_players.log: an errand done, a bot that
        /// broke. The window hears nothing of them; this is where to look when one misbehaves.
        /// </summary>
        internal static void Journal(string text)
        {
            lock (JournalLock)
            {
                try
                {
                    System.IO.File.AppendAllText(System.IO.Path.Combine(Jondo.Unity.Launcher.Paths.LogsDir, "simulated_players.log"),
                                                 $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
                }
                catch { }
            }
        }

        /// <summary>Whether these characters are all bots: what happens among them alone is not logged.</summary>
        internal static bool OnlyBots(IEnumerable<long> characters)
        {
            bool any = false;
            foreach (long character in characters)
            {
                any = true;
                if (SessionRegistry.FindByCharacter(character) is not { Quiet: true }) return false;
            }
            return any;
        }

        /// <summary>Whether the other end of a server socket is one of the bots'.</summary>
        internal static bool IsBotSocket(EndPoint? remote)
            => remote is IPEndPoint ip && IPAddress.IsLoopback(ip.Address) && _ports.ContainsKey(ip.Port);

        /// <summary>Only sockets created by this process for the optional population get its reserved capacity.</summary>
        internal static bool IsManagedBotSocket(EndPoint? remote)
            => remote is IPEndPoint ip && IPAddress.IsLoopback(ip.Address)
                && _ports.TryGetValue(ip.Port, out byte managed) && managed == 1;

        /// <summary>Starts them, if the settings say so. Called once the services are listening.</summary>
        public static void Start(ServerSettings settings)
        {
            lock (ManagedGate)
            {
                if (!settings.SimulatedPlayers || _stop != null || PlayerbotOptions != null) return;
                int most = Math.Clamp(settings.SimulatedPlayersMax, 1, Most);
                _stop = new CancellationTokenSource();
                var token = _stop.Token;
                Console.WriteLine($"[Bots] Simulated players on: up to {most} at once.");
                _legacyLoop = Task.Run(() => LiveAsync(most, token));
            }
        }

        /// <summary>Takes them all out of the world, on the way down.</summary>
        public static void Stop()
        {
            StopAllLobbyBots();
            Exception? failure = null;
            try { Volatile.Read(ref _managed)?.Dispose(); }
            catch (Exception ex) { failure = ex; }
            Dismiss();
            lock (ManagedGate) StopLegacyPopulation();
            if (failure != null) throw failure;
        }

        // Called under ManagedGate. Cancellation closes authentication/game sockets; ownership is
        // retained after a timeout so a second population cannot start against the same accounts.
        private static void StopLegacyPopulation()
        {
            var stop = _stop;
            stop?.Cancel();
            foreach (var bot in _legacyActors.Keys) bot.Disconnect();
            try { _legacyLoop?.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            catch (TimeoutException) { throw; }
            catch (Exception ex) { Journal("Legacy population drain: " + ex); }
            foreach (var bot in _legacyActors.Keys) bot.Disconnect();
            try { Task.WhenAll(_legacyActors.Values).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(); }
            catch (TimeoutException) { throw; }
            catch (Exception ex) { Journal("Legacy session drain: " + ex); }
            _legacyActors.Clear();
            _legacyLoop = null;
            foreach (var pair in _online.Where(p => !p.Value.IsPlayerbotManaged).ToArray()) _online.TryRemove(pair);
            _stop = null;
            stop?.Dispose();
        }

        /// <summary>
        /// The population: how many it wants drifts a step at a time between half the most and the
        /// most, and one bot comes in or leaves every few seconds until it is there.
        /// </summary>
        private static async Task LiveAsync(int most, CancellationToken token)
        {
            var dice = new Random();
            int fewest = Math.Max(1, (most + 1) / 2);
            int wanted = dice.Next(fewest, most + 1);
            int told = -1;
            var toldAt = DateTime.MinValue;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    foreach (var (number, gone) in _online.Where(b => b.Value.Finished).ToList())
                        _online.TryRemove(number, out _);

                    // Their own lines say nothing (ConsoleLogBuffer.QuietFromHere): a count, now and then.
                    if (_online.Count != told && DateTime.UtcNow - toldAt >= Summary)
                    {
                        told = _online.Count;
                        toldAt = DateTime.UtcNow;
                        Console.WriteLine($"[Bots] {told} simulated players in the world.");
                    }

                    if (dice.Next(8) == 0) wanted = Math.Clamp(wanted + dice.Next(-2, 3), fewest, most);

                    if (_online.Count < wanted)
                    {
                        var free = Enumerable.Range(1, most).Where(n => !_online.ContainsKey(n) && !_called.ContainsKey(n)).ToList();
                        if (free.Count > 0) Connect(free[dice.Next(free.Count)], token);
                    }
                    else if (_online.Count > wanted)
                    {
                        var staying = _online.Values.Where(b => !b.Leaving).ToList();
                        if (staying.Count > 0) staying[dice.Next(staying.Count)].LeaveSoon();
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Bots] The population tick failed: {ex.Message}");
                }

                try { await Task.Delay(TimeSpan.FromSeconds(dice.Next(2, 6)), token); }
                catch (OperationCanceledException) { return; }
            }
        }

        /// <summary>
        /// Bots called to stand on posts, one a cell and on as many maps as it takes, whatever the
        /// settings say: the ones the same caller had before are dismissed -- another's stay --, and
        /// the free numbers from the top down come in, each to its post (SimulatedPlayer.Post). What several characters must do together -- a gate's plates
        /// held while somebody pulls its lever -- can then be played with one person.
        /// </summary>
        /// <param name="orders">What else they are told: a quest, a trade, a fight to join.</param>
        /// <param name="caller">The character they are called for.</param>
        /// <returns>The names of the bots called, in the order of the posts.</returns>
        internal static List<string> Call(IReadOnlyList<(long Map, int Cell)> posts, PostOrders? orders = null, long caller = 0)
        {
            lock (_callers)
            {
                Dismiss(caller);
                var token = (_callers[caller] = new CancellationTokenSource()).Token;
                var names = new List<string>();
                // Numbers still on their way out of the world last: their old session would close the new one.
                var free = Enumerable.Range(1, Most).Reverse()
                    .Where(n => !_online.ContainsKey(n) && !_called.ContainsKey(n))
                    .OrderBy(n => SessionRegistry.FindByName(NameOf(n)) != null).ToList();
                foreach (var (post, number) in posts.Zip(free))
                {
                    long account = AccountOf(number);
                    if (account <= 0) break;
                    var bot = new SimulatedPlayer(number, account)
                        { Post = post, Orders = orders ?? new PostOrders(), Caller = caller };
                    _called[number] = bot;
                    _ = Task.Run(() => bot.RunAsync(token));
                    names.Add(NameOf(number));
                }
                Console.WriteLine($"[Bots] {names.Count} called to "
                    + string.Join(", ", posts.Take(names.Count).Select(p => $"{p.Map}:{p.Cell}")) + ".");
                return names;
            }
        }

        /// <summary>The called bots go: out of the world, as a player logs off.</summary>
        /// <param name="caller">Only the ones called for this character; all of them without it.</param>
        internal static int Dismiss(long? caller = null)
        {
            lock (_callers)
            {
                foreach (long key in _callers.Keys.Where(k => caller == null || k == caller).ToList())
                {
                    _callers[key].Cancel();
                    _callers.Remove(key);
                }
                int gone = 0;
                foreach (var (number, bot) in _called.Where(b => caller == null || b.Value.Caller == caller).ToList())
                {
                    bot.Disconnect();
                    _called.TryRemove(number, out _);
                    gone++;
                }
                return gone;
            }
        }

        /// <summary>The called bots' names, the way each was called to stand.</summary>
        internal static IEnumerable<(string Name, long Map, int Cell)> Called()
            => _called.OrderByDescending(b => b.Key).Select(b => (NameOf(b.Key), b.Value.Post?.Map ?? 0, b.Value.Post?.Cell ?? 0));

        /// <summary>Bot number <paramref name="number"/> comes in: its account, then its own connection.</summary>
        private static void Connect(int number, CancellationToken token)
        {
            if (token.IsCancellationRequested || PlayerbotOptions != null) return;
            long account = AccountOf(number);
            if (account <= 0) return;
            var bot = new SimulatedPlayer(number, account);
            if (token.IsCancellationRequested || PlayerbotOptions != null || !_online.TryAdd(number, bot)) return;
            var run = Task.Run(() => bot.RunAsync(token));
            _legacyActors[bot] = run;
            _ = run.ContinueWith(completed =>
            {
                _legacyActors.TryRemove(bot, out _);
                if (completed.IsFaulted) Journal("Legacy bot session failed: " + completed.Exception);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        /// <summary>
        /// The bot's account, made the first time: jondobot-NNN, a password nobody knows, and the
        /// bot's name as its nickname.
        /// </summary>
        internal static long AccountOf(int number)
        {
            string login = LoginPrefix + number.ToString("D3");
            long id = DatabaseManager.AccountIdOf(login);
            if (id <= 0)
            {
                string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
                if (!DatabaseManager.RegisterNewAccount(login, password, NameOf(number), "127.0.0.1", out string error))
                {
                    Console.WriteLine($"[Bots] The account of {NameOf(number)} could not be made: {error}");
                    return 0;
                }
                id = DatabaseManager.AccountIdOf(login);
            }
            if (id > 0) _accounts[id] = number;
            return id;
        }
    }
}
