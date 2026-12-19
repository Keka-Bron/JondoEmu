using System.Collections.Concurrent;
using DofusQoL.Core;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace DofusQoL.Modules.TeamHub;

/// <summary>
/// Non-invasive background watcher that detects post-combat transitions for online masters
/// and triggers consumable-based team healing when TeamUtilities and account AutoHeal are active.
/// Never touches FightHandler.cs or world.db directly.
/// </summary>
internal sealed class AutoHealWatcher
{
    private readonly QoLSettings _settings;
    private readonly TeamHubRepository _repo;
    private readonly TeamHubService _service;
    private readonly Action<string> _log;

    private readonly ConcurrentDictionary<long, bool> _wasInFight = new();
    private readonly ConcurrentDictionary<long, DateTime> _pendingHealAt = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public AutoHealWatcher(
        QoLSettings settings,
        TeamHubRepository repo,
        TeamHubService service,
        Action<string> log)
    {
        _settings = settings;
        _repo = repo;
        _service = service;
        _log = log;
    }

    public void Start()
    {
        if (_loopTask != null) return;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _loopTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts?.Dispose();
        _cts = null;
        _loopTask = null;
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1200));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await timer.WaitForNextTickAsync(ct).ConfigureAwait(false);
                await TickAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log($"[AutoHealWatcher] Tick warning: {ex.Message}");
            }
        }
    }

    private async Task TickAsync()
    {
        if (!_settings.Snapshot.EffectiveTeamUtilities)
        {
            _pendingHealAt.Clear();
            return;
        }

        var now = DateTime.UtcNow;
        var seenAccounts = new HashSet<long>();

        foreach (var session in SessionRegistry.InWorld())
        {
            if (session.Stream == null || !session.HasCharacter || session.CharacterId <= 0 || session.AccountId <= 0)
                continue;

            long accountId = session.AccountId;
            seenAccounts.Add(accountId);
            bool inFight = session.State.IsInFight || session.State.FightId != 0;
            bool prev = _wasInFight.TryGetValue(session.CharacterId, out bool p) && p;
            _wasInFight[session.CharacterId] = inFight;

            if (inFight)
            {
                _pendingHealAt.TryRemove(accountId, out _);
            }
            else if (prev)
            {
                // Small delay so FightHandler finishes settlement and RestingLife.Set before healing
                _pendingHealAt[accountId] = now.AddMilliseconds(600);
            }
        }

        foreach (var kv in _pendingHealAt.ToArray())
        {
            if (!seenAccounts.Contains(kv.Key))
            {
                _pendingHealAt.TryRemove(kv.Key, out _);
                continue;
            }

            if (now < kv.Value)
                continue;

            _pendingHealAt.TryRemove(kv.Key, out _);
            if (!_repo.GetAutoHealEnabled(kv.Key))
                continue;

            try
            {
                await _service.HealTeamWithLeaderConsumablesAsync(kv.Key, isAutomatic: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log($"[AutoHealWatcher] Heal failed for account {kv.Key}: {ex.Message}");
            }
        }
    }
}
