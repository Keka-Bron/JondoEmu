using System.Collections.Concurrent;
using DofusQoL.Core;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace DofusQoL.Modules.TeamHub;

/// <summary>
/// Non-invasive background watcher that monotonically syncs profession XP across all characters
/// and active Heroes of the same account, persists per-account ceilings in JSON, and sends
/// silent job + Pods updates without level-up pop-up spam or Harmony hooks.
/// </summary>
internal sealed class AccountJobsWatcher
{
    private sealed class AccountSyncState
    {
        public bool Bootstrapped { get; init; }
        public long StoreVersion { get; init; }
        public Dictionary<int, long> LastMax { get; init; } = new();
        public Dictionary<long, (GameSession Ref, bool HadStream)> SyncedSessions { get; init; } = new();
    }

    private readonly QoLSettings _settings;
    private readonly ServerBridge _bridge;
    private readonly TeamHubRepository _repo;
    private readonly AccountJobsStore _store;
    private readonly Action<string> _log;

    private readonly ConcurrentDictionary<long, AccountSyncState> _accountStates = new();
    private readonly ConcurrentDictionary<long, SemaphoreSlim> _accountLocks = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public AccountJobsWatcher(
        QoLSettings settings,
        ServerBridge bridge,
        TeamHubRepository repo,
        AccountJobsStore store,
        Action<string> log)
    {
        _settings = settings;
        _bridge = bridge;
        _repo = repo;
        _store = store;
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

    public void InvalidateAccount(long accountId)
    {
        if (accountId <= 0) return;
        _accountStates.TryRemove(accountId, out _);

        var master = _bridge.FindMasterSession(accountId);
        if (master != null)
        {
            long dbAcc = _bridge.AccountOf(master);
            if (dbAcc > 0)
                _accountStates.TryRemove(dbAcc, out _);
        }
    }

    public void OnSettingsChanged()
    {
        if (!_settings.Snapshot.EffectiveAccountWideJobs)
            _accountStates.Clear();
    }

    public async Task SyncAccountNowAsync(long accountId)
    {
        if (accountId <= 0 || !_settings.Snapshot.EffectiveAccountWideJobs || !_repo.GetAccountWideJobsEnabled(accountId))
            return;

        var acctLock = _accountLocks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
        if (!await acctLock.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false))
            return;

        try
        {
            InvalidateAccount(accountId);
            var master = _bridge.FindMasterSession(accountId);
            if (master != null)
                await SyncMasterAsync(master, forceBootstrap: true).ConfigureAwait(false);
        }
        finally
        {
            acctLock.Release();
        }
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(800));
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
                _log($"[AccountJobsWatcher] Tick warning: {ex.Message}");
            }
        }
    }

    private async Task TickAsync()
    {
        if (!_settings.Snapshot.EffectiveAccountWideJobs)
        {
            _accountStates.Clear();
            return;
        }

        var masters = new List<GameSession>();
        foreach (var session in SessionRegistry.InWorld())
        {
            if (session.Stream == null || !session.HasCharacter || session.CharacterId <= 0 || session.AccountId <= 0)
                continue;
            masters.Add(session);
        }

        foreach (var master in masters)
        {
            long accountId = master.AccountId;
            if (!_repo.GetAccountWideJobsEnabled(accountId))
            {
                InvalidateAccount(accountId);
                continue;
            }

            var acctLock = _accountLocks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
            if (!acctLock.Wait(0))
                continue;

            try
            {
                await SyncMasterAsync(master, forceBootstrap: false).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log($"[AccountJobsWatcher] Sync failed for account {accountId}: {ex.Message}");
            }
            finally
            {
                acctLock.Release();
            }
        }
    }

    private async Task SyncMasterAsync(GameSession master, bool forceBootstrap)
    {
        if (!master.IsInWorld || !master.HasCharacter || master.Stream == null)
            return;

        long accountId = master.AccountId;
        long dbAccountId = _bridge.AccountOf(master);
        if (dbAccountId <= 0) dbAccountId = accountId;

        if (!forceBootstrap && _accountStates.TryGetValue(dbAccountId, out var cached) && cached.Bootstrapped)
        {
            if (cached.StoreVersion == _store.GetAccountVersion(dbAccountId)
                && IsFastPathClean(master, dbAccountId, cached))
            {
                return;
            }
        }

        if (!_bridge.TryAcquireTurn(master, TimeSpan.FromMilliseconds(250), out var turn))
            return;

        using (turn)
        {
            if (!master.IsInWorld || !master.HasCharacter || master.Stream == null)
                return;

            var members = GetSameAccountMembers(master, dbAccountId);
            if (members.Count == 0)
                return;

            bool hasPrev = _accountStates.TryGetValue(dbAccountId, out var prevState) && prevState.Bootstrapped;
            bool needDbScan = forceBootstrap || !hasPrev;

            long cap = JobExperience.Floor(JobExperience.MaxLevel);
            var observedMax = new Dictionary<int, long>();

            if (hasPrev && prevState != null)
            {
                foreach (var (jobId, xp) in prevState.LastMax)
                    FoldMax(observedMax, jobId, xp, cap);
            }

            foreach (var (jobId, xp) in _store.GetSnapshot(dbAccountId))
                FoldMax(observedMax, jobId, xp, cap);

            foreach (var member in members)
            {
                foreach (var (jobId, xp) in SnapshotSessionJobs(member.Session))
                    FoldMax(observedMax, jobId, xp, cap);
            }

            bool hasRaisedJobs = false;
            foreach (var (jobId, xp) in observedMax)
            {
                if (prevState == null || !prevState.LastMax.TryGetValue(jobId, out long prevXp) || xp > prevXp)
                {
                    hasRaisedJobs = true;
                    break;
                }
            }

            List<DbCharacter>? dbChars = null;
            if (needDbScan || hasRaisedJobs)
            {
                dbChars = DatabaseManager.GetCharactersByAccountId(dbAccountId, master.ServerId);
                if (needDbScan)
                {
                    foreach (var dbChar in dbChars)
                    {
                        var charJobs = DatabaseManager.LoadJobExperience(dbChar.Id);
                        foreach (var (jobId, xp) in charJobs)
                            FoldMax(observedMax, jobId, xp, cap);
                    }
                }
            }

            var accountMax = _store.MergeAndPersist(dbAccountId, observedMax, out _);

            var changedJobIds = new List<int>();
            foreach (var (jobId, maxXp) in accountMax)
            {
                if (prevState == null || !prevState.LastMax.TryGetValue(jobId, out long prevXp) || maxXp > prevXp)
                    changedJobIds.Add(jobId);
            }

            foreach (var member in members)
            {
                var session = member.Session;
                bool memberUpdated = false;

                foreach (var (jobId, maxXp) in accountMax)
                {
                    if (maxXp <= 0 || jobId == WorkshopHandler.BaseJob)
                        continue;

                    long curXp = session.State.Jobs.TryGetValue(jobId, out var existing) ? existing.Experience : 0L;
                    if (curXp < maxXp)
                    {
                        if (existing != null)
                            existing.Experience = maxXp;
                        else
                            session.State.Jobs[jobId] = new JobExperience.Progress { JobId = jobId, Experience = maxXp };

                        DatabaseManager.SaveJobExperience(session.CharacterId, jobId, maxXp);
                        memberUpdated = true;
                    }
                }

                if (memberUpdated && session.Stream != null)
                    await _bridge.SendSilentJobsAndPodsRefreshAsync(session).ConfigureAwait(false);
            }

            if (dbChars != null && accountMax.Count > 0)
            {
                var liveIds = new HashSet<long>(members.Count);
                foreach (var m in members)
                    liveIds.Add(m.Session.CharacterId);

                foreach (var dbChar in dbChars)
                {
                    if (liveIds.Contains(dbChar.Id))
                        continue;

                    var charJobs = DatabaseManager.LoadJobExperience(dbChar.Id);
                    if (needDbScan)
                    {
                        foreach (var (jobId, maxXp) in accountMax)
                        {
                            if (maxXp <= 0 || jobId == WorkshopHandler.BaseJob)
                                continue;
                            if (!charJobs.TryGetValue(jobId, out long curXp) || curXp < maxXp)
                                DatabaseManager.SaveJobExperience(dbChar.Id, jobId, maxXp);
                        }
                    }
                    else
                    {
                        foreach (int jobId in changedJobIds)
                        {
                            if (!accountMax.TryGetValue(jobId, out long maxXp) || maxXp <= 0 || jobId == WorkshopHandler.BaseJob)
                                continue;
                            if (!charJobs.TryGetValue(jobId, out long curXp) || curXp < maxXp)
                                DatabaseManager.SaveJobExperience(dbChar.Id, jobId, maxXp);
                        }
                    }
                }
            }

            var synced = new Dictionary<long, (GameSession Ref, bool HadStream)>(members.Count);
            foreach (var m in members)
                synced[m.Session.CharacterId] = (m.Session, m.Session.Stream != null);

            _accountStates[dbAccountId] = new AccountSyncState
            {
                Bootstrapped = true,
                StoreVersion = _store.GetAccountVersion(dbAccountId),
                LastMax = accountMax,
                SyncedSessions = synced
            };
        }
    }

    private List<TeamMemberSession> GetSameAccountMembers(GameSession master, long dbAccountId)
    {
        var raw = _bridge.GetTeamMembers(master);
        var filtered = new List<TeamMemberSession>(raw.Count);
        foreach (var m in raw)
        {
            if (m.Session.CharacterId <= 0) continue;
            long memberDbAcc = _bridge.AccountOf(m.Session);
            if (memberDbAcc == dbAccountId || (memberDbAcc <= 0 && m.Session.AccountId == master.AccountId))
                filtered.Add(m);
        }
        return filtered;
    }

    private bool IsFastPathClean(GameSession master, long dbAccountId, AccountSyncState cached)
    {
        var members = GetSameAccountMembers(master, dbAccountId);
        if (members.Count == 0 || members.Count != cached.SyncedSessions.Count)
            return false;

        foreach (var m in members)
        {
            long charId = m.Session.CharacterId;
            if (!cached.SyncedSessions.TryGetValue(charId, out var prev))
                return false;
            if (!ReferenceEquals(prev.Ref, m.Session) || prev.HadStream != (m.Session.Stream != null))
                return false;

            if (!TryCheckSessionJobsMatch(m.Session, cached.LastMax))
                return false;
        }

        return true;
    }

    private static bool TryCheckSessionJobsMatch(GameSession session, Dictionary<int, long> lastMax)
    {
        try
        {
            foreach (var kv in session.State.Jobs)
            {
                int jobId = kv.Key;
                if (jobId <= 0 || jobId == WorkshopHandler.BaseJob)
                    continue;

                long xp = kv.Value?.Experience ?? 0L;
                if (xp <= 0)
                {
                    if (lastMax.TryGetValue(jobId, out long expected) && expected > 0)
                        return false;
                    continue;
                }

                if (!lastMax.TryGetValue(jobId, out long prevXp) || xp != prevXp)
                    return false;
            }

            foreach (var (jobId, expectedXp) in lastMax)
            {
                if (expectedXp <= 0 || jobId == WorkshopHandler.BaseJob)
                    continue;
                if (!session.State.Jobs.TryGetValue(jobId, out var progress) || progress.Experience < expectedXp)
                    return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Dictionary<int, long> SnapshotSessionJobs(GameSession session)
    {
        var result = new Dictionary<int, long>();
        foreach (var kv in session.State.Jobs)
        {
            int jobId = kv.Key;
            long xp = kv.Value?.Experience ?? 0L;
            if (jobId > 0 && jobId != WorkshopHandler.BaseJob && xp > 0)
                result[jobId] = xp;
        }
        return result;
    }

    private static void FoldMax(Dictionary<int, long> target, int jobId, long rawXp, long cap)
    {
        if (jobId <= 0 || jobId == WorkshopHandler.BaseJob || rawXp <= 0)
            return;

        long clamped = Math.Min(rawXp, cap);
        if (!target.TryGetValue(jobId, out long existing) || clamped > existing)
            target[jobId] = clamped;
    }
}
