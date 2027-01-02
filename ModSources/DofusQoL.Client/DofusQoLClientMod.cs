using System;
using System.Text.Json;
using System.Threading.Tasks;
using DofusQoL.Client.Core;
using DofusQoL.Client.Modules.CrusherAndVault;
using DofusQoL.Client.Modules.MultiHeroInventory;
using DofusQoL.Client.Modules.TeamHub;
using DofusQoL.Client.Modules.UnifiedMarket;
using DofusQoL.Client.Modules.UniversalWorkbench;
using MelonLoader;

[assembly: MelonInfo(typeof(DofusQoL.Client.DofusQoLClientMod), "Dofus QoL", "1.0.0", "Nemesis")]
[assembly: MelonGame("Ankama", "Dofus")]

namespace DofusQoL.Client
{
    public sealed class DofusQoLClientMod : MelonMod
    {
        private QoLApiClient _api;
        private FeatureFlagsState _flags;
        private InputAndEscapeGuard _inputGuard;
        private QoLMainWindow _mainWindow;
        private UniversalWorkbenchModal _workbenchModal;
        private HudIntegration _hud;
        private MultiHeroInventoryView _inventoryView;
        private UnifiedMarketView _marketView;
        private CrusherAndVaultView _crusherView;
        private TeamHubView _teamHubView;

        private bool _configPolling;
        private float _nextConfigPoll;
        private bool _workbenchPolling;
        private float _nextWorkbenchPoll;
        private bool _inHavenBag;
        private float _nextHudScan;

        public override void OnInitializeMelon()
        {
            LocalizationService.EnsureInitialized();

            string token = (Environment.GetEnvironmentVariable("JONDO_PLAYER_TOKEN")
                            ?? Environment.GetEnvironmentVariable("JONDO_CONTROL_TOKEN")
                            ?? "").Trim();

            _api = new QoLApiClient(token);
            _flags = new FeatureFlagsState();

            _inventoryView = new MultiHeroInventoryView(_api, _flags);
            _marketView = new UnifiedMarketView(_api, _flags);
            _crusherView = new CrusherAndVaultView(_api, _flags);
            _teamHubView = new TeamHubView(_api, _flags);
            _inputGuard = new InputAndEscapeGuard(
                getProtectedElement: () =>
                {
                    if (_workbenchModal != null && _workbenchModal.IsOpen)
                        return _workbenchModal.WindowElement;
                    return _mainWindow != null && _mainWindow.IsOpen ? _mainWindow.WindowElement : null;
                },
                isDragActive: () => _inventoryView != null && _inventoryView.IsDragActive,
                onToggleShortcut: () => _mainWindow?.Toggle(),
                onEscapePressed: () =>
                {
                    if (_workbenchModal != null && _workbenchModal.IsOpen)
                    {
                        _workbenchModal.Close();
                        return;
                    }
                    _mainWindow?.Close();
                });

            _workbenchModal = new UniversalWorkbenchModal(_api, _inputGuard);
            _mainWindow = new QoLMainWindow(_flags, _inputGuard);
            _mainWindow.RegisterModule(_inventoryView);
            _mainWindow.RegisterModule(_marketView);
            _mainWindow.RegisterModule(_crusherView);
            _mainWindow.RegisterModule(_teamHubView);

            _hud = new HudIntegration(_flags, () => _mainWindow?.Toggle());
            _flags.Changed += () =>
            {
                if (!_flags.Enabled || !_flags.UniversalWorkbench)
                    _workbenchModal?.Close();
                _mainWindow?.OnFlagsChanged();
                _hud?.Tick();
            };

            if (_api.HasToken)
            {
                _inputGuard.InstallKeyHook();
                PollConfig();
                LoggerInstance.Msg("[DofusQoL 1.0.0] Initialized.");
            }
            else
            {
                _flags.ResetToUnavailable();
                LoggerInstance.Msg("[DofusQoL 1.0.0] No session token from launcher: plugin inactive.");
            }
        }

        public override void OnUpdate()
        {
            if (_api == null || !_api.HasToken) return;

            _api.DrainUnityQueue();

            float now = UnityEngine.Time.unscaledTime;
            if (now >= _nextConfigPoll && !_configPolling)
            {
                _nextConfigPoll = now + 8f;
                PollConfig();
            }

            if (_flags.Enabled && _flags.UniversalWorkbench)
            {
                if (now >= _nextWorkbenchPoll && !_workbenchPolling)
                {
                    float interval = _inHavenBag || (_workbenchModal != null && _workbenchModal.IsOpen) ? 0.25f : 2.5f;
                    _nextWorkbenchPoll = now + interval;
                    PollWorkbench();
                }
            }
            else if (_workbenchModal != null && _workbenchModal.IsOpen)
            {
                _workbenchModal.Close();
            }

            if (now >= _nextHudScan)
            {
                _nextHudScan = now + 1f;
                _hud.Tick();
            }

            bool anyWindowOpen = _mainWindow.IsOpen || (_workbenchModal != null && _workbenchModal.IsOpen);
            _inputGuard.Tick(anyWindowOpen);
            _mainWindow.Tick(now);
            _workbenchModal?.Tick();
        }

        private void PollWorkbench()
        {
            if (_workbenchPolling) return;
            _workbenchPolling = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("workbench/poll");
                _api.EnqueueUnity(() =>
                {
                    _workbenchPolling = false;
                    if (code != 200 || body is not JsonElement b)
                        return;

                    bool enabled = b.TryGetProperty("enabled", out var enEl) && enEl.ValueKind == JsonValueKind.True;
                    bool inHavenBag = b.TryGetProperty("inHavenBag", out var hbEl) && hbEl.ValueKind == JsonValueKind.True;
                    bool inFight = b.TryGetProperty("inFight", out var fEl) && fEl.ValueKind == JsonValueKind.True;
                    bool havenEditing = b.TryGetProperty("havenEditing", out var edEl) && edEl.ValueKind == JsonValueKind.True;
                    bool hasWorkshopOpen = b.TryGetProperty("hasWorkshopOpen", out var wsEl) && wsEl.ValueKind == JsonValueKind.True;
                    bool triggered = b.TryGetProperty("triggered", out var trEl) && trEl.ValueKind == JsonValueKind.True;

                    _inHavenBag = inHavenBag;

                    if (!enabled || !inHavenBag || inFight || havenEditing || hasWorkshopOpen)
                    {
                        if (_workbenchModal != null && _workbenchModal.IsOpen)
                            _workbenchModal.Close();
                        return;
                    }

                    if (triggered)
                    {
                        if (_mainWindow != null && _mainWindow.IsOpen)
                            _mainWindow.Close();

                        var stations = UniversalWorkbenchModal.ParseStations(b);
                        if (stations.Count > 0)
                            _workbenchModal?.Open(stations);
                    }
                });
            });
        }

        private void PollConfig()
        {
            if (_configPolling) return;
            _configPolling = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("config");
                _api.EnqueueUnity(() =>
                {
                    _configPolling = false;
                    if (code == 200 && body is JsonElement b && b.TryGetProperty("flags", out var flagsEl))
                    {
                        _flags.UpdateFromJson(flagsEl);
                    }
                    else if (code == 404 || code == 401)
                    {
                        _flags.ResetToUnavailable();
                    }
                });
            });
        }
    }
}
