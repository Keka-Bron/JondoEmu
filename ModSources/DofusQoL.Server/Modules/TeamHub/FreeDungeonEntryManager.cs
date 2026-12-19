using System.Reflection;
using DofusQoL.Core;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;

namespace DofusQoL.Modules.TeamHub;

/// <summary>
/// Runtime manager for Free and Unlimited Dungeon Entry (<c>FreeDungeonEntry</c>).
/// Captures original in-memory dungeon admission rules (<see cref="DungeonManager.Dungeon.Required"/>,
/// <see cref="DungeonManager.Dungeon.OnKeyring"/>, and written <see cref="DialogueChoice.Criterion"/>
/// <c>PO=&lt;key&gt;</c> checks) and toggles them cleanly on hot-reload, in-game switch, or shutdown
/// without altering <c>Jondo.Unity.Server</c> or <c>world.db</c>.
/// </summary>
internal sealed class FreeDungeonEntryManager
{
    private sealed record DungeonSnapshot(
        DungeonManager.Dungeon Instance,
        (int Item, int Count)[] Required,
        bool OnKeyring,
        bool KeepKeyring);

    private static readonly FieldInfo? NpcDialoguesStoreField =
        typeof(NpcDialogues).GetField("_dialogues", BindingFlags.Static | BindingFlags.NonPublic);

    private static readonly FieldInfo? DialogueChoiceCriterionField =
        typeof(DialogueChoice).GetField("<Criterion>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly QoLSettings _settings;
    private readonly TeamHubRepository _repo;
    private readonly Action<string> _log;
    private readonly object _gate = new();

    private readonly Dictionary<int, DungeonSnapshot> _dungeonSnapshots = new();
    private readonly Dictionary<DialogueChoice, string> _dialogueCriteriaSnapshots = new();
    private readonly HashSet<int> _knownKeyItems = new();

    public bool IsActive { get; private set; }

    public FreeDungeonEntryManager(QoLSettings settings, TeamHubRepository repo, Action<string> log)
    {
        _settings = settings;
        _repo = repo;
        _log = log;
    }

    public void SyncFromSettings()
    {
        bool shouldEnable = _settings.Snapshot.EffectiveFreeDungeonEntry && _repo.GetStoredFreeDungeonEntryDefault();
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
            var dialogues = LoadWrittenDialogues();
            var doorChoices = EnumerateDoorChoices(dialogues);
            ApplyToCollectionInternal(
                DungeonManager.All.Values,
                doorChoices,
                enable,
                dungeon => RequiresKeepingKeyring(dungeon, dialogues));
        }
    }

    /// <summary>
    /// Deterministic entry point usable both by live execution and by unit tests in <c>VerifyQoL</c>.
    /// </summary>
    internal void ApplyToCollection(
        IEnumerable<DungeonManager.Dungeon> dungeons,
        IEnumerable<DialogueChoice>? doorChoices,
        bool enable,
        Func<DungeonManager.Dungeon, bool>? keepKeyringPredicate = null)
    {
        lock (_gate)
        {
            ApplyToCollectionInternal(dungeons, doorChoices, enable, keepKeyringPredicate);
        }
    }

    private void ApplyToCollectionInternal(
        IEnumerable<DungeonManager.Dungeon> dungeons,
        IEnumerable<DialogueChoice>? doorChoices,
        bool enable,
        Func<DungeonManager.Dungeon, bool>? keepKeyringPredicate)
    {
        var liveDungeons = new List<DungeonManager.Dungeon>();

        // 1. Capture baseline snapshots BEFORE mutating anything.
        foreach (var dungeon in dungeons)
        {
            if (dungeon == null || (dungeon.Authored && !dungeon.KeepsADoor))
                continue;

            liveDungeons.Add(dungeon);

            if (!_dungeonSnapshots.TryGetValue(dungeon.Id, out var existing)
                || !ReferenceEquals(existing.Instance, dungeon))
            {
                bool keepKeyring = keepKeyringPredicate?.Invoke(dungeon) ?? false;
                var reqCopy = dungeon.Required.ToArray();
                _dungeonSnapshots[dungeon.Id] = new DungeonSnapshot(dungeon, reqCopy, dungeon.OnKeyring, keepKeyring);
                foreach (var (item, _) in reqCopy)
                {
                    if (item > 0)
                        _knownKeyItems.Add(item);
                }
            }
        }

        // 2. Apply or restore dungeon Required / OnKeyring state.
        int patchedDungeons = 0;
        if (enable)
        {
            foreach (var dungeon in liveDungeons)
            {
                if (!_dungeonSnapshots.TryGetValue(dungeon.Id, out var snap))
                    continue;

                if (dungeon.Required.Count > 0)
                {
                    dungeon.Required.Clear();
                    patchedDungeons++;
                }

                if (!snap.KeepKeyring && dungeon.OnKeyring)
                {
                    dungeon.OnKeyring = false;
                }
            }
        }
        else
        {
            foreach (var snap in _dungeonSnapshots.Values)
            {
                if (!snap.Instance.Required.SequenceEqual(snap.Required))
                {
                    snap.Instance.Required.Clear();
                    snap.Instance.Required.AddRange(snap.Required);
                    patchedDungeons++;
                }

                snap.Instance.OnKeyring = snap.OnKeyring;
            }
        }

        // 3. Apply or restore written DialogueChoice PO=<key> criteria on "door": "key" replies.
        int patchedChoices = 0;
        if (enable)
        {
            if (doorChoices != null && DialogueChoiceCriterionField != null)
            {
                foreach (var choice in doorChoices)
                {
                    if (choice == null
                        || !string.Equals(choice.Door, DialogueChoice.KeyDoor, StringComparison.Ordinal))
                        continue;

                    string baseline = _dialogueCriteriaSnapshots.TryGetValue(choice, out var saved)
                        ? saved
                        : choice.Criterion;

                    if (string.IsNullOrWhiteSpace(baseline))
                        continue;

                    string stripped = StripKeyCriteria(baseline, _knownKeyItems);
                    if (string.Equals(stripped, baseline, StringComparison.Ordinal))
                        continue;

                    _dialogueCriteriaSnapshots.TryAdd(choice, baseline);
                    if (!string.Equals(choice.Criterion, stripped, StringComparison.Ordinal))
                    {
                        DialogueChoiceCriterionField.SetValue(choice, stripped);
                        patchedChoices++;
                    }
                }
            }
        }
        else
        {
            if (DialogueChoiceCriterionField != null)
            {
                foreach (var (choice, original) in _dialogueCriteriaSnapshots)
                {
                    if (!string.Equals(choice.Criterion, original, StringComparison.Ordinal))
                    {
                        DialogueChoiceCriterionField.SetValue(choice, original);
                        patchedChoices++;
                    }
                }
            }
            _dialogueCriteriaSnapshots.Clear();
        }

        bool stateChanged = IsActive != enable;
        IsActive = enable;
        if (stateChanged || patchedDungeons > 0 || patchedChoices > 0)
        {
            _log($"[FreeDungeonEntry] {(enable ? "Enabled" : "Disabled")}: {(enable ? "patched" : "restored")} {patchedDungeons} dungeon(s), {patchedChoices} written door choice(s).");
        }
    }

    internal static string StripKeyCriteria(string criterion, IReadOnlySet<int> keyItemIds)
    {
        if (string.IsNullOrWhiteSpace(criterion) || keyItemIds.Count == 0)
            return criterion ?? "";

        var parts = criterion.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var kept = new List<string>(parts.Length);

        foreach (string part in parts)
        {
            if (IsKeyItemClause(part, keyItemIds))
                continue;
            kept.Add(part);
        }

        return kept.Count == 0 ? "" : string.Join('&', kept);
    }

    private static bool IsKeyItemClause(string clause, IReadOnlySet<int> keyItemIds)
    {
        if (clause.Length < 4 || clause.Contains('|'))
            return false;

        if (!clause.StartsWith("PO=", StringComparison.OrdinalIgnoreCase))
            return false;

        ReadOnlySpan<char> rest = clause.AsSpan(3).Trim();
        int commaIdx = rest.IndexOf(',');
        if (commaIdx >= 0)
            rest = rest.Slice(0, commaIdx);

        return int.TryParse(rest, out int itemId) && keyItemIds.Contains(itemId);
    }

    private static IReadOnlyList<NpcDialogue> LoadWrittenDialogues()
    {
        try
        {
            NpcDialogues.Load();
            if (NpcDialoguesStoreField?.GetValue(null) is ContentStore<NpcDialogueKey, NpcDialogue> store)
                return store.Rows.Select(row => row.Value.Value).ToList();
        }
        catch
        {
            // Content files may not be loaded in isolated unit tests.
        }
        return Array.Empty<NpcDialogue>();
    }

    private static IEnumerable<DialogueChoice> EnumerateDoorChoices(IReadOnlyList<NpcDialogue> dialogues)
    {
        foreach (var dialogue in dialogues)
        {
            foreach (var line in dialogue.Lines)
            {
                foreach (var choice in line.Choices)
                {
                    if (string.Equals(choice.Door, DialogueChoice.KeyDoor, StringComparison.Ordinal))
                        yield return choice;
                }
            }
        }
    }

    private static bool RequiresKeepingKeyring(DungeonManager.Dungeon dungeon, IReadOnlyList<NpcDialogue> dialogues)
    {
        long entranceMapId = dungeon.EntranceMapId;
        if (entranceMapId <= 0)
            return false;

        var npcsOnMap = Npcs.Of(entranceMapId);
        foreach (var spawn in npcsOnMap)
        {
            var door = DungeonDoor.For(spawn.NpcId);
            if (door.Key == 0 && door.Keyring != 0)
                return true;
        }

        var npcIdsOnMap = new HashSet<int>(npcsOnMap.Select(s => s.NpcId));
        foreach (var dialogue in dialogues)
        {
            bool appliesToMap = dialogue.MapId == entranceMapId
                || (dialogue.MapId == NpcDialogueKey.AnyMap && npcIdsOnMap.Contains(dialogue.NpcId));
            if (!appliesToMap)
                continue;

            bool hasKeyringDoor = false;
            bool hasKeyDoor = false;
            foreach (var line in dialogue.Lines)
            {
                foreach (var choice in line.Choices)
                {
                    if (string.Equals(choice.Door, DialogueChoice.KeyringDoor, StringComparison.Ordinal))
                        hasKeyringDoor = true;
                    else if (string.Equals(choice.Door, DialogueChoice.KeyDoor, StringComparison.Ordinal))
                        hasKeyDoor = true;
                }
            }

            if (hasKeyringDoor && !hasKeyDoor)
                return true;
        }

        return false;
    }
}
