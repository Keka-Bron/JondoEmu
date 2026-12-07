using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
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
    public static class SimulatedPlayers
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
        private static volatile BotPopulationSettings? _management;

        internal static void Manage(BotPopulationSettings? settings) => _management = settings;

        internal static bool IsPaused(int slot) => _management is { } settings
            && (settings.Stopped || Array.IndexOf(settings.Paused, slot) >= 0);

        internal static bool IsManaged => _management is not null;

        internal static BotPresence[] Presence(BotPopulationSettings settings)
        {
            var bots = _online.ToArray().ToDictionary(pair => pair.Key, pair => pair.Value.Presence());
            foreach (int slot in settings.Paused)
                bots.TryAdd(slot, new(slot, NameOf(slot), null, null, "offline", true));
            return bots.Values.OrderBy(bot => bot.Slot).ToArray();
        }

        /// <summary>The bots called to a post (Call), by number, outside the population's coming and going.</summary>
        private static readonly ConcurrentDictionary<int, SimulatedPlayer> _called = new();
        private static CancellationTokenSource _dismissed = new();

        /// <summary>How often the window hears how many are in, at most.</summary>
        private static readonly TimeSpan Summary = TimeSpan.FromMinutes(5);

        /// <summary>How many are connected now.</summary>
        public static int Online => _online.Count;

        /// <summary>Whether an account is one of the bots'.</summary>
        public static bool IsSimulated(long accountId) => _accounts.ContainsKey(accountId);

        /// <summary>
        /// A bot's character name: Jondobot-Aa for the first, Jondobot-Ab, ... Jondobot-Hr for the
        /// two hundredth -- letters, not digits, which the character naming rule refuses
        /// (CharacterNames): JondoBot-001 was turned down at creation, and no bot entered the world.
        /// </summary>
        internal static string NameOf(int number)
        {
            int n = Math.Max(0, number - 1) % (26 * 26);
            return $"{NamePrefix}{(char)('A' + n / 26)}{(char)('a' + n % 26)}";
        }

        /// <summary>The name a bot's character was made under before (JondoBot-001), still its own.</summary>
        internal static string LegacyNameOf(int number) => $"{LegacyPrefix}{number:D3}";

        /// <summary>
        /// A socket to the server for a bot, its local port known before it connects: the server
        /// recognises the connection from its first line, and logs nothing of it
        /// (<see cref="IsBotSocket"/>). The port is let go with <see cref="Hangup"/>.
        /// </summary>
        internal static async Task<TcpClient> DialAsync(CancellationToken stop)
        {
            var tcp = new TcpClient(new IPEndPoint(IPAddress.Loopback, 0)) { NoDelay = true };
            int port = ((IPEndPoint)tcp.Client.LocalEndPoint!).Port;
            _ports[port] = 0;
            try
            {
                await tcp.ConnectAsync(IPAddress.Loopback, Program.gamePort, stop);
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

        /// <summary>Starts them, if the settings say so. Called once the services are listening.</summary>
        public static void Start(ServerSettings settings)
        {
            if (_stop != null || (!settings.SimulatedPlayers && _management is null)) return;
            int most = Math.Clamp(settings.SimulatedPlayersMax, 1, Most);
            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            Console.WriteLine($"[Bots] Simulated players on: up to {most} at once.");
            _ = Task.Run(() => LiveAsync(settings.SimulatedPlayers, most, token));
        }

        /// <summary>Takes them all out of the world, on the way down.</summary>
        public static void Stop()
        {
            Dismiss();
            var stop = Interlocked.Exchange(ref _stop, null);
            if (stop == null) return;
            stop.Cancel();
            foreach (var bot in _online.Values) bot.Disconnect();
            _online.Clear();
        }

        /// <summary>
        /// The population: how many it wants drifts a step at a time between half the most and the
        /// most, and one bot comes in or leaves every few seconds until it is there.
        /// </summary>
        private static async Task LiveAsync(bool legacyEnabled, int most, CancellationToken token)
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

                    var management = _management;
                    int target = management is null ? (legacyEnabled ? wanted : 0)
                        : management.Stopped ? 0 : management.Target;
                    if (_online.Count < target)
                    {
                        var free = Enumerable.Range(1, management is null ? most : Most)
                            .Where(n => !_online.ContainsKey(n) && !_called.ContainsKey(n)
                                && (management is null || Array.IndexOf(management.Paused, n) < 0))
                            .ToList();
                        if (free.Count > 0) Connect(free[dice.Next(free.Count)], token);
                    }
                    else if ((management is null ? _online.Count : _online.Values.Count(bot => !bot.Leaving)) > target)
                    {
                        var staying = _online.Values.Where(b => !b.Leaving).ToList();
                        if (management is { Stopped: false } && staying.Any(b => !b.Paused))
                            staying.RemoveAll(b => b.Paused);
                        if (management is { Stopped: true })
                            foreach (var bot in staying) bot.LeaveSoon();
                        else if (staying.Count > 0) staying[dice.Next(staying.Count)].LeaveSoon();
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
        /// Bots called to stand on cells of a map, one a cell, whatever the settings say: the ones
        /// called before are dismissed, and the free numbers from the top down come in, each to its
        /// post (SimulatedPlayer.Post). What several characters must do together -- a gate's plates
        /// held while somebody pulls its lever -- can then be played with one person.
        /// </summary>
        /// <returns>The names of the bots called, in the order of the cells.</returns>
        internal static List<string> Call(long map, IReadOnlyList<int> cells)
        {
            Dismiss();
            var token = _dismissed.Token;
            var names = new List<string>();
            int number = Most;
            foreach (int cell in cells)
            {
                while (number > 0 && _online.ContainsKey(number)) number--;
                if (number == 0) break;
                long account = AccountOf(number);
                if (account <= 0) break;
                var bot = new SimulatedPlayer(number, account) { Post = (map, cell) };
                _called[number] = bot;
                _ = Task.Run(() => bot.RunAsync(token));
                names.Add(NameOf(number));
                number--;
            }
            Console.WriteLine($"[Bots] {names.Count} called to {map}: cells {string.Join(", ", cells.Take(names.Count))}.");
            return names;
        }

        /// <summary>The called bots go: out of the world, as a player logs off.</summary>
        internal static int Dismiss()
        {
            var old = Interlocked.Exchange(ref _dismissed, new CancellationTokenSource());
            old.Cancel();
            int gone = 0;
            foreach (var bot in _called.Values) { bot.Disconnect(); gone++; }
            _called.Clear();
            return gone;
        }

        /// <summary>The called bots' names, the way each was called to stand.</summary>
        internal static IEnumerable<(string Name, long Map, int Cell)> Called()
            => _called.OrderByDescending(b => b.Key).Select(b => (NameOf(b.Key), b.Value.Post?.Map ?? 0, b.Value.Post?.Cell ?? 0));

        /// <summary>Bot number <paramref name="number"/> comes in: its account, then its own connection.</summary>
        private static void Connect(int number, CancellationToken token)
        {
            long account = AccountOf(number);
            if (account <= 0) return;
            var bot = new SimulatedPlayer(number, account);
            if (!_online.TryAdd(number, bot)) return;
            _ = Task.Run(() => bot.RunAsync(token));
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
