using System.Text.Json;

namespace DofusQoL.Core;

internal sealed record QoLFeatureFlags(
    long Version,
    bool Enabled,
    bool MultiHeroInventory,
    bool ItemLock,
    bool GatherItems,
    bool SendToHero,
    bool UnifiedMarket,
    bool TeamLootBatchSell,
    bool ItemCrusher,
    bool RuneVault,
    bool RemoteBank,
    bool QuickTravel,
    bool TeamUtilities,
    bool DungeonSkip,
    bool FreeDungeonEntry,
    bool UniversalWorkbench = true,
    bool AccountWideJobs = true)
{
    public bool EffectiveMultiHeroInventory => Enabled && MultiHeroInventory;
    public bool EffectiveItemLock => EffectiveMultiHeroInventory && ItemLock;
    public bool EffectiveGatherItems => EffectiveMultiHeroInventory && GatherItems;
    public bool EffectiveSendToHero => EffectiveMultiHeroInventory && SendToHero;
    public bool EffectiveUnifiedMarket => Enabled && UnifiedMarket;
    public bool EffectiveTeamLootBatchSell => EffectiveUnifiedMarket && TeamLootBatchSell;
    public bool EffectiveItemCrusher => Enabled && ItemCrusher;
    public bool EffectiveRuneVault => Enabled && RuneVault;
    public bool EffectiveRemoteBank => Enabled && RemoteBank;
    public bool EffectiveQuickTravel => Enabled && QuickTravel;
    public bool EffectiveTeamUtilities => Enabled && TeamUtilities;
    public bool EffectiveDungeonSkip => Enabled && DungeonSkip;
    public bool EffectiveFreeDungeonEntry => Enabled && FreeDungeonEntry;
    public bool EffectiveUniversalWorkbench => Enabled && UniversalWorkbench;
    public bool EffectiveAccountWideJobs => Enabled && AccountWideJobs;

    public object ToWirePayload() => new
    {
        version = Version,
        enabled = Enabled,
        multiHeroInventory = EffectiveMultiHeroInventory,
        itemLock = EffectiveItemLock,
        gatherItems = EffectiveGatherItems,
        sendToHero = EffectiveSendToHero,
        unifiedMarket = EffectiveUnifiedMarket,
        teamLootBatchSell = EffectiveTeamLootBatchSell,
        itemCrusher = EffectiveItemCrusher,
        runeVault = EffectiveRuneVault,
        remoteBank = EffectiveRemoteBank,
        quickTravel = EffectiveQuickTravel,
        teamUtilities = EffectiveTeamUtilities,
        dungeonSkip = EffectiveDungeonSkip,
        freeDungeonEntry = EffectiveFreeDungeonEntry,
        universalWorkbench = EffectiveUniversalWorkbench,
        accountWideJobs = EffectiveAccountWideJobs
    };
}

/// <summary>
/// Thread-safe feature flags store supporting hot-reload via IServerMod.ApplySettings.
/// </summary>
internal sealed class QoLSettings
{
    private readonly object _gate = new();
    private QoLFeatureFlags _current = new(
        Version: 1,
        Enabled: true,
        MultiHeroInventory: true,
        ItemLock: true,
        GatherItems: true,
        SendToHero: true,
        UnifiedMarket: true,
        TeamLootBatchSell: true,
        ItemCrusher: true,
        RuneVault: true,
        RemoteBank: true,
        QuickTravel: true,
        TeamUtilities: true,
        DungeonSkip: true,
        FreeDungeonEntry: true,
        UniversalWorkbench: true,
        AccountWideJobs: true);

    public QoLFeatureFlags Snapshot
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    public bool Apply(JsonElement settings)
    {
        lock (_gate)
        {
            bool enabled = ReadBool(settings, "Enabled", _current.Enabled);
            bool multiHero = ReadBool(settings, "MultiHeroInventory", _current.MultiHeroInventory);
            bool itemLock = ReadBool(settings, "ItemLock", _current.ItemLock);
            bool gather = ReadBool(settings, "GatherItems", _current.GatherItems);
            bool sendTo = ReadBool(settings, "SendToHero", _current.SendToHero);
            bool unifiedMarket = ReadBool(settings, "UnifiedMarket", _current.UnifiedMarket);
            bool teamLootBatch = ReadBool(settings, "TeamLootBatchSell", _current.TeamLootBatchSell);
            bool itemCrusher = ReadBool(settings, "ItemCrusher", _current.ItemCrusher);
            bool runeVault = ReadBool(settings, "RuneVault", _current.RuneVault);
            bool remoteBank = ReadBool(settings, "RemoteBank", _current.RemoteBank);
            bool quickTravel = ReadBool(settings, "QuickTravel", _current.QuickTravel);
            bool teamUtilities = ReadBool(settings, "TeamUtilities", _current.TeamUtilities);
            bool dungeonSkip = ReadBool(settings, "DungeonSkip", _current.DungeonSkip);
            bool freeDungeonEntry = ReadBool(settings, "FreeDungeonEntry", _current.FreeDungeonEntry);
            bool universalWorkbench = ReadBool(settings, "UniversalWorkbench", _current.UniversalWorkbench);
            bool accountWideJobs = ReadBool(settings, "AccountWideJobs", _current.AccountWideJobs);

            bool changed = enabled != _current.Enabled
                           || multiHero != _current.MultiHeroInventory
                           || itemLock != _current.ItemLock
                           || gather != _current.GatherItems
                           || sendTo != _current.SendToHero
                           || unifiedMarket != _current.UnifiedMarket
                           || teamLootBatch != _current.TeamLootBatchSell
                           || itemCrusher != _current.ItemCrusher
                           || runeVault != _current.RuneVault
                           || remoteBank != _current.RemoteBank
                           || quickTravel != _current.QuickTravel
                           || teamUtilities != _current.TeamUtilities
                           || dungeonSkip != _current.DungeonSkip
                           || freeDungeonEntry != _current.FreeDungeonEntry
                           || universalWorkbench != _current.UniversalWorkbench
                           || accountWideJobs != _current.AccountWideJobs;

            long nextVersion = changed ? _current.Version + 1 : _current.Version;
            _current = new QoLFeatureFlags(
                Version: nextVersion,
                Enabled: enabled,
                MultiHeroInventory: multiHero,
                ItemLock: itemLock,
                GatherItems: gather,
                SendToHero: sendTo,
                UnifiedMarket: unifiedMarket,
                TeamLootBatchSell: teamLootBatch,
                ItemCrusher: itemCrusher,
                RuneVault: runeVault,
                RemoteBank: remoteBank,
                QuickTravel: quickTravel,
                TeamUtilities: teamUtilities,
                DungeonSkip: dungeonSkip,
                FreeDungeonEntry: freeDungeonEntry,
                UniversalWorkbench: universalWorkbench,
                AccountWideJobs: accountWideJobs);
            return changed;
        }
    }

    private static bool ReadBool(JsonElement obj, string key, bool fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object) return fallback;
        if (!obj.TryGetProperty(key, out var val)) return fallback;
        return val.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback
        };
    }
}
