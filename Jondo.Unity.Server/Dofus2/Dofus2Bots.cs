using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The simulated players of the 2.x world (<see cref="Dofus2Rules.SimulatedPlayers"/>), as the 3.x one has its own
/// (<see cref="Bots.SimulatedPlayers"/>): each has an account and a character, comes in through the server's own ports over
/// a socket of its own, and lives there by the client's messages (<see cref="Dofus2Bot"/>). How many are in drifts
/// between half of the operator's most and all of it. With the setting off nothing of this runs.
/// </summary>
internal static class Dofus2Bots
{
    private const string Tag = "bots";

    /// <summary>
    /// The family name of the simulated players of both worlds, with three letters here and two in the 3.x one: the 2.x
    /// rule wants three letters after the dash.
    /// </summary>
    public const string NamePrefix = "Jondobot-";

    private const string LoginPrefix = "jondobot207-";
    private const int NameLetters = 3;

    /// <summary>How long one that could not come in is left alone, and how long they have to go when they are sent away.</summary>
    private static readonly TimeSpan Setback = TimeSpan.FromMinutes(5), TimeToGo = TimeSpan.FromSeconds(8);

    /// <summary>How often the window hears how many are in, at most.</summary>
    private static readonly TimeSpan Summary = TimeSpan.FromMinutes(5);

    private static readonly object Gate = new();
    private static readonly ConcurrentDictionary<int, (Dofus2Bot Bot, Task Life)> Living = new();
    private static readonly ConcurrentDictionary<int, DateTime> Setbacks = new();
    private static readonly ConcurrentDictionary<int, byte> Ports = new();
    private static CancellationTokenSource? _stop;
    private static bool _open;

    private static int _fights, _won;

    /// <summary>One of them has come to the end of a fight.</summary>
    internal static void Fought(bool won)
    {
        Interlocked.Increment(ref _fights);
        if (won) Interlocked.Increment(ref _won);
    }

    /// <summary>How many are connected, or on their way in or out.</summary>
    public static int Count => Living.Count;

    /// <summary>Those that are playing, for the tests.</summary>
    internal static IReadOnlyList<Dofus2Bot> All => [.. Living.Values.Select(l => l.Bot)];

    /// <summary>The time between one coming or going and the next; the tests do not wait that long.</summary>
    internal static (TimeSpan Least, TimeSpan Most) Pace { get; set; } = (TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6));

    /// <summary>The time one of them takes between two things it does.</summary>
    internal static (TimeSpan Least, TimeSpan Most) Breath { get; set; } = (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(14));

    /// <summary>For the tests: what they do in place of what they would think of.</summary>
    internal static Func<Dofus2Bot, Dofus2Player, Task>? Orders { get; set; }

    internal static TimeSpan Between((TimeSpan Least, TimeSpan Most) times, Random dice) => times.Least + (times.Most - times.Least) * dice.NextDouble();

    // ----- on and off -----------------------------------------------------------------------------------------

    /// <summary>The ports are open: they come in if the operator wants them, now or whenever it is said.</summary>
    public static void Open()
    {
        lock (Gate)
        {
            if (_open) return;
            _open = true;
        }
        Dofus2Rules.Settings.Changed += _ => Refresh();
        Refresh();
    }

    /// <summary>Starts or ends them, as the settings now say.</summary>
    internal static void Refresh()
    {
        lock (Gate)
        {
            bool wanted = _open && !Program.IsShuttingDown && Dofus2Rules.Current.SimulatedPlayers;
            if (wanted == _stop is not null) return;
            if (!wanted)
            {
                _stop!.Cancel();
                _stop = null;
                Dofus2Log.Info(Tag, "simulated players off: they leave");
                return;
            }
            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            Setbacks.Clear();
            Dofus2Log.Info(Tag, $"simulated players on: up to {Dofus2Rules.Current.SimulatedPlayersMax} at once");
            // Not in the flow of whoever changed the setting: they outlive it.
            using (ExecutionContext.SuppressFlow()) _ = Task.Run(() => PopulateAsync(token));
        }
    }

    /// <summary>All of them out of the world and saved, on the server's way down.</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            _open = false;
            if (_stop is null && Living.IsEmpty) return;
            _stop?.Cancel();
            _stop = null;
        }
        int going = Living.Count;
        Task.WaitAll([.. Living.Values.Select(l => l.Life)], TimeToGo);
        Dofus2Log.Info(Tag, $"{going - Living.Count} of {going} simulated players out of the world; {_fights} fights of theirs, {_won} won");
    }

    private static async Task PopulateAsync(CancellationToken stop)
    {
        var dice = new Random();
        double share = 0.5 + dice.NextDouble() / 2;
        int told = 0;
        var toldAt = DateTime.UtcNow;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                // The most is read each time: a change of it counts from the next one on.
                int most = Dofus2Rules.Current.SimulatedPlayersMax;
                if (dice.Next(8) == 0) share = Math.Clamp(share + dice.NextDouble() / 4 - 0.125, 0.5, 1);
                int wanted = Math.Clamp((int)Math.Round(most * share), 1, most);
                if (Living.Count < wanted) ComeIn(most, dice, stop);
                var staying = Living.Values.Select(l => l.Bot).Where(b => !b.Leaving).OrderBy(_ => dice.Next()).ToList();
                // One goes when there are some too many, and all those over the most when it came down.
                foreach (var one in staying.Take(Math.Max(staying.Count - most, Math.Min(1, staying.Count - wanted)))) one.LeaveSoon();
                if (Living.Count != told && DateTime.UtcNow - toldAt >= Summary)
                {
                    (told, toldAt) = (Living.Count, DateTime.UtcNow);
                    Dofus2Log.Info(Tag, $"{told} simulated players in the world; {_fights} fights of theirs so far, {_won} won");
                }
            }
            catch (Exception ex) { Journal($"the population: {ex}"); }
            try { await Task.Delay(Between(Pace, dice), stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static void ComeIn(int most, Random dice, CancellationToken stop)
    {
        var free = Enumerable.Range(1, most).Where(n => !Living.ContainsKey(n) && Setbacks.GetValueOrDefault(n) < DateTime.UtcNow).ToList();
        if (free.Count == 0) return;
        int number = free[dice.Next(free.Count)];
        var bot = new Dofus2Bot(number);
        // It only begins once it is counted: its end takes it off the list.
        var begins = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var life = LiveAsync();
        if (!Living.TryAdd(number, (bot, life))) return;
        begins.SetResult();

        async Task LiveAsync()
        {
            await begins.Task;
            ConsoleLogBuffer.QuietFromHere();
            try
            {
                if (!await bot.LiveAsync(stop)) Setbacks[number] = DateTime.UtcNow + Setback;
            }
            catch (Exception ex)
            {
                Setbacks[number] = DateTime.UtcNow + Setback;
                Journal($"{NameOf(number)}: {ex}");
            }
            finally { Living.TryRemove(number, out _); }
        }
    }

    // ----- who they are ---------------------------------------------------------------------------------------

    /// <summary>Jondobot-Aaa for the first, Jondobot-Aab for the second... in letters, as the naming rule has it.</summary>
    internal static string NameOf(int number)
    {
        var letters = new char[NameLetters];
        for (int i = NameLetters - 1, rest = Math.Max(0, number - 1); i >= 0; i--, rest /= 26) letters[i] = (char)('a' + rest % 26);
        letters[0] = char.ToUpperInvariant(letters[0]);
        return NamePrefix + new string(letters);
    }

    /// <summary>The accounts of all those there may have been.</summary>
    internal static HashSet<long> Accounts() =>
        [.. Enumerable.Range(1, Dofus2Rules.MostSimulated).Select(number => DatabaseManager.AccountIdOf(LoginOf(number))).Where(id => id > 0)];

    private static string LoginOf(int number) => LoginPrefix + number.ToString("D3");

    /// <summary>Its account, made the first time with a password nobody knows; 0 when it cannot be made.</summary>
    internal static long AccountOf(int number)
    {
        string login = LoginOf(number);
        long id = DatabaseManager.AccountIdOf(login);
        if (id > 0) return id;
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        if (DatabaseManager.RegisterNewAccount(login, password, NameOf(number), "127.0.0.1", out string error)) return DatabaseManager.AccountIdOf(login);
        Journal($"the account of {NameOf(number)} could not be made: {error}");
        return 0;
    }

    /// <summary>A connection will come from that local port, and it is one of these.</summary>
    internal static void Expect(int port) => Ports[port] = 0;

    internal static void Forget(int port) => Ports.TryRemove(port, out _);

    internal static bool IsExpected(EndPoint? remote) =>
        remote is IPEndPoint ip && !Ports.IsEmpty && Ports.ContainsKey(ip.Port) && IPAddress.IsLoopback(ip.Address.MapToIPv4());

    // ----- their journal --------------------------------------------------------------------------------------

    /// <summary>The most lines a run of the server writes there: something that fails at every step must not fill the disk.</summary>
    private const int MostLines = 2000;
    private static readonly object JournalGate = new();
    private static int _lines;

    /// <summary>A line of logs/simulated_players_207.log, where to look when one of them misbehaves.</summary>
    internal static void Journal(string text)
    {
        if (Interlocked.Increment(ref _lines) > MostLines) return;
        lock (JournalGate)
        {
            try
            {
                File.AppendAllText(Path.Combine(Jondo.Unity.Launcher.Paths.LogsDir, "simulated_players_207.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Not worth a player's connection. */ }
        }
    }
}
