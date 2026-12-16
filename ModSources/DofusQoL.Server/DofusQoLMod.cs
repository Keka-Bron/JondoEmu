using System.Collections.Concurrent;
using System.Text.Json;
using DofusQoL.Core;
using DofusQoL.Modules.CrusherAndVault;
using DofusQoL.Modules.MultiHeroInventory;
using DofusQoL.Modules.TeamHub;
using DofusQoL.Modules.UnifiedMarket;
using DofusQoL.Modules.UniversalWorkbench;
using Jondo.Unity.ServerMods;

namespace DofusQoL;

public sealed class DofusQoLMod : IServerMod
{
    private readonly ConcurrentDictionary<long, string> _accountLanguages = new();
    private IServerModHost? _host;
    private QoLSettings? _settings;
    private QoLStorage? _storage;
    private ServerBridge? _bridge;
    private LockRepository? _locks;
    private MultiHeroInventoryService? _inventoryService;
    private UnifiedMarketService? _marketService;
    private RuneVaultRepository? _runeVault;
    private CrusherAndVaultService? _crusherAndVaultService;
    private TeamHubRepository? _teamHubRepo;
    private FreeDungeonEntryManager? _freeDungeonEntry;
    private TeamHubService? _teamHubService;
    private AutoHealWatcher? _autoHealWatcher;
    private AccountJobsStore? _accountJobsStore;
    private AccountJobsWatcher? _accountJobsWatcher;
    private DungeonSkipInterceptor? _dungeonSkip;
    private UniversalWorkbenchManager? _universalWorkbenchManager;
    private UniversalWorkbenchService? _universalWorkbenchService;

    public void Initialize(IServerModHost host)
    {
        _host = host;
        _settings = new QoLSettings();
        _settings.Apply(host.Settings);

        _storage = new QoLStorage(host.DataDirectory);
        _bridge = new ServerBridge(host);

        // Stage 1 module: Multi-Hero Inventory
        _locks = new LockRepository(_storage);
        _inventoryService = new MultiHeroInventoryService(_settings, _bridge, _locks, host.Log);

        // Stage 2 module: Unified Market + Dynamic Economy Integration
        _marketService = new UnifiedMarketService(_settings, _bridge, _locks, host.Log);

        // Stage 3 module: Item Crusher + Shared Rune Vault
        _runeVault = new RuneVaultRepository(_storage);
        _crusherAndVaultService = new CrusherAndVaultService(_settings, _bridge, _locks, _runeVault, host.Log);

        // Stage 4 module: Team Hub (Remote Bank, Quick Travel, Almanax & Consumable Auto-Heal + Dungeon Skip + Free Dungeon Entry)
        _teamHubRepo = new TeamHubRepository(_storage);
        _freeDungeonEntry = new FreeDungeonEntryManager(_settings, _teamHubRepo, host.Log);
        _universalWorkbenchManager = new UniversalWorkbenchManager(_settings, _teamHubRepo, host.Log);
        _universalWorkbenchService = new UniversalWorkbenchService(_settings, _bridge, _teamHubRepo, _universalWorkbenchManager, host.Log);
        _accountJobsStore = new AccountJobsStore(host.DataDirectory, host.Log);
        _accountJobsWatcher = new AccountJobsWatcher(_settings, _bridge, _teamHubRepo, _accountJobsStore, host.Log);
        _teamHubService = new TeamHubService(_settings, _bridge, _locks, _teamHubRepo, _freeDungeonEntry, _universalWorkbenchManager, _accountJobsWatcher, host.Log);
        _autoHealWatcher = new AutoHealWatcher(_settings, _teamHubRepo, _teamHubService, host.Log);
        host.RegisterCleanup(() =>
        {
            _autoHealWatcher?.Stop();
            _accountJobsWatcher?.Stop();
            _freeDungeonEntry?.RestoreAll();
            _universalWorkbenchManager?.RestoreAll();
        });

        _dungeonSkip = new DungeonSkipInterceptor(
            _settings,
            _bridge,
            _teamHubRepo,
            acc => _accountLanguages.TryGetValue(acc, out var lang) ? lang : null,
            host.Log);
        host.RegisterHook<IPlayerActivityPolicy>(_dungeonSkip);

        // Core config endpoint (always active while mod package is loaded so hot-reload toggles propagate)
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "config", req =>
        {
            if (req.AccountId > 0)
            {
                string lang = QoLProtocol.ReadString(req.Body, "lang").Trim().ToLowerInvariant();
                if (lang is "pt" or "en" or "fr" or "es")
                    _accountLanguages[req.AccountId] = lang;
            }

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = _settings.Snapshot.ToWirePayload()
            });
        });

        MultiHeroInventoryRoutes.Register(host, _inventoryService);
        UnifiedMarketRoutes.Register(host, _marketService);
        CrusherAndVaultRoutes.Register(host, _crusherAndVaultService);
        TeamHubRoutes.Register(host, _teamHubService);
        UniversalWorkbenchRoutes.Register(host, _universalWorkbenchService);

        var flags = _settings.Snapshot;
        host.Log($"Initialized (v1.0.0). Enabled={flags.Enabled}, MultiHeroInventory={flags.EffectiveMultiHeroInventory}, ItemLock={flags.EffectiveItemLock}, GatherItems={flags.EffectiveGatherItems}, SendToHero={flags.EffectiveSendToHero}, UnifiedMarket={flags.EffectiveUnifiedMarket}, TeamLootBatchSell={flags.EffectiveTeamLootBatchSell}, ItemCrusher={flags.EffectiveItemCrusher}, RuneVault={flags.EffectiveRuneVault}, RemoteBank={flags.EffectiveRemoteBank}, QuickTravel={flags.EffectiveQuickTravel}, TeamUtilities={flags.EffectiveTeamUtilities}, DungeonSkip={flags.EffectiveDungeonSkip}, FreeDungeonEntry={flags.EffectiveFreeDungeonEntry}, UniversalWorkbench={flags.EffectiveUniversalWorkbench}, AccountWideJobs={flags.EffectiveAccountWideJobs}.");
    }

    public void StartGameplay()
    {
        _autoHealWatcher?.Start();
        _accountJobsWatcher?.Start();
        _freeDungeonEntry?.SyncFromSettings();
        _universalWorkbenchManager?.SyncFromSettings();
    }

    public bool ApplySettings(JsonElement settings)
    {
        if (_settings == null) return false;
        _settings.Apply(settings);
        _accountJobsWatcher?.OnSettingsChanged();
        _freeDungeonEntry?.SyncFromSettings();
        _universalWorkbenchManager?.SyncFromSettings();
        var flags = _settings.Snapshot;
        _host?.Log($"Settings hot-reloaded (v{flags.Version}): Enabled={flags.Enabled}, MultiHeroInventory={flags.EffectiveMultiHeroInventory}, ItemLock={flags.EffectiveItemLock}, GatherItems={flags.EffectiveGatherItems}, SendToHero={flags.EffectiveSendToHero}, UnifiedMarket={flags.EffectiveUnifiedMarket}, TeamLootBatchSell={flags.EffectiveTeamLootBatchSell}, ItemCrusher={flags.EffectiveItemCrusher}, RuneVault={flags.EffectiveRuneVault}, RemoteBank={flags.EffectiveRemoteBank}, QuickTravel={flags.EffectiveQuickTravel}, TeamUtilities={flags.EffectiveTeamUtilities}, DungeonSkip={flags.EffectiveDungeonSkip}, FreeDungeonEntry={flags.EffectiveFreeDungeonEntry}, UniversalWorkbench={flags.EffectiveUniversalWorkbench}, AccountWideJobs={flags.EffectiveAccountWideJobs}.");
        return true;
    }

    public void Shutdown()
    {
        _autoHealWatcher?.Stop();
        _accountJobsWatcher?.Stop();
        _freeDungeonEntry?.RestoreAll();
        _universalWorkbenchManager?.RestoreAll();
        _host?.Log("Shutdown complete.");
    }
}
