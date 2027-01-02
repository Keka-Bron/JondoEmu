using System.Reflection;
using DofusQoL.Core;
using DofusQoL.Modules.TeamHub;
using Jondo.Unity.Server.Managers;

namespace DofusQoL.Modules.UniversalWorkbench;

/// <summary>
/// Non-invasive runtime interceptor for the Haven Bag lottery machine (<see cref="Lottery.Gfx"/>).
/// Publishes a copy-on-write dictionary to <see cref="InteractiveMessages"/> so clicking the lottery
/// machine inside any Haven Bag records a character-scoped <see cref="PuzzleMarks"/> trigger instead
/// of rolling <see cref="Jondo.Unity.Server.Handlers.LotteryHandler.DrawAsync"/>, and restores
/// original entries cleanly on disable, hot-reload, or shutdown.
/// </summary>
internal sealed class UniversalWorkbenchManager
{
    public const string TriggerMarkKey = "dofus_qol:universal_workbench";
    private const int TriggerTtlSeconds = 30;

    private static readonly FieldInfo? InteractiveMessagesByElementField =
        typeof(InteractiveMessages).GetField("_byElement", BindingFlags.Static | BindingFlags.NonPublic);

    private readonly QoLSettings _settings;
    private readonly TeamHubRepository _repo;
    private readonly Action<string> _log;
    private readonly object _gate = new();

    private readonly Dictionary<(long Map, int Element), InteractiveMessages.Said?> _originals = new();
    private readonly HashSet<(long Map, int Element)> _injectedKeys = new();

    public bool IsActive { get; private set; }

    public UniversalWorkbenchManager(QoLSettings settings, TeamHubRepository repo, Action<string> log)
    {
        _settings = settings;
        _repo = repo;
        _log = log;
    }

    public void SyncFromSettings()
    {
        bool shouldEnable = _settings.Snapshot.EffectiveUniversalWorkbench && _repo.GetStoredUniversalWorkbenchDefault();
        Apply(shouldEnable);
    }

    public void RestoreAll()
    {
        Apply(false);
    }

    public void Apply(bool enable)
    {
        lock (_gate)
        {
            if (InteractiveMessagesByElementField == null)
            {
                _log("[UniversalWorkbench] InteractiveMessages._byElement field not found; interception unavailable.");
                IsActive = false;
                return;
            }

            try
            {
                InteractiveMessages.Load();
            }
            catch
            {
                // World/content may not be initialized in isolated unit tests.
            }

            if (InteractiveMessagesByElementField.GetValue(null) is not Dictionary<(long Map, int Element), InteractiveMessages.Said> current)
            {
                current = new Dictionary<(long Map, int Element), InteractiveMessages.Said>();
            }

            var next = new Dictionary<(long Map, int Element), InteractiveMessages.Said>(current);

            if (enable)
            {
                var targetMaps = new HashSet<long>();
                try
                {
                    foreach (int theme in Merkasako.Themes)
                    {
                        long mapId = Merkasako.MapOfTheme(theme);
                        if (mapId > 0 && Merkasako.IsHavenBag(mapId))
                            targetMaps.Add(mapId);
                    }
                    foreach (long mapId in Interactives.MapIds)
                    {
                        if (mapId > 0 && Merkasako.IsHavenBag(mapId))
                            targetMaps.Add(mapId);
                    }
                }
                catch
                {
                    // Fallback gracefully if Interactives/Merkasako aren't loaded yet.
                }

                var interceptor = BuildInterceptorSaid();
                int patchedCount = 0;

                foreach (long mapId in targetMaps)
                {
                    var lottery = Lottery.Of(mapId);
                    if (lottery.Id == 0)
                        continue;

                    var key = (mapId, lottery.Id);
                    if (!_originals.ContainsKey(key))
                    {
                        _originals[key] = current.TryGetValue(key, out var existing) ? existing : null;
                    }

                    next[key] = interceptor;
                    _injectedKeys.Add(key);
                    patchedCount++;
                }

                InteractiveMessagesByElementField.SetValue(null, next);
                bool changed = !IsActive;
                IsActive = true;
                if (changed || patchedCount > 0)
                    _log($"[UniversalWorkbench] Enabled: intercepted lottery machine on {patchedCount} Haven Bag map(s).");
            }
            else
            {
                int restoredCount = 0;
                foreach (var key in _injectedKeys)
                {
                    if (_originals.TryGetValue(key, out var original) && original != null)
                        next[key] = original;
                    else
                        next.Remove(key);
                    restoredCount++;
                }

                _injectedKeys.Clear();
                InteractiveMessagesByElementField.SetValue(null, next);
                bool changed = IsActive;
                IsActive = false;
                if (changed || restoredCount > 0)
                    _log($"[UniversalWorkbench] Disabled: restored {restoredCount} Haven Bag map(s).");
            }
        }
    }

    public bool TryConsumeTrigger(long characterId)
    {
        if (characterId <= 0)
            return false;

        if (!PuzzleMarks.Has(characterId, TriggerMarkKey, DateTimeOffset.UtcNow))
            return false;

        PuzzleMarks.Clear(characterId, TriggerMarkKey);
        return true;
    }

    private static InteractiveMessages.Said BuildInterceptorSaid()
    {
        return new InteractiveMessages.Said(
            Message: 0,
            ToMap: 0,
            ToCell: 0,
            Opens: 0,
            OpensCell: 0,
            OpensState: 0,
            Frees: Array.Empty<int>(),
            Params: Array.Empty<string>(),
            Blocks: Array.Empty<int>(),
            ClosesAfter: 0,
            Skill: Lottery.Skill)
        {
            Cases =
            [
                new PuzzleCase
                {
                    Mark = [TriggerMarkKey],
                    For = TriggerTtlSeconds
                }
            ]
        };
    }
}
