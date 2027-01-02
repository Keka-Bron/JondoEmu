using System.Text.Json;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace DofusQoL.Modules.TeamHub;

/// <summary>
/// Persists monotonic per-account profession XP ceilings (AccountId -> JobId -> MaxExperience)
/// in mods/data/dofus-qol/account_jobs.json so progress is preserved even if characters are deleted.
/// </summary>
internal sealed class AccountJobsStore
{
    private sealed class StoreFileDto
    {
        public int Version { get; set; } = 1;
        public Dictionary<long, Dictionary<int, long>> Accounts { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private readonly Dictionary<long, Dictionary<int, long>> _accounts = new();
    private readonly Dictionary<long, long> _versions = new();

    public AccountJobsStore(string dataDirectory, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("Data directory cannot be empty.", nameof(dataDirectory));

        Directory.CreateDirectory(dataDirectory);
        _filePath = Path.Combine(dataDirectory, "account_jobs.json");
        _log = log;
        LoadFromDisk();
    }

    public long GetAccountVersion(long accountId)
    {
        if (accountId <= 0) return 0;
        lock (_gate)
            return _versions.TryGetValue(accountId, out long v) ? v : 0;
    }

    public Dictionary<int, long> GetSnapshot(long accountId)
    {
        if (accountId <= 0) return new Dictionary<int, long>();
        lock (_gate)
        {
            return _accounts.TryGetValue(accountId, out var jobs)
                ? new Dictionary<int, long>(jobs)
                : new Dictionary<int, long>();
        }
    }

    public Dictionary<int, long> MergeAndPersist(
        long accountId,
        IReadOnlyDictionary<int, long> observedMax,
        out bool persistedNewCeiling)
    {
        persistedNewCeiling = false;
        if (accountId <= 0) return new Dictionary<int, long>();

        long cap = JobExperience.Floor(JobExperience.MaxLevel);

        lock (_gate)
        {
            if (!_accounts.TryGetValue(accountId, out var stored))
            {
                stored = new Dictionary<int, long>();
                _accounts[accountId] = stored;
            }

            foreach (var (jobId, rawXp) in observedMax)
            {
                if (jobId <= 0 || jobId == WorkshopHandler.BaseJob || rawXp <= 0)
                    continue;

                long clamped = Math.Min(rawXp, cap);
                if (!stored.TryGetValue(jobId, out long existing) || clamped > existing)
                {
                    stored[jobId] = clamped;
                    persistedNewCeiling = true;
                }
            }

            if (persistedNewCeiling)
            {
                _versions[accountId] = _versions.TryGetValue(accountId, out long v) ? v + 1 : 1;
                SaveToDiskLocked();
            }

            return new Dictionary<int, long>(stored);
        }
    }

    private void LoadFromDisk()
    {
        if (!File.Exists(_filePath)) return;

        long cap = JobExperience.Floor(JobExperience.MaxLevel);
        try
        {
            string json = File.ReadAllText(_filePath);
            if (string.IsNullOrWhiteSpace(json)) return;

            var dto = JsonSerializer.Deserialize<StoreFileDto>(json);
            if (dto?.Accounts == null) return;

            lock (_gate)
            {
                foreach (var (accountId, rawJobs) in dto.Accounts)
                {
                    if (accountId <= 0 || rawJobs == null) continue;
                    var clean = new Dictionary<int, long>();
                    foreach (var (jobId, rawXp) in rawJobs)
                    {
                        if (jobId <= 0 || jobId == WorkshopHandler.BaseJob || rawXp <= 0)
                            continue;
                        long clamped = Math.Min(rawXp, cap);
                        if (!clean.TryGetValue(jobId, out long existing) || clamped > existing)
                            clean[jobId] = clamped;
                    }

                    if (clean.Count > 0)
                    {
                        _accounts[accountId] = clean;
                        _versions[accountId] = 1;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log($"[AccountJobsStore] Failed reading '{_filePath}': {ex.Message}");
        }
    }

    private void SaveToDiskLocked()
    {
        try
        {
            var dto = new StoreFileDto
            {
                Version = 1,
                Accounts = _accounts
                    .Where(kv => kv.Key > 0 && kv.Value.Count > 0)
                    .OrderBy(kv => kv.Key)
                    .ToDictionary(
                        kv => kv.Key,
                        kv => kv.Value
                            .OrderBy(j => j.Key)
                            .ToDictionary(j => j.Key, j => j.Value))
            };

            string json = JsonSerializer.Serialize(dto, JsonOptions);
            string tmpPath = _filePath + ".tmp";
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, _filePath, overwrite: true);
        }
        catch (Exception ex)
        {
            _log($"[AccountJobsStore] Failed writing '{_filePath}': {ex.Message}");
        }
    }
}
