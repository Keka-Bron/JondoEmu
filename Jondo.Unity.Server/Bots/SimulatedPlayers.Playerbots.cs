using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Bots;

public static partial class SimulatedPlayers
{
    private static readonly object ManagedGate = new();
    private static ManagedPopulation? _managed;
    internal static PlayerbotPopulationOptions? PlayerbotOptions => Volatile.Read(ref _managed)?.Options;
    internal static IPlayerbotDirector? PlayerbotDirector => Volatile.Read(ref _managed)?.Director;
    internal static IReadOnlyList<SimulatedPlayer> ManagedBotsSnapshot()
        => _online.Values.Where(b => b.IsPlayerbotManaged && !b.Finished).ToArray();
    internal static SimulatedPlayer? ManagedBot(long character)
        => _online.Values.FirstOrDefault(b => b.IsPlayerbotManaged && b.CharacterId == character && !b.Finished);

    internal static IDisposable StartManagedPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director)
    {
        CheckPopulation(options);
        ArgumentNullException.ThrowIfNull(director);
        lock (ManagedGate)
        {
            if (_managed != null) throw new InvalidOperationException("A Playerbots population already owns the simulated sessions.");
            // The old simulator and the mod must never drive the same character at the same time.
            StopLegacyPopulation();
            var population = new ManagedPopulation(options, director);
            Volatile.Write(ref _managed, population);
            population.Start();
            return population;
        }
    }

    internal static void UpdateManagedPopulation(PlayerbotPopulationOptions options)
    {
        CheckPopulation(options);
        lock (ManagedGate)
        {
            if (_managed == null) throw new InvalidOperationException("Playerbots is not running.");
            _managed.Configure(options);
        }
    }

    private static void CheckPopulation(PlayerbotPopulationOptions o)
    {
        if (o.Population is < 1 or > PlayerbotPopulationOptions.MaximumPopulation
            || o.ConcurrentActivities is < 1 or > 256 || o.DecisionsPerSecond is < 1 or > 500
            || o.SpawnIntervalMilliseconds is < 100 or > 60_000
            || o.InitialMinimumLevel is < 1 or > 200 || o.InitialMaximumLevel < o.InitialMinimumLevel || o.InitialMaximumLevel > 200)
            throw new ArgumentOutOfRangeException(nameof(o), "Invalid Playerbots population or work budget.");
    }

    internal static PlayerbotPopulationStatus ManagedStatus(int details)
    {
        var population = Volatile.Read(ref _managed);
        if (population == null) return new(false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, []);
        return population.Status(details);
    }

    internal static bool NearPlayer(long map) => Volatile.Read(ref _managed)?.NearPlayer(map) == true;
    internal static IDisposable? TryManagedWork(bool priority)
        => Volatile.Read(ref _managed)?.TryWork(priority);
    internal static bool TryReserveAutonomousFight(int number)
        => Volatile.Read(ref _managed)?.TryReserveFight(number) == true;
    internal static void ReleaseAutonomousFight(int number)
        => Volatile.Read(ref _managed)?.ReleaseFight(number);
    internal static void DecisionTime(double milliseconds)
        => Volatile.Read(ref _managed)?.SetDecisionTime(milliseconds);
    internal static void ManagedActivityFailed() => Volatile.Read(ref _managed)?.ActivityFailed();

    private static readonly ConcurrentDictionary<string, DateTime> _failureJournaled = new();

    /// <summary>
    /// A managed bot's failure in the journal: the exception's message without its stack, and one
    /// line per kind a minute. Hundreds of bots retrying the same broken errand must not fill the disk.
    /// </summary>
    internal static void JournalFailure(string kind, string who, Exception ex)
    {
        var now = DateTime.UtcNow;
        var last = _failureJournaled.GetOrAdd(kind, DateTime.MinValue);
        if (now - last < TimeSpan.FromMinutes(1) || !_failureJournaled.TryUpdate(kind, now, last)) return;
        var shown = ex is AggregateException aggregate ? aggregate.GetBaseException() : ex;
        Journal($"{who}: {kind}: {shown.GetType().Name}: {shown.Message}");
    }

    private sealed class ManagedPopulation : IDisposable
    {
        private readonly CancellationTokenSource _cancel = new();
        private readonly object _budgetGate = new();
        private readonly HashSet<int> _fightReservations = new();
        private readonly ConcurrentDictionary<SimulatedPlayer, Task> _actors = new();
        private readonly PlayerbotWorkBudget _work;
        private readonly TaskCompletionSource<bool> _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task? _shutdown;
        private Exception? _shutdownFailure;
        private PlayerbotPopulationOptions _options;
        private HashSet<long> _humanMaps = new();
        private Task? _loop;
        private int _disposed;
        private long _failures;
        private double _lastDecisionMs;
        internal PlayerbotPopulationOptions Options => Volatile.Read(ref _options);
        internal IPlayerbotDirector Director { get; }

        internal ManagedPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director)
        {
            _options = options;
            Director = director;
            _work = new(options.DecisionsPerSecond, options.ConcurrentActivities);
        }

        internal void Start() => _loop = Task.Run(PopulationLoopAsync);
        internal void Configure(PlayerbotPopulationOptions options)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            _work.Configure(options.DecisionsPerSecond, options.ConcurrentActivities);
            Volatile.Write(ref _options, options);
        }
        internal bool NearPlayer(long map) => Volatile.Read(ref _humanMaps).Contains(map);
        internal void SetDecisionTime(double ms) => Volatile.Write(ref _lastDecisionMs, ms);
        internal void ActivityFailed() => Interlocked.Increment(ref _failures);

        internal IDisposable? TryWork(bool priority) => _work.TryAcquire(priority);

        internal bool TryReserveFight(int number)
        {
            lock (_budgetGate)
            {
                if (_disposed != 0) return false;
                if (_fightReservations.Contains(number)) return true;
                if (_fightReservations.Count >= Options.AutonomousFights) return false;
                return _fightReservations.Add(number);
            }
        }

        internal void ReleaseFight(int number) { lock (_budgetGate) _fightReservations.Remove(number); }

        private async Task PopulationLoopAsync()
        {
            var stop = _cancel.Token;
            int cursor = 0;
            var retryAfter = new Dictionary<int, DateTime>();
            var refreshAt = DateTime.MinValue;
            var reserveAt = DateTime.MinValue;
            var nextErrorLog = DateTime.MinValue;
            ConsoleLogBuffer.QuietFromHere();
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var now = DateTime.UtcNow;
                    var o = Options;
                    try
                    {
                        foreach (var pair in _online.Where(p => p.Value.Finished).ToArray())
                            if (_online.TryRemove(pair))
                            {
                                retryAfter[pair.Key] = now.AddSeconds(10 + pair.Key % 31);
                                ReleaseFight(pair.Key);
                            }
                        // Keep a human group intact when reducing the population at runtime.
                        foreach (var pair in _online.Where(p => p.Key > o.Population && !p.Value.HasPartyCommitment))
                            pair.Value.LeaveSoon();

                        if (now >= refreshAt)
                        {
                            Volatile.Write(ref _humanMaps, SessionRegistry.All()
                                .Where(s => s.IsInWorld && !IsSimulated(s.AccountId)).Select(s => s.MapId).ToHashSet());
                            refreshAt = now.AddSeconds(2);
                        }
                        if (_online.Count < o.Population)
                        {
                            for (int inspected = 0; inspected < o.Population; inspected++)
                            {
                                cursor = cursor % o.Population + 1;
                                if (_online.ContainsKey(cursor) || _called.ContainsKey(cursor)
                                    || retryAfter.TryGetValue(cursor, out var retry) && retry > now) continue;
                                long account = AccountOf(cursor);
                                if (account <= 0) { retryAfter[cursor] = now.AddMinutes(1); break; }
                                var bot = new SimulatedPlayer(cursor, account) { IsPlayerbotManaged = true };
                                if (_online.TryAdd(cursor, bot))
                                {
                                    var run = Task.Run(() => bot.RunAsync(stop));
                                    _actors[bot] = run;
                                    _ = run.ContinueWith(completed =>
                                    {
                                        _actors.TryRemove(bot, out _);
                                        if (completed.IsFaulted) JournalFailure("session", NameOf(bot.Number), completed.Exception!);
                                    }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                                }
                                break; // Stagger DB writes and connection handshakes.
                            }
                        }
                        if (now >= reserveAt)
                        {
                            reserveAt = now.AddSeconds(2);
                            await PlayerbotDungeonReserve.TickAsync(o, stop);
                        }
                    }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref _failures);
                        if (now >= nextErrorLog)
                        {
                            Journal("Playerbots population tick deferred: " + ex);
                            nextErrorLog = now.AddMinutes(1);
                        }
                        await Task.Delay(1_000, stop);
                    }
                    await Task.Delay(o.SpawnIntervalMilliseconds, stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { Journal("Playerbots population stopped: " + ex); Interlocked.Increment(ref _failures); }
        }

        internal PlayerbotPopulationStatus Status(int maximumDetails)
        {
            var bots = ManagedBotsSnapshot();
            int inWorld = 0, fighting = 0, grouped = 0;
            foreach (var b in bots)
            {
                var session = b.Session;
                if (session?.IsInWorld == true) inWorld++;
                if (session?.State.IsInFight == true) fighting++;
                if (b.HasPartyCommitment) grouped++;
            }
            return new(_disposed == 0, Options.Population, bots.Count, inWorld, fighting, grouped,
                _work.Busy, _work.Admitted, _work.Deferred,
                Interlocked.Read(ref _failures), Volatile.Read(ref _lastDecisionMs),
                bots.OrderBy(b => b.Number).Take(Math.Clamp(maximumDetails, 0, 100)).Select(b => b.ReadPlayerbotStatus()).ToArray());
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _work.Dispose();
                _cancel.Cancel();
                foreach (var bot in _actors.Keys) bot.Disconnect();
                _shutdown = DrainAsync();
            }
            // A slow handler must not freeze the settings window indefinitely. The drain remains
            // observed and this population retains ownership until it completes, blocking re-entry.
            if (!_drained.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult())
                throw new InvalidOperationException("Playerbots shutdown failed.", _shutdownFailure);
        }

        private async Task DrainAsync()
        {
            try
            {
                try { if (_loop != null) await _loop.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Journal("Playerbots population drain: " + ex); }

                // The loop can have added a last actor just as cancellation arrived.
                foreach (var bot in _actors.Keys) bot.Disconnect();
                try { await Task.WhenAll(_actors.Values).ConfigureAwait(false); }
                catch (Exception ex) { Journal("Playerbots session drain: " + ex); }
                _actors.Clear();
                try { PlayerbotDungeonReserve.Shutdown(); }
                catch (Exception ex) { Journal("Playerbots reserve shutdown: " + ex); }
                lock (ManagedGate)
                {
                    if (ReferenceEquals(_managed, this))
                    {
                        foreach (var pair in _online.Where(p => p.Value.IsPlayerbotManaged).ToArray())
                            _online.TryRemove(pair);
                        Volatile.Write(ref _managed, null);
                    }
                }
                _cancel.Dispose();
                if (Program.Ready) SimulatedPlayers.Start(ServerSettings.Current);
                _drained.TrySetResult(true);
            }
            catch (Exception ex)
            {
                // Preserve the ownership barrier on unexpected cleanup failures.
                Journal("Playerbots shutdown failed: " + ex);
                _shutdownFailure = ex;
                _drained.TrySetResult(false);
            }
        }
    }
}
