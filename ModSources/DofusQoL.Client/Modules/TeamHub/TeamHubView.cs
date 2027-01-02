using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DofusQoL.Client.Core;
using Il2CppCore.UILogic.Components;
using Il2CppInterop.Runtime;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Modules.TeamHub
{
    internal sealed class TeamHubView : IQoLModuleView
    {
        private sealed class BankHeroInfo
        {
            public long CharacterId { get; init; }
            public string Name { get; init; }
            public int Level { get; init; }
            public bool IsMaster { get; init; }
            public bool InFight { get; init; }
            public long Kamas { get; init; }
            public long PodsCarried { get; init; }
            public long PodsCapacity { get; init; }
            public List<BagItemEntry> BagItems { get; } = new List<BagItemEntry>();
        }

        private sealed class BankItemEntry
        {
            public long Uid { get; init; }
            public int Gid { get; init; }
            public string Name { get; init; }
            public int IconId { get; init; }
            public int Quantity { get; init; }
            public int TypeId { get; init; }
            public string Category { get; init; }
            public int UnitWeight { get; init; }
            public JsonElement? Effects { get; init; }
        }

        private sealed class BagItemEntry
        {
            public long Uid { get; init; }
            public int Gid { get; init; }
            public string Name { get; init; }
            public int IconId { get; init; }
            public int Quantity { get; init; }
            public int TypeId { get; init; }
            public string Category { get; init; }
            public int UnitWeight { get; init; }
            public bool Locked { get; init; }
            public bool CharacterBound { get; init; }
            public JsonElement? Effects { get; init; }
        }

        private sealed class ZaapEntry
        {
            public long MapId { get; init; }
            public int SubAreaId { get; init; }
            public string SubAreaName { get; init; }
            public int PosX { get; init; }
            public int PosY { get; init; }
            public int Level { get; init; }
            public long Cost { get; init; }
            public bool IsFavorite { get; set; }
            public bool IsSaved { get; init; }
            public bool IsCurrent { get; init; }
            public bool FrigostLocked { get; init; }
        }

        private sealed class AlmanaxBonusInfo
        {
            public int Type { get; init; }
            public int Amount { get; init; }
        }

        private sealed class AlmanaxHeroStatus
        {
            public long CharacterId { get; init; }
            public string Name { get; init; }
            public int Level { get; init; }
            public bool IsMaster { get; init; }
            public int BagQty { get; init; }
            public bool DoneToday { get; init; }
            public bool InProgress { get; init; }
            public bool TooLow { get; init; }
        }

        private sealed class TeamLifeInfo
        {
            public long CharacterId { get; init; }
            public string Name { get; init; }
            public bool IsMaster { get; init; }
            public bool InFight { get; init; }
            public int CurrentHp { get; init; }
            public int MaxHp { get; init; }
            public int MissingHp { get; init; }
        }

        private sealed class ConsumableEntry
        {
            public long Uid { get; init; }
            public int Gid { get; init; }
            public string Name { get; init; }
            public int IconId { get; init; }
            public int Quantity { get; init; }
            public int MinHeal { get; init; }
            public int MaxHeal { get; init; }
            public bool Locked { get; init; }
        }

        private readonly QoLApiClient _api;
        private readonly FeatureFlagsState _flags;

        private VisualElement _root;
        private VisualElement _subTabsHost;
        private DofusLabel _summaryBadge;
        private VisualElement _bodyHost;
        private DofusLabel _statusLabel;

        private string _activeSubTab = "bank";
        private bool _busy;
        private int _lastHttpCode = -1;
        private string _feedbackText = "";
        private bool _feedbackIsError;

        // Sub-tab 1: Remote Bank
        private long _bankKamas;
        private readonly List<BankItemEntry> _bankItems = new List<BankItemEntry>();
        private readonly List<BankHeroInfo> _bankHeroes = new List<BankHeroInfo>();
        private long _selectedBankHeroId;
        private string _bankSearchText = "";
        private string _bankCategory = "all";
        private string _bagSearchText = "";
        private string _kamasAmountText = "10000";

        private VisualElement _bankShell;
        private DofusLabel _bankKamasLabel;
        private DofusLabel _heroKamasLabel;
        private DofusTextField _kamasAmountInput;
        private VisualElement _kamasBtnsHost;
        private DofusTextField _bankSearchInput;
        private VisualElement _bankCategoryRow;
        private ScrollView _bankItemsScroll;
        private VisualElement _bankHeroSelectorRow;
        private DofusTextField _bagSearchInput;
        private VisualElement _bankBatchBtnsHost;
        private ScrollView _bagItemsScroll;

        // Sub-tab 2: Quick Travel
        private bool _travelInFight;
        private int _travelLevel;
        private long _travelKamas;
        private long _travelCurrentMapId;
        private int _travelCurrentSubAreaId;
        private string _travelCurrentSubAreaName = "";
        private int _travelCurrentX;
        private int _travelCurrentY;
        private bool _travelInHavenBag;
        private int _havenBagMinLevel = 10;
        private bool _currentMapHasZaap;
        private long _savedZaapMapId;
        private string _savedZaapName = "";
        private readonly List<ZaapEntry> _zaaps = new List<ZaapEntry>();
        private string _zaapSearchText = "";
        private bool _zaapOnlyFavorites;

        private VisualElement _travelShell;
        private VisualElement _travelTopCard;
        private DofusTextField _zaapSearchInput;
        private VisualElement _zaapFilterRow;
        private ScrollView _zaapsScroll;
        private ScrollView _favoriteZaapsScroll;

        // Sub-tab 3: Team Utilities
        private bool _almanaxAvailable;
        private string _almanaxDateText = "";
        private int _almanaxOfferingGid;
        private int _almanaxOfferingCount;
        private long _almanaxTeamBagQty;
        private long _almanaxBankQty;
        private readonly List<AlmanaxBonusInfo> _almanaxBonuses = new List<AlmanaxBonusInfo>();
        private readonly List<AlmanaxHeroStatus> _almanaxHeroes = new List<AlmanaxHeroStatus>();
        private bool _autoHealEnabled = true;
        private bool _dungeonSkipEnabled = true;
        private bool _freeDungeonEntryEnabled = true;
        private bool _universalWorkbenchEnabled = true;
        private bool _accountWideJobsEnabled = true;
        private readonly List<TeamLifeInfo> _teamLife = new List<TeamLifeInfo>();
        private readonly List<ConsumableEntry> _consumables = new List<ConsumableEntry>();
        private string _lastHealLine = "";

        private VisualElement _utilitiesShell;
        private VisualElement _dungeonCardsRow;
        private VisualElement _dungeonCardsSep;
        private VisualElement _dungeonSkipCard;
        private VisualElement _dungeonSkipToggleHost;
        private VisualElement _freeDungeonEntryCard;
        private VisualElement _freeDungeonEntryToggleHost;
        private VisualElement _featureCardsRow;
        private VisualElement _accountJobsCardsSep;
        private VisualElement _universalWorkbenchCard;
        private VisualElement _universalWorkbenchToggleHost;
        private VisualElement _accountWideJobsCard;
        private VisualElement _accountWideJobsToggleHost;
        private VisualElement _teamUtilitiesColumnsRow;
        private DofusLabel _almanaxDateBadge;
        private VisualElement _almanaxOfferingHost;
        private VisualElement _almanaxBonusesHost;
        private ScrollView _almanaxHeroesScroll;
        private VisualElement _autoHealToggleHost;
        private ScrollView _teamLifeScroll;
        private ScrollView _consumablesScroll;
        private DofusLabel _lastHealLabel;
        private VisualElement _healNowHost;

        // Tooltip overlay
        private VisualElement _tooltipBox;
        private DofusLabel _tooltipTitle;
        private DofusLabel _tooltipSubtitle;
        private VisualElement _tooltipEffectsBox;
        private DofusLabel _tooltipDesc;
        private VisualElement _tooltipFooterBox;
        private DofusLabel _tooltipFooter;
        private UnityEngine.Rect _tooltipAnchorRect;

        public string Id => "team_hub";
        public string TitleKey => "dofus_qol.tab.team_hub";

        public TeamHubView(QoLApiClient api, FeatureFlagsState flags)
        {
            _api = api;
            _flags = flags;
        }

        private bool HasUtilitiesSubTab => _flags.TeamUtilities || _flags.DungeonSkip || _flags.FreeDungeonEntry || _flags.UniversalWorkbench || _flags.AccountWideJobs;

        public bool IsEnabled(FeatureFlagsState flags)
            => flags.Enabled && (flags.RemoteBank || flags.QuickTravel || flags.TeamUtilities || flags.DungeonSkip || flags.FreeDungeonEntry || flags.UniversalWorkbench || flags.AccountWideJobs);

        public VisualElement BuildContent()
        {
            ResetUiRefs();

            _root = new VisualElement();
            _root.style.flexGrow = new StyleFloat(1f);
            _root.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);

            var topBar = new VisualElement();
            topBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            topBar.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            topBar.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            topBar.style.alignItems = new StyleEnum<Align>(Align.Center);
            topBar.style.marginBottom = new StyleLength(8f);
            topBar.style.flexShrink = new StyleFloat(0f);

            _subTabsHost = new VisualElement();
            _subTabsHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _subTabsHost.style.alignItems = new StyleEnum<Align>(Align.Center);
            topBar.Add(_subTabsHost);

            var rightInfo = new VisualElement();
            rightInfo.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            rightInfo.style.alignItems = new StyleEnum<Align>(Align.Center);

            _summaryBadge = NativeUiHelper.Label("", 14f, true, NativeUiHelper.AccentGold);
            _summaryBadge.style.marginRight = new StyleLength(12f);
            rightInfo.Add(_summaryBadge);

            rightInfo.Add(NativeUiHelper.MakeSecondaryButton(
                RefreshActiveSubTab,
                LocalizationService.T("dofus_qol.hub.refresh_btn"),
                true,
                13f));

            topBar.Add(rightInfo);
            _root.Add(topBar);

            _bodyHost = new VisualElement();
            _bodyHost.style.flexGrow = new StyleFloat(1f);
            _bodyHost.style.minHeight = new StyleLength(0f);
            _root.Add(_bodyHost);

            var footer = new VisualElement();
            footer.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            footer.style.alignItems = new StyleEnum<Align>(Align.Center);
            footer.style.marginTop = new StyleLength(8f);
            footer.style.minHeight = new StyleLength(26f);
            footer.style.flexShrink = new StyleFloat(0f);

            _statusLabel = NativeUiHelper.Label("", 15f, true, NativeUiHelper.MutedText);
            footer.Add(_statusLabel);
            _root.Add(footer);

            ClampActiveSubTab();
            RenderSubTabs();
            ShowActiveSubTabShell();
            RefreshHeaderStatus();
            RenderCachedState();
            RefreshActiveSubTab();
            return _root;
        }

        public void OnFlagsChanged(FeatureFlagsState flags)
        {
            if (_root == null) return;
            ClampActiveSubTab();
            RenderSubTabs();
            ShowActiveSubTabShell();
            RefreshHeaderStatus();
            RenderCachedState();
            if (!_busy)
                RefreshActiveSubTab();
        }

        public void Tick(float unscaledTime) { }

        public void OnWindowClosed()
        {
            ResetUiRefs();
        }

        private void ResetUiRefs()
        {
            HideTooltip();
            try { _bankShell?.RemoveFromHierarchy(); } catch { }
            try { _travelShell?.RemoveFromHierarchy(); } catch { }
            try { _utilitiesShell?.RemoveFromHierarchy(); } catch { }
            try { _bodyHost?.Clear(); } catch { }

            _root = null;
            _subTabsHost = null;
            _summaryBadge = null;
            _bodyHost = null;
            _statusLabel = null;

            _bankShell = null;
            _bankKamasLabel = null;
            _heroKamasLabel = null;
            _kamasAmountInput = null;
            _kamasBtnsHost = null;
            _bankSearchInput = null;
            _bankCategoryRow = null;
            _bankItemsScroll = null;
            _bankHeroSelectorRow = null;
            _bagSearchInput = null;
            _bankBatchBtnsHost = null;
            _bagItemsScroll = null;

            _travelShell = null;
            _travelTopCard = null;
            _zaapSearchInput = null;
            _zaapFilterRow = null;
            _zaapsScroll = null;
            _favoriteZaapsScroll = null;

            _utilitiesShell = null;
            _dungeonCardsRow = null;
            _dungeonCardsSep = null;
            _dungeonSkipCard = null;
            _dungeonSkipToggleHost = null;
            _freeDungeonEntryCard = null;
            _freeDungeonEntryToggleHost = null;
            _featureCardsRow = null;
            _accountJobsCardsSep = null;
            _universalWorkbenchCard = null;
            _universalWorkbenchToggleHost = null;
            _accountWideJobsCard = null;
            _accountWideJobsToggleHost = null;
            _teamUtilitiesColumnsRow = null;
            _almanaxDateBadge = null;
            _almanaxOfferingHost = null;
            _almanaxBonusesHost = null;
            _almanaxHeroesScroll = null;
            _autoHealToggleHost = null;
            _teamLifeScroll = null;
            _consumablesScroll = null;
            _lastHealLabel = null;
            _healNowHost = null;
        }

        private void ClampActiveSubTab()
        {
            if (_activeSubTab == "bank" && _flags.RemoteBank) return;
            if (_activeSubTab == "travel" && _flags.QuickTravel) return;
            if (_activeSubTab == "utilities" && HasUtilitiesSubTab) return;

            if (_flags.RemoteBank) _activeSubTab = "bank";
            else if (_flags.QuickTravel) _activeSubTab = "travel";
            else if (HasUtilitiesSubTab) _activeSubTab = "utilities";
        }

        private void RenderSubTabs()
        {
            if (_subTabsHost == null) return;
            _subTabsHost.Clear();

            var tabs = new List<(string Id, string Key)>();
            if (_flags.RemoteBank) tabs.Add(("bank", "dofus_qol.hub.sub.bank"));
            if (_flags.QuickTravel) tabs.Add(("travel", "dofus_qol.hub.sub.travel"));
            if (HasUtilitiesSubTab) tabs.Add(("utilities", "dofus_qol.hub.sub.utilities"));

            foreach (var (id, key) in tabs)
            {
                bool active = _activeSubTab == id;
                string captured = id;
                var btn = NativeUiHelper.MakeSegmentedOption(
                    () => SwitchSubTab(captured),
                    LocalizationService.T(key),
                    active,
                    true,
                    15f);
                btn.style.marginRight = new StyleLength(8f);
                btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(14f);
                btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(8f);
                _subTabsHost.Add(btn);
            }
        }

        private void SwitchSubTab(string subTab)
        {
            if (subTab == "bank" && !_flags.RemoteBank) return;
            if (subTab == "travel" && !_flags.QuickTravel) return;
            if (subTab == "utilities" && !HasUtilitiesSubTab) return;

            _activeSubTab = subTab;
            HideTooltip();
            RenderSubTabs();
            ShowActiveSubTabShell();
            RefreshHeaderStatus();
            RenderCachedState();
            RefreshActiveSubTab();
        }

        private void RefreshActiveSubTab()
        {
            if (_activeSubTab == "bank" && _flags.RemoteBank) LoadBankState();
            else if (_activeSubTab == "travel" && _flags.QuickTravel) LoadTravelState();
            else if (_activeSubTab == "utilities" && HasUtilitiesSubTab) LoadUtilitiesState();
        }

        private void ShowActiveSubTabShell()
        {
            if (_bodyHost == null) return;

            if (_flags.RemoteBank) EnsureBankShell();
            else DetachShell(ref _bankShell);

            if (_flags.QuickTravel) EnsureTravelShell();
            else DetachShell(ref _travelShell);

            if (HasUtilitiesSubTab) EnsureUtilitiesShell();
            else DetachShell(ref _utilitiesShell);

            PruneBodyHostExcept(_bodyHost, _bankShell, _travelShell, _utilitiesShell);

            if (_bankShell != null)
                _bankShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "bank" && _flags.RemoteBank ? DisplayStyle.Flex : DisplayStyle.None);
            if (_travelShell != null)
                _travelShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "travel" && _flags.QuickTravel ? DisplayStyle.Flex : DisplayStyle.None);
            if (_utilitiesShell != null)
                _utilitiesShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "utilities" && HasUtilitiesSubTab ? DisplayStyle.Flex : DisplayStyle.None);
        }

        private static void DetachShell(ref VisualElement shell)
        {
            if (shell == null) return;
            try { shell.RemoveFromHierarchy(); } catch { }
            shell = null;
        }

        private static void PruneBodyHostExcept(VisualElement host, VisualElement a, VisualElement b, VisualElement c)
        {
            if (host == null) return;
            try
            {
                for (int i = host.childCount - 1; i >= 0; i--)
                {
                    var child = host.ElementAt(i);
                    if (child == null) continue;
                    if (NativeUiHelper.IsSameElement(child, a)
                        || NativeUiHelper.IsSameElement(child, b)
                        || NativeUiHelper.IsSameElement(child, c))
                        continue;
                    host.RemoveAt(i);
                }
            }
            catch { }
        }

        private void RenderCachedState()
        {
            if (_activeSubTab == "bank" && _flags.RemoteBank)
            {
                RenderBankTopBar();
                RenderBankLeft();
                RenderBankRight();
            }
            else if (_activeSubTab == "travel" && _flags.QuickTravel)
            {
                RenderTravelTopCard();
                RenderZaapFilters();
                RenderZaapsList();
                RenderFavoritesSidebar();
            }
            else if (_activeSubTab == "utilities" && HasUtilitiesSubTab)
            {
                RenderDungeonCards();
                if (_flags.TeamUtilities)
                {
                    RenderAlmanaxColumn();
                    RenderAutoHealColumn();
                }
            }
        }

        private void RefreshHeaderStatus()
        {
            if (_summaryBadge != null)
            {
                if (_activeSubTab == "bank")
                {
                    _summaryBadge.text = LocalizationService.T("dofus_qol.hub.bank.header_summary",
                        _bankItems.Count,
                        LocalizationService.FormatNumber(_bankKamas));
                }
                else if (_activeSubTab == "travel")
                {
                    int favCount = _zaaps.Count(z => z.IsFavorite);
                    _summaryBadge.text = LocalizationService.T("dofus_qol.hub.travel.header_summary", _zaaps.Count, favCount);
                }
                else if (_flags.TeamUtilities)
                {
                    int wounded = _teamLife.Count(m => m.MissingHp > 0);
                    _summaryBadge.text = wounded > 0
                        ? LocalizationService.T("dofus_qol.hub.util.header_wounded", wounded, _teamLife.Count)
                        : LocalizationService.T("dofus_qol.hub.util.header_full", _teamLife.Count);
                }
                else if (_flags.DungeonSkip)
                {
                    _summaryBadge.text = LocalizationService.T(_dungeonSkipEnabled
                        ? "dofus_qol.hub.util.dungeon_skip_on"
                        : "dofus_qol.hub.util.dungeon_skip_off");
                }
                else if (_flags.FreeDungeonEntry)
                {
                    _summaryBadge.text = LocalizationService.T(_freeDungeonEntryEnabled
                        ? "dofus_qol.hub.util.free_dungeon_on"
                        : "dofus_qol.hub.util.free_dungeon_off");
                }
                else if (_flags.UniversalWorkbench)
                {
                    _summaryBadge.text = LocalizationService.T(_universalWorkbenchEnabled
                        ? "dofus_qol.hub.util.workbench_on"
                        : "dofus_qol.hub.util.workbench_off");
                }
                else
                {
                    _summaryBadge.text = LocalizationService.T(_accountWideJobsEnabled
                        ? "dofus_qol.hub.util.account_jobs_on"
                        : "dofus_qol.hub.util.account_jobs_off");
                }
            }

            if (_statusLabel != null)
            {
                if (!string.IsNullOrEmpty(_feedbackText))
                {
                    _statusLabel.text = _feedbackText;
                    _statusLabel.style.color = new StyleColor(_feedbackIsError ? NativeUiHelper.AccentCrimson : NativeUiHelper.AccentEmerald);
                }
                else if (_lastHttpCode == 0)
                {
                    _statusLabel.text = LocalizationService.T("dofus_qol.unreachable");
                    _statusLabel.style.color = new StyleColor(NativeUiHelper.AccentCrimson);
                }
                else
                {
                    _statusLabel.text = "";
                }
            }
        }

        private void SetFeedback(string text, bool isError)
        {
            _feedbackText = text ?? "";
            _feedbackIsError = isError;
            RefreshHeaderStatus();
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SUB-TAB 1: REMOTE BANK
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureBankShell()
        {
            if (_bodyHost == null) return;
            if (_bankShell != null && NativeUiHelper.IsChildOf(_bankShell, _bodyHost)) return;
            DetachShell(ref _bankShell);

            _bankShell = new VisualElement();
            _bankShell.style.flexGrow = new StyleFloat(1f);
            _bankShell.style.minHeight = new StyleLength(0f);
            _bankShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);

            // Kamas bar
            var kamasCard = new VisualElement();
            kamasCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            kamasCard.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            kamasCard.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            kamasCard.style.alignItems = new StyleEnum<Align>(Align.Center);
            kamasCard.style.paddingLeft = kamasCard.style.paddingRight = new StyleLength(12f);
            kamasCard.style.paddingTop = kamasCard.style.paddingBottom = new StyleLength(8f);
            kamasCard.style.marginBottom = new StyleLength(8f);
            kamasCard.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceBannerBg);
            kamasCard.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.Round(kamasCard, 5f);
            NativeUiHelper.SetBorder(kamasCard, 1f, NativeUiHelper.BorderSubtle);

            var kamasInfoRow = new VisualElement();
            kamasInfoRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            kamasInfoRow.style.alignItems = new StyleEnum<Align>(Align.Center);

            _bankKamasLabel = NativeUiHelper.Label("", 15f, true, NativeUiHelper.AccentGold);
            _bankKamasLabel.style.marginRight = new StyleLength(18f);
            kamasInfoRow.Add(_bankKamasLabel);

            _heroKamasLabel = NativeUiHelper.Label("", 14f, true, UnityEngine.Color.white);
            kamasInfoRow.Add(_heroKamasLabel);
            kamasCard.Add(kamasInfoRow);

            var kamasCtrlRow = new VisualElement();
            kamasCtrlRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            kamasCtrlRow.style.alignItems = new StyleEnum<Align>(Align.Center);

            _kamasAmountInput = new DofusTextField();
            _kamasAmountInput.maxLength = 12;
            _kamasAmountInput.text = _kamasAmountText;
            _kamasAmountInput.style.width = new StyleLength(130f);
            _kamasAmountInput.style.marginRight = new StyleLength(8f);
            NativeUiHelper.StyleTextField(_kamasAmountInput, 14f, 34f);
            _kamasAmountInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e => { _kamasAmountText = e.newValue ?? ""; })));
            kamasCtrlRow.Add(_kamasAmountInput);

            _kamasBtnsHost = new VisualElement();
            _kamasBtnsHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _kamasBtnsHost.style.alignItems = new StyleEnum<Align>(Align.Center);
            kamasCtrlRow.Add(_kamasBtnsHost);
            kamasCard.Add(kamasCtrlRow);

            _bankShell.Add(kamasCard);

            // Split columns
            var cols = new VisualElement();
            cols.style.flexGrow = new StyleFloat(1f);
            cols.style.minHeight = new StyleLength(0f);
            cols.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);

            // Left: Account Bank
            var left = new VisualElement();
            left.style.flexGrow = new StyleFloat(1f);
            left.style.flexBasis = new StyleLength(0f);
            left.style.minHeight = new StyleLength(0f);
            left.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            left.style.paddingLeft = left.style.paddingRight = new StyleLength(10f);
            left.style.paddingTop = left.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(left, 5f);
            NativeUiHelper.SetBorder(left, 1f, NativeUiHelper.BorderSubtle);

            var leftHdr = NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.bank.account_title"), NativeUiHelper.AccentGold, 15f);
            leftHdr.style.marginBottom = new StyleLength(6f);
            left.Add(leftHdr);

            _bankSearchInput = new DofusTextField();
            _bankSearchInput.maxLength = 48;
            _bankSearchInput.placeholder = LocalizationService.T("dofus_qol.hub.bank.search_bank");
            _bankSearchInput.text = _bankSearchText;
            _bankSearchInput.style.marginBottom = new StyleLength(6f);
            _bankSearchInput.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.StyleTextField(_bankSearchInput, 14f, 34f);
            _bankSearchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _bankSearchText = e.newValue ?? "";
                    RenderBankLeft();
                })));
            left.Add(_bankSearchInput);

            _bankCategoryRow = new VisualElement();
            _bankCategoryRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _bankCategoryRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _bankCategoryRow.style.flexShrink = new StyleFloat(0f);
            _bankCategoryRow.style.marginBottom = new StyleLength(6f);
            left.Add(_bankCategoryRow);

            _bankItemsScroll = CreateWellScroll();
            left.Add(_bankItemsScroll);
            cols.Add(left);

            var sep = new VisualElement();
            sep.style.width = new StyleLength(10f);
            sep.style.flexShrink = new StyleFloat(0f);
            cols.Add(sep);

            // Right: Selected Hero Bag
            var right = new VisualElement();
            right.style.flexGrow = new StyleFloat(1f);
            right.style.flexBasis = new StyleLength(0f);
            right.style.minHeight = new StyleLength(0f);
            right.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            right.style.paddingLeft = right.style.paddingRight = new StyleLength(10f);
            right.style.paddingTop = right.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(right, 5f);
            NativeUiHelper.SetBorder(right, 1f, NativeUiHelper.BorderSubtle);

            var rightHdr = NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.bank.hero_bag_title"), NativeUiHelper.AccentEmerald, 15f);
            rightHdr.style.marginBottom = new StyleLength(6f);
            right.Add(rightHdr);

            _bankHeroSelectorRow = new VisualElement();
            _bankHeroSelectorRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _bankHeroSelectorRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _bankHeroSelectorRow.style.flexShrink = new StyleFloat(0f);
            _bankHeroSelectorRow.style.marginBottom = new StyleLength(6f);
            right.Add(_bankHeroSelectorRow);

            _bagSearchInput = new DofusTextField();
            _bagSearchInput.maxLength = 48;
            _bagSearchInput.placeholder = LocalizationService.T("dofus_qol.hub.bank.search_bag");
            _bagSearchInput.text = _bagSearchText;
            _bagSearchInput.style.marginBottom = new StyleLength(6f);
            _bagSearchInput.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.StyleTextField(_bagSearchInput, 14f, 34f);
            _bagSearchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _bagSearchText = e.newValue ?? "";
                    RenderBankRight();
                })));
            right.Add(_bagSearchInput);

            _bankBatchBtnsHost = new VisualElement();
            _bankBatchBtnsHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _bankBatchBtnsHost.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _bankBatchBtnsHost.style.flexShrink = new StyleFloat(0f);
            _bankBatchBtnsHost.style.marginBottom = new StyleLength(6f);
            right.Add(_bankBatchBtnsHost);

            _bagItemsScroll = CreateWellScroll();
            right.Add(_bagItemsScroll);
            cols.Add(right);

            _bankShell.Add(cols);
            _bodyHost.Add(_bankShell);
        }

        private void RenderBankTopBar()
        {
            if (_bankKamasLabel == null || _heroKamasLabel == null || _kamasBtnsHost == null) return;

            var hero = _bankHeroes.FirstOrDefault(h => h.CharacterId == _selectedBankHeroId) ?? _bankHeroes.FirstOrDefault();
            _bankKamasLabel.text = LocalizationService.T("dofus_qol.hub.bank.bank_kamas", LocalizationService.FormatNumber(_bankKamas));
            _heroKamasLabel.text = hero != null
                ? LocalizationService.T("dofus_qol.hub.bank.hero_kamas", hero.Name, LocalizationService.FormatNumber(hero.Kamas))
                : "";

            _kamasBtnsHost.Clear();
            bool canAct = !_busy && hero != null && !hero.InFight;
            var depBtn = NativeUiHelper.MakePrimaryButton(() => MoveKamas(true), LocalizationService.T("dofus_qol.hub.bank.deposit_kamas_btn"), canAct, 13f);
            depBtn.style.marginRight = new StyleLength(6f);
            _kamasBtnsHost.Add(depBtn);

            _kamasBtnsHost.Add(NativeUiHelper.MakeSecondaryButton(() => MoveKamas(false), LocalizationService.T("dofus_qol.hub.bank.withdraw_kamas_btn"), canAct && _bankKamas > 0, 13f));
        }

        private void RenderBankLeft()
        {
            if (_bankCategoryRow == null || _bankItemsScroll == null) return;

            _bankCategoryRow.Clear();
            var cats = new (string Id, string Key)[]
            {
                ("all", "dofus_qol.inv.cat.all"),
                ("equipment", "dofus_qol.inv.cat.equipment"),
                ("consumables", "dofus_qol.inv.cat.consumables"),
                ("resources", "dofus_qol.inv.cat.resources"),
                ("cosmetics", "dofus_qol.inv.cat.cosmetics"),
                ("quest", "dofus_qol.inv.cat.quest")
            };
            foreach (var (id, key) in cats)
            {
                string captured = id;
                var chip = NativeUiHelper.MakeSegmentedOption(
                    () => { _bankCategory = captured; RenderBankLeft(); RenderBankRight(); },
                    LocalizationService.T(key),
                    _bankCategory == id,
                    true,
                    12f);
                chip.style.marginRight = new StyleLength(5f);
                chip.style.marginBottom = new StyleLength(4f);
                _bankCategoryRow.Add(chip);
            }

            _bankItemsScroll.Clear();
            string filter = (_bankSearchText ?? "").Trim();
            var hero = _bankHeroes.FirstOrDefault(h => h.CharacterId == _selectedBankHeroId) ?? _bankHeroes.FirstOrDefault();
            bool canWithdraw = !_busy && hero != null && !hero.InFight;

            var filtered = _bankItems.Where(i =>
                (_bankCategory == "all" || i.Category == _bankCategory)
                && (string.IsNullOrEmpty(filter) || i.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();

            if (filtered.Count == 0)
            {
                var empty = NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.hub.bank.empty_bank"), 14f, false, NativeUiHelper.MutedText);
                empty.style.marginTop = new StyleLength(14f);
                empty.style.marginLeft = new StyleLength(8f);
                _bankItemsScroll.Add(empty);
                return;
            }

            foreach (var it in filtered)
            {
                var row = MakeItemRowContainer();
                var infoLeft = MakeItemIconAndInfo(it.IconId, it.Name, it.Quantity, it.Gid, it.TypeId, it.UnitWeight);
                AttachTooltipHandlers(infoLeft, it.Gid, it.Effects, it.Quantity, it.UnitWeight);
                row.Add(infoLeft);

                var actions = new VisualElement();
                actions.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                actions.style.alignItems = new StyleEnum<Align>(Align.Center);
                actions.style.flexShrink = new StyleFloat(0f);

                if (it.Quantity > 1)
                    AddQtyBtn(actions, "x1", () => WithdrawBankItem(it.Uid, 1), canWithdraw);
                if (it.Quantity >= 10)
                    AddQtyBtn(actions, "x10", () => WithdrawBankItem(it.Uid, 10), canWithdraw);
                if (it.Quantity >= 100)
                    AddQtyBtn(actions, "x100", () => WithdrawBankItem(it.Uid, 100), canWithdraw);

                var allBtn = NativeUiHelper.MakePrimaryButton(
                    () => WithdrawBankItem(it.Uid, it.Quantity),
                    it.Quantity > 1 ? LocalizationService.T("dofus_qol.hub.bank.withdraw_all_btn") : LocalizationService.T("dofus_qol.hub.bank.withdraw_btn"),
                    canWithdraw,
                    12f);
                allBtn.style.paddingTop = allBtn.style.paddingBottom = new StyleLength(4f);
                allBtn.style.paddingLeft = allBtn.style.paddingRight = new StyleLength(8f);
                actions.Add(allBtn);

                row.Add(actions);
                _bankItemsScroll.Add(row);
            }
        }

        private void RenderBankRight()
        {
            if (_bankHeroSelectorRow == null || _bankBatchBtnsHost == null || _bagItemsScroll == null) return;

            _bankHeroSelectorRow.Clear();
            foreach (var h in _bankHeroes)
            {
                long capturedId = h.CharacterId;
                bool active = h.CharacterId == _selectedBankHeroId;
                string label = LocalizationService.T("dofus_qol.hub.bank.hero_chip",
                    h.Name,
                    LocalizationService.FormatNumber(h.PodsCarried),
                    LocalizationService.FormatNumber(h.PodsCapacity));
                var chip = NativeUiHelper.MakeSegmentedOption(
                    () => { _selectedBankHeroId = capturedId; RenderBankTopBar(); RenderBankLeft(); RenderBankRight(); },
                    label,
                    active,
                    true,
                    12f);
                chip.style.marginRight = new StyleLength(5f);
                chip.style.marginBottom = new StyleLength(4f);
                _bankHeroSelectorRow.Add(chip);
            }

            var hero = _bankHeroes.FirstOrDefault(h => h.CharacterId == _selectedBankHeroId) ?? _bankHeroes.FirstOrDefault();
            bool canAct = !_busy && hero != null && !hero.InFight;

            _bankBatchBtnsHost.Clear();
            var depositAllBtn = NativeUiHelper.MakePrimaryButton(
                () => DepositBankBatch("all_unlocked"),
                LocalizationService.T("dofus_qol.hub.bank.deposit_unlocked_btn"),
                canAct,
                12f);
            depositAllBtn.style.marginRight = new StyleLength(6f);
            depositAllBtn.style.marginBottom = new StyleLength(4f);
            _bankBatchBtnsHost.Add(depositAllBtn);

            var depositExistingBtn = NativeUiHelper.MakeSecondaryButton(
                () => DepositBankBatch("existing_in_bank"),
                LocalizationService.T("dofus_qol.hub.bank.deposit_existing_btn"),
                canAct,
                12f);
            depositExistingBtn.style.marginBottom = new StyleLength(4f);
            _bankBatchBtnsHost.Add(depositExistingBtn);

            _bagItemsScroll.Clear();
            if (hero == null) return;

            string filter = (_bagSearchText ?? "").Trim();
            var filtered = hero.BagItems.Where(i =>
                (_bankCategory == "all" || i.Category == _bankCategory)
                && (string.IsNullOrEmpty(filter) || i.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();

            if (filtered.Count == 0)
            {
                var empty = NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.hub.bank.empty_bag"), 14f, false, NativeUiHelper.MutedText);
                empty.style.marginTop = new StyleLength(14f);
                empty.style.marginLeft = new StyleLength(8f);
                _bagItemsScroll.Add(empty);
                return;
            }

            foreach (var it in filtered)
            {
                var row = MakeItemRowContainer();
                var infoLeft = MakeItemIconAndInfo(it.IconId, it.Name, it.Quantity, it.Gid, it.TypeId, it.UnitWeight);
                AttachTooltipHandlers(infoLeft, it.Gid, it.Effects, it.Quantity, it.UnitWeight);
                row.Add(infoLeft);

                var actions = new VisualElement();
                actions.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                actions.style.alignItems = new StyleEnum<Align>(Align.Center);
                actions.style.flexShrink = new StyleFloat(0f);

                if (it.Locked)
                {
                    actions.Add(MakeTagPill(LocalizationService.T("dofus_qol.hub.locked_tag"), NativeUiHelper.AccentAmber));
                }
                else if (it.CharacterBound)
                {
                    actions.Add(MakeTagPill(LocalizationService.T("dofus_qol.hub.bound_tag"), NativeUiHelper.AccentCrimson));
                }
                else
                {
                    if (it.Quantity > 1)
                        AddQtyBtn(actions, "x1", () => DepositBankItem(hero.CharacterId, it.Uid, 1), canAct);
                    if (it.Quantity >= 10)
                        AddQtyBtn(actions, "x10", () => DepositBankItem(hero.CharacterId, it.Uid, 10), canAct);

                    var depBtn = NativeUiHelper.MakePrimaryButton(
                        () => DepositBankItem(hero.CharacterId, it.Uid, it.Quantity),
                        it.Quantity > 1 ? LocalizationService.T("dofus_qol.hub.bank.deposit_all_btn") : LocalizationService.T("dofus_qol.hub.bank.deposit_btn"),
                        canAct,
                        12f);
                    depBtn.style.paddingTop = depBtn.style.paddingBottom = new StyleLength(4f);
                    depBtn.style.paddingLeft = depBtn.style.paddingRight = new StyleLength(8f);
                    actions.Add(depBtn);
                }

                row.Add(actions);
                _bagItemsScroll.Add(row);
            }
        }

        private void AddQtyBtn(VisualElement parent, string label, Action onClick, bool enabled, bool skipIfAlreadyAdded = false)
        {
            if (skipIfAlreadyAdded) return;
            var btn = NativeUiHelper.MakeSecondaryButton(onClick, label, enabled, 12f);
            btn.style.marginRight = new StyleLength(4f);
            btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(4f);
            btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(7f);
            parent.Add(btn);
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SUB-TAB 2: QUICK TRAVEL (ZAAPS & HAVEN BAG)
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureTravelShell()
        {
            if (_bodyHost == null) return;
            if (_travelShell != null && NativeUiHelper.IsChildOf(_travelShell, _bodyHost)) return;
            DetachShell(ref _travelShell);

            _travelShell = new VisualElement();
            _travelShell.style.flexGrow = new StyleFloat(1f);
            _travelShell.style.minHeight = new StyleLength(0f);
            _travelShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);

            _travelTopCard = new VisualElement();
            _travelTopCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _travelTopCard.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _travelTopCard.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _travelTopCard.style.alignItems = new StyleEnum<Align>(Align.Center);
            _travelTopCard.style.paddingLeft = _travelTopCard.style.paddingRight = new StyleLength(12f);
            _travelTopCard.style.paddingTop = _travelTopCard.style.paddingBottom = new StyleLength(9f);
            _travelTopCard.style.marginBottom = new StyleLength(8f);
            _travelTopCard.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceBannerBg);
            _travelTopCard.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.Round(_travelTopCard, 5f);
            NativeUiHelper.SetBorder(_travelTopCard, 1f, NativeUiHelper.BorderSubtle);
            _travelShell.Add(_travelTopCard);

            var cols = new VisualElement();
            cols.style.flexGrow = new StyleFloat(1f);
            cols.style.minHeight = new StyleLength(0f);
            cols.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);

            // Left: Discovered Zaaps list
            var left = new VisualElement();
            left.style.flexGrow = new StyleFloat(1.45f);
            left.style.flexBasis = new StyleLength(0f);
            left.style.minHeight = new StyleLength(0f);
            left.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            left.style.paddingLeft = left.style.paddingRight = new StyleLength(10f);
            left.style.paddingTop = left.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(left, 5f);
            NativeUiHelper.SetBorder(left, 1f, NativeUiHelper.BorderSubtle);

            var leftHdr = NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.travel.zaaps_title"), NativeUiHelper.AccentEmerald, 15f);
            leftHdr.style.marginBottom = new StyleLength(6f);
            left.Add(leftHdr);

            var filterBar = new VisualElement();
            filterBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            filterBar.style.alignItems = new StyleEnum<Align>(Align.Center);
            filterBar.style.flexShrink = new StyleFloat(0f);
            filterBar.style.marginBottom = new StyleLength(6f);

            _zaapSearchInput = new DofusTextField();
            _zaapSearchInput.maxLength = 48;
            _zaapSearchInput.placeholder = LocalizationService.T("dofus_qol.hub.travel.search_zaaps");
            _zaapSearchInput.text = _zaapSearchText;
            _zaapSearchInput.style.flexGrow = new StyleFloat(1f);
            _zaapSearchInput.style.marginRight = new StyleLength(8f);
            NativeUiHelper.StyleTextField(_zaapSearchInput, 14f, 34f);
            _zaapSearchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _zaapSearchText = e.newValue ?? "";
                    RenderZaapsList();
                })));
            filterBar.Add(_zaapSearchInput);

            _zaapFilterRow = new VisualElement();
            _zaapFilterRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _zaapFilterRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            _zaapFilterRow.style.flexShrink = new StyleFloat(0f);
            filterBar.Add(_zaapFilterRow);

            left.Add(filterBar);

            _zaapsScroll = CreateWellScroll();
            left.Add(_zaapsScroll);
            cols.Add(left);

            var sep = new VisualElement();
            sep.style.width = new StyleLength(10f);
            sep.style.flexShrink = new StyleFloat(0f);
            cols.Add(sep);

            // Right: Pinned Favorites + Native Rules info
            var right = new VisualElement();
            right.style.flexGrow = new StyleFloat(0.85f);
            right.style.flexBasis = new StyleLength(0f);
            right.style.minHeight = new StyleLength(0f);
            right.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            right.style.paddingLeft = right.style.paddingRight = new StyleLength(10f);
            right.style.paddingTop = right.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(right, 5f);
            NativeUiHelper.SetBorder(right, 1f, NativeUiHelper.BorderSubtle);

            var favHdr = NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.travel.favorites_title"), NativeUiHelper.AccentGold, 15f);
            favHdr.style.marginBottom = new StyleLength(6f);
            right.Add(favHdr);

            _favoriteZaapsScroll = CreateWellScroll();
            _favoriteZaapsScroll.style.marginBottom = new StyleLength(8f);
            right.Add(_favoriteZaapsScroll);

            var rulesCard = new VisualElement();
            rulesCard.style.flexShrink = new StyleFloat(0f);
            rulesCard.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            rulesCard.style.paddingLeft = rulesCard.style.paddingRight = new StyleLength(10f);
            rulesCard.style.paddingTop = rulesCard.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(rulesCard, 4f);
            NativeUiHelper.SetBorder(rulesCard, 1f, NativeUiHelper.BorderSubtle);
            rulesCard.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.hub.travel.rules_info"), 13f, false, NativeUiHelper.MutedText));
            right.Add(rulesCard);

            cols.Add(right);
            _travelShell.Add(cols);
            _bodyHost.Add(_travelShell);
        }

        private void RenderTravelTopCard()
        {
            if (_travelTopCard == null) return;
            _travelTopCard.Clear();

            var infoCol = new VisualElement();
            infoCol.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            infoCol.style.flexShrink = new StyleFloat(1f);

            string curSub = _travelCurrentSubAreaId > 0
                ? NativeUiHelper.GetSubAreaName(_travelCurrentSubAreaId, _travelCurrentSubAreaName)
                : _travelCurrentSubAreaName;
            string curText = _travelInHavenBag
                ? LocalizationService.T("dofus_qol.hub.travel.location_haven_bag")
                : LocalizationService.T("dofus_qol.hub.travel.location_world",
                    string.IsNullOrEmpty(curSub) ? ("#" + _travelCurrentMapId) : curSub,
                    _travelCurrentX,
                    _travelCurrentY);

            infoCol.Add(NativeUiHelper.Label(curText, 15f, true, UnityEngine.Color.white));

            var savedZaap = _zaaps.FirstOrDefault(z => z.MapId == _savedZaapMapId);
            string savedName = savedZaap != null
                ? NativeUiHelper.GetSubAreaName(savedZaap.SubAreaId, savedZaap.SubAreaName)
                : _savedZaapName;
            string savedText = LocalizationService.T("dofus_qol.hub.travel.saved_and_kamas",
                string.IsNullOrEmpty(savedName) ? "-" : savedName,
                LocalizationService.FormatNumber(_travelKamas));
            var savedLbl = NativeUiHelper.Label(savedText, 13f, false, NativeUiHelper.AccentGold);
            savedLbl.style.marginTop = new StyleLength(2f);
            infoCol.Add(savedLbl);

            _travelTopCard.Add(infoCol);

            var btnRow = new VisualElement();
            btnRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            btnRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            btnRow.style.alignItems = new StyleEnum<Align>(Align.Center);

            bool canTravelSaved = !_busy && !_travelInFight && savedZaap != null && !savedZaap.IsCurrent && !savedZaap.FrigostLocked && _travelKamas >= savedZaap.Cost;
            var goSavedBtn = NativeUiHelper.MakeSecondaryButton(
                () => TravelToZaap(_savedZaapMapId),
                savedZaap != null && savedZaap.Cost > 0
                    ? LocalizationService.T("dofus_qol.hub.travel.go_saved_cost_btn", LocalizationService.FormatNumber(savedZaap.Cost))
                    : LocalizationService.T("dofus_qol.hub.travel.go_saved_btn"),
                canTravelSaved,
                13f);
            goSavedBtn.style.marginRight = new StyleLength(8f);
            btnRow.Add(goSavedBtn);

            bool canSaveHere = !_busy && !_travelInFight && _currentMapHasZaap && _travelCurrentMapId != _savedZaapMapId;
            var saveBtn = NativeUiHelper.MakeSecondaryButton(
                SaveCurrentZaap,
                LocalizationService.T("dofus_qol.hub.travel.save_pos_btn"),
                canSaveHere,
                13f);
            saveBtn.style.marginRight = new StyleLength(8f);
            btnRow.Add(saveBtn);

            bool canHaven = !_busy && !_travelInFight && (_travelInHavenBag || _travelLevel >= _havenBagMinLevel);
            string havenLabel = _travelInHavenBag
                ? LocalizationService.T("dofus_qol.hub.travel.exit_haven_btn")
                : (_travelLevel < _havenBagMinLevel
                    ? LocalizationService.T("dofus_qol.hub.travel.haven_level_req", _havenBagMinLevel)
                    : LocalizationService.T("dofus_qol.hub.travel.enter_haven_btn"));
            btnRow.Add(NativeUiHelper.MakePrimaryButton(ToggleHavenBag, havenLabel, canHaven, 13f, goldAccent: true));

            _travelTopCard.Add(btnRow);
        }

        private void RenderZaapFilters()
        {
            if (_zaapFilterRow == null) return;
            _zaapFilterRow.Clear();

            var allBtn = NativeUiHelper.MakeSegmentedOption(
                () => { _zaapOnlyFavorites = false; RenderZaapFilters(); RenderZaapsList(); },
                LocalizationService.T("dofus_qol.hub.travel.filter_all"),
                !_zaapOnlyFavorites,
                true,
                13f);
            allBtn.style.marginRight = new StyleLength(6f);
            _zaapFilterRow.Add(allBtn);

            _zaapFilterRow.Add(NativeUiHelper.MakeSegmentedOption(
                () => { _zaapOnlyFavorites = true; RenderZaapFilters(); RenderZaapsList(); },
                LocalizationService.T("dofus_qol.hub.travel.filter_favorites"),
                _zaapOnlyFavorites,
                true,
                13f));
        }

        private void RenderZaapsList()
        {
            if (_zaapsScroll == null) return;
            _zaapsScroll.Clear();

            string filter = (_zaapSearchText ?? "").Trim();
            var list = _zaaps
                .Where(z => (!_zaapOnlyFavorites || z.IsFavorite)
                            && (string.IsNullOrEmpty(filter)
                                || NativeUiHelper.GetSubAreaName(z.SubAreaId, z.SubAreaName).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                                || $"[{z.PosX},{z.PosY}]".IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderByDescending(z => z.IsFavorite)
                .ThenByDescending(z => z.IsSaved)
                .ThenBy(z => z.Cost)
                .ThenBy(z => NativeUiHelper.GetSubAreaName(z.SubAreaId, z.SubAreaName), StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (list.Count == 0)
            {
                var empty = NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.hub.travel.empty_zaaps"), 14f, false, NativeUiHelper.MutedText);
                empty.style.marginTop = new StyleLength(14f);
                empty.style.marginLeft = new StyleLength(8f);
                _zaapsScroll.Add(empty);
                return;
            }

            foreach (var z in list)
            {
                _zaapsScroll.Add(BuildZaapRow(z, compact: false));
            }
        }

        private void RenderFavoritesSidebar()
        {
            if (_favoriteZaapsScroll == null) return;
            _favoriteZaapsScroll.Clear();

            var favs = _zaaps
                .Where(z => z.IsFavorite)
                .OrderBy(z => NativeUiHelper.GetSubAreaName(z.SubAreaId, z.SubAreaName), StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (favs.Count == 0)
            {
                var empty = NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.hub.travel.no_favorites_hint"), 13f, false, NativeUiHelper.MutedText);
                empty.style.marginTop = new StyleLength(12f);
                empty.style.marginLeft = new StyleLength(6f);
                empty.style.marginRight = new StyleLength(6f);
                _favoriteZaapsScroll.Add(empty);
                return;
            }

            foreach (var z in favs)
            {
                _favoriteZaapsScroll.Add(BuildZaapRow(z, compact: true));
            }
        }

        private VisualElement BuildZaapRow(ZaapEntry z, bool compact)
        {
            var row = MakeItemRowContainer();

            if (!compact)
            {
                var starBtn = NativeUiHelper.MakeSecondaryButton(
                    () => ToggleFavoriteZaap(z.MapId),
                    z.IsFavorite ? "★" : "☆",
                    !_busy,
                    15f);
                starBtn.style.marginRight = new StyleLength(8f);
                starBtn.style.paddingTop = starBtn.style.paddingBottom = new StyleLength(3f);
                starBtn.style.paddingLeft = starBtn.style.paddingRight = new StyleLength(7f);
                if (z.IsFavorite)
                    NativeUiHelper.SetBorder(starBtn, 1f, NativeUiHelper.AccentGold);
                row.Add(starBtn);
            }

            var info = new VisualElement();
            info.style.flexGrow = new StyleFloat(1f);
            info.style.flexShrink = new StyleFloat(1f);
            info.style.marginRight = new StyleLength(8f);

            string subName = NativeUiHelper.GetSubAreaName(z.SubAreaId, z.SubAreaName);
            var title = NativeUiHelper.Label($"{subName} [{z.PosX}, {z.PosY}]", compact ? 13f : 14f, true, UnityEngine.Color.white);
            info.Add(title);

            string sub = compact
                ? (z.IsCurrent
                    ? LocalizationService.T("dofus_qol.hub.travel.current_tag")
                    : $"{LocalizationService.FormatNumber(z.Cost)} kamas")
                : LocalizationService.T("dofus_qol.hub.travel.zaap_subtitle", z.Level, LocalizationService.FormatNumber(z.Cost));
            var subLbl = NativeUiHelper.Label(sub, 12f, false, z.IsCurrent ? NativeUiHelper.AccentEmerald : NativeUiHelper.MutedText);
            info.Add(subLbl);
            row.Add(info);

            var right = new VisualElement();
            right.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            right.style.alignItems = new StyleEnum<Align>(Align.Center);
            right.style.flexShrink = new StyleFloat(0f);

            if (!compact && z.IsSaved)
                right.Add(MakeTagPill(LocalizationService.T("dofus_qol.hub.travel.saved_tag"), NativeUiHelper.AccentGold));

            if (z.FrigostLocked)
            {
                right.Add(MakeTagPill(LocalizationService.T("dofus_qol.hub.travel.frigost_tag"), NativeUiHelper.AccentCrimson));
            }
            else if (z.IsCurrent)
            {
                right.Add(MakeTagPill(LocalizationService.T("dofus_qol.hub.travel.current_tag"), NativeUiHelper.AccentEmerald));
            }
            else
            {
                bool canGo = !_busy && !_travelInFight && _travelKamas >= z.Cost;
                var goBtn = NativeUiHelper.MakePrimaryButton(
                    () => TravelToZaap(z.MapId),
                    LocalizationService.T("dofus_qol.hub.travel.travel_btn"),
                    canGo,
                    12f);
                goBtn.style.paddingTop = goBtn.style.paddingBottom = new StyleLength(4f);
                goBtn.style.paddingLeft = goBtn.style.paddingRight = new StyleLength(10f);
                right.Add(goBtn);
            }

            row.Add(right);
            return row;
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SUB-TAB 3: TEAM UTILITIES (ALMANAX & AUTO-HEAL)
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureUtilitiesShell()
        {
            if (_bodyHost == null) return;
            if (_utilitiesShell != null && NativeUiHelper.IsChildOf(_utilitiesShell, _bodyHost)) return;
            DetachShell(ref _utilitiesShell);

            _utilitiesShell = new VisualElement();
            _utilitiesShell.style.flexGrow = new StyleFloat(1f);
            _utilitiesShell.style.minHeight = new StyleLength(0f);
            _utilitiesShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);

            // Top Banner Row: Dungeon Penultimate Room Skip + Free & Unlimited Dungeon Entry (side by side)
            _dungeonCardsRow = new VisualElement();
            _dungeonCardsRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _dungeonCardsRow.style.flexShrink = new StyleFloat(0f);
            _dungeonCardsRow.style.marginBottom = new StyleLength(8f);

            // Card 1: Dungeon Penultimate Room Skip
            _dungeonSkipCard = new VisualElement();
            _dungeonSkipCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _dungeonSkipCard.style.flexGrow = new StyleFloat(1f);
            _dungeonSkipCard.style.flexBasis = new StyleLength(0f);
            _dungeonSkipCard.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            _dungeonSkipCard.style.paddingLeft = _dungeonSkipCard.style.paddingRight = new StyleLength(10f);
            _dungeonSkipCard.style.paddingTop = _dungeonSkipCard.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_dungeonSkipCard, 5f);
            NativeUiHelper.SetBorder(_dungeonSkipCard, 1f, NativeUiHelper.BorderSubtle);

            var skipHdrRow = new VisualElement();
            skipHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            skipHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            skipHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            skipHdrRow.style.marginBottom = new StyleLength(4f);
            skipHdrRow.style.flexShrink = new StyleFloat(0f);

            skipHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.util.dungeon_skip_title"), NativeUiHelper.AccentGold, 15f));
            _dungeonSkipToggleHost = new VisualElement();
            _dungeonSkipToggleHost.style.flexShrink = new StyleFloat(0f);
            skipHdrRow.Add(_dungeonSkipToggleHost);
            _dungeonSkipCard.Add(skipHdrRow);

            _dungeonSkipCard.Add(NativeUiHelper.MakeMultilineLabel(
                LocalizationService.T("dofus_qol.hub.util.dungeon_skip_rules"),
                13f,
                false,
                NativeUiHelper.MutedText));
            _dungeonCardsRow.Add(_dungeonSkipCard);

            _dungeonCardsSep = new VisualElement();
            _dungeonCardsSep.style.width = new StyleLength(10f);
            _dungeonCardsSep.style.flexShrink = new StyleFloat(0f);
            _dungeonCardsRow.Add(_dungeonCardsSep);

            // Card 2: Free and Unlimited Dungeon Entry
            _freeDungeonEntryCard = new VisualElement();
            _freeDungeonEntryCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _freeDungeonEntryCard.style.flexGrow = new StyleFloat(1f);
            _freeDungeonEntryCard.style.flexBasis = new StyleLength(0f);
            _freeDungeonEntryCard.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            _freeDungeonEntryCard.style.paddingLeft = _freeDungeonEntryCard.style.paddingRight = new StyleLength(10f);
            _freeDungeonEntryCard.style.paddingTop = _freeDungeonEntryCard.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_freeDungeonEntryCard, 5f);
            NativeUiHelper.SetBorder(_freeDungeonEntryCard, 1f, NativeUiHelper.BorderSubtle);

            var freeHdrRow = new VisualElement();
            freeHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            freeHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            freeHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            freeHdrRow.style.marginBottom = new StyleLength(4f);
            freeHdrRow.style.flexShrink = new StyleFloat(0f);

            freeHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.util.free_dungeon_title"), NativeUiHelper.AccentEmerald, 15f));
            _freeDungeonEntryToggleHost = new VisualElement();
            _freeDungeonEntryToggleHost.style.flexShrink = new StyleFloat(0f);
            freeHdrRow.Add(_freeDungeonEntryToggleHost);
            _freeDungeonEntryCard.Add(freeHdrRow);

            _freeDungeonEntryCard.Add(NativeUiHelper.MakeMultilineLabel(
                LocalizationService.T("dofus_qol.hub.util.free_dungeon_rules"),
                13f,
                false,
                NativeUiHelper.MutedText));
            _dungeonCardsRow.Add(_freeDungeonEntryCard);

            _utilitiesShell.Add(_dungeonCardsRow);

            // Second Banner Row: Universal Workbench + Account-Wide Professions
            _featureCardsRow = new VisualElement();
            _featureCardsRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _featureCardsRow.style.flexShrink = new StyleFloat(0f);
            _featureCardsRow.style.marginBottom = new StyleLength(8f);

            // Card 3: Universal Workbench in Haven Bag
            _universalWorkbenchCard = new VisualElement();
            _universalWorkbenchCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _universalWorkbenchCard.style.flexGrow = new StyleFloat(1f);
            _universalWorkbenchCard.style.flexBasis = new StyleLength(0f);
            _universalWorkbenchCard.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            _universalWorkbenchCard.style.paddingLeft = _universalWorkbenchCard.style.paddingRight = new StyleLength(10f);
            _universalWorkbenchCard.style.paddingTop = _universalWorkbenchCard.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_universalWorkbenchCard, 5f);
            NativeUiHelper.SetBorder(_universalWorkbenchCard, 1f, NativeUiHelper.BorderSubtle);

            var wbHdrRow = new VisualElement();
            wbHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            wbHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            wbHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            wbHdrRow.style.marginBottom = new StyleLength(4f);
            wbHdrRow.style.flexShrink = new StyleFloat(0f);

            wbHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.util.workbench_title"), NativeUiHelper.AccentGold, 15f));
            _universalWorkbenchToggleHost = new VisualElement();
            _universalWorkbenchToggleHost.style.flexShrink = new StyleFloat(0f);
            wbHdrRow.Add(_universalWorkbenchToggleHost);
            _universalWorkbenchCard.Add(wbHdrRow);

            _universalWorkbenchCard.Add(NativeUiHelper.MakeMultilineLabel(
                LocalizationService.T("dofus_qol.hub.util.workbench_rules"),
                13f,
                false,
                NativeUiHelper.MutedText));
            _featureCardsRow.Add(_universalWorkbenchCard);

            _accountJobsCardsSep = new VisualElement();
            _accountJobsCardsSep.style.width = new StyleLength(10f);
            _accountJobsCardsSep.style.flexShrink = new StyleFloat(0f);
            _featureCardsRow.Add(_accountJobsCardsSep);

            // Card 4: Account-Wide Professions
            _accountWideJobsCard = new VisualElement();
            _accountWideJobsCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _accountWideJobsCard.style.flexGrow = new StyleFloat(1f);
            _accountWideJobsCard.style.flexBasis = new StyleLength(0f);
            _accountWideJobsCard.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            _accountWideJobsCard.style.paddingLeft = _accountWideJobsCard.style.paddingRight = new StyleLength(10f);
            _accountWideJobsCard.style.paddingTop = _accountWideJobsCard.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_accountWideJobsCard, 5f);
            NativeUiHelper.SetBorder(_accountWideJobsCard, 1f, NativeUiHelper.BorderSubtle);

            var jobsHdrRow = new VisualElement();
            jobsHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            jobsHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            jobsHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            jobsHdrRow.style.marginBottom = new StyleLength(4f);
            jobsHdrRow.style.flexShrink = new StyleFloat(0f);

            jobsHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.util.account_jobs_title"), NativeUiHelper.AccentEmerald, 15f));
            _accountWideJobsToggleHost = new VisualElement();
            _accountWideJobsToggleHost.style.flexShrink = new StyleFloat(0f);
            jobsHdrRow.Add(_accountWideJobsToggleHost);
            _accountWideJobsCard.Add(jobsHdrRow);

            _accountWideJobsCard.Add(NativeUiHelper.MakeMultilineLabel(
                LocalizationService.T("dofus_qol.hub.util.account_jobs_rules"),
                13f,
                false,
                NativeUiHelper.MutedText));
            _featureCardsRow.Add(_accountWideJobsCard);

            _utilitiesShell.Add(_featureCardsRow);

            _teamUtilitiesColumnsRow = new VisualElement();
            _teamUtilitiesColumnsRow.style.flexGrow = new StyleFloat(1f);
            _teamUtilitiesColumnsRow.style.minHeight = new StyleLength(0f);
            _teamUtilitiesColumnsRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);

            // Left Column: Daily Almanax
            var left = new VisualElement();
            left.style.flexGrow = new StyleFloat(0.95f);
            left.style.flexBasis = new StyleLength(0f);
            left.style.minHeight = new StyleLength(0f);
            left.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            left.style.paddingLeft = left.style.paddingRight = new StyleLength(10f);
            left.style.paddingTop = left.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(left, 5f);
            NativeUiHelper.SetBorder(left, 1f, NativeUiHelper.BorderSubtle);

            var almHdrRow = new VisualElement();
            almHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            almHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            almHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            almHdrRow.style.marginBottom = new StyleLength(8f);
            almHdrRow.style.flexShrink = new StyleFloat(0f);

            almHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.util.almanax_title"), NativeUiHelper.AccentGold, 15f));
            _almanaxDateBadge = NativeUiHelper.Label("", 13f, true, NativeUiHelper.AccentGold);
            almHdrRow.Add(_almanaxDateBadge);
            left.Add(almHdrRow);

            _almanaxOfferingHost = new VisualElement();
            _almanaxOfferingHost.style.flexShrink = new StyleFloat(0f);
            _almanaxOfferingHost.style.marginBottom = new StyleLength(8f);
            left.Add(_almanaxOfferingHost);

            _almanaxBonusesHost = new VisualElement();
            _almanaxBonusesHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _almanaxBonusesHost.style.flexShrink = new StyleFloat(0f);
            _almanaxBonusesHost.style.marginBottom = new StyleLength(8f);
            left.Add(_almanaxBonusesHost);

            var almHeroesTitle = NativeUiHelper.Label(LocalizationService.T("dofus_qol.hub.util.almanax_team_status"), 13f, true, NativeUiHelper.MutedText);
            almHeroesTitle.style.marginBottom = new StyleLength(4f);
            almHeroesTitle.style.flexShrink = new StyleFloat(0f);
            left.Add(almHeroesTitle);

            _almanaxHeroesScroll = CreateWellScroll();
            left.Add(_almanaxHeroesScroll);
            _teamUtilitiesColumnsRow.Add(left);

            var sep = new VisualElement();
            sep.style.width = new StyleLength(10f);
            sep.style.flexShrink = new StyleFloat(0f);
            _teamUtilitiesColumnsRow.Add(sep);

            // Right Column: Consumable Auto-Heal
            var right = new VisualElement();
            right.style.flexGrow = new StyleFloat(1.05f);
            right.style.flexBasis = new StyleLength(0f);
            right.style.minHeight = new StyleLength(0f);
            right.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            right.style.paddingLeft = right.style.paddingRight = new StyleLength(10f);
            right.style.paddingTop = right.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(right, 5f);
            NativeUiHelper.SetBorder(right, 1f, NativeUiHelper.BorderSubtle);

            var healHdrRow = new VisualElement();
            healHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            healHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            healHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            healHdrRow.style.marginBottom = new StyleLength(6f);
            healHdrRow.style.flexShrink = new StyleFloat(0f);

            healHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.hub.util.heal_title"), NativeUiHelper.AccentEmerald, 15f));
            _autoHealToggleHost = new VisualElement();
            _autoHealToggleHost.style.flexShrink = new StyleFloat(0f);
            healHdrRow.Add(_autoHealToggleHost);
            right.Add(healHdrRow);

            var rulesCard = new VisualElement();
            rulesCard.style.flexShrink = new StyleFloat(0f);
            rulesCard.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            rulesCard.style.paddingLeft = rulesCard.style.paddingRight = new StyleLength(10f);
            rulesCard.style.paddingTop = rulesCard.style.paddingBottom = new StyleLength(7f);
            rulesCard.style.marginBottom = new StyleLength(8f);
            NativeUiHelper.Round(rulesCard, 4f);
            NativeUiHelper.SetBorder(rulesCard, 1f, NativeUiHelper.BorderSubtle);
            rulesCard.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.hub.util.heal_rules"), 13f, false, NativeUiHelper.MutedText));
            right.Add(rulesCard);

            var teamHpTitle = NativeUiHelper.Label(LocalizationService.T("dofus_qol.hub.util.team_hp_title"), 13f, true, NativeUiHelper.MutedText);
            teamHpTitle.style.marginBottom = new StyleLength(4f);
            teamHpTitle.style.flexShrink = new StyleFloat(0f);
            right.Add(teamHpTitle);

            _teamLifeScroll = CreateWellScroll();
            _teamLifeScroll.style.flexGrow = new StyleFloat(0.85f);
            _teamLifeScroll.style.marginBottom = new StyleLength(8f);
            right.Add(_teamLifeScroll);

            var consTitle = NativeUiHelper.Label(LocalizationService.T("dofus_qol.hub.util.consumables_title"), 13f, true, NativeUiHelper.MutedText);
            consTitle.style.marginBottom = new StyleLength(4f);
            consTitle.style.flexShrink = new StyleFloat(0f);
            right.Add(consTitle);

            _consumablesScroll = CreateWellScroll();
            _consumablesScroll.style.flexGrow = new StyleFloat(1f);
            _consumablesScroll.style.marginBottom = new StyleLength(8f);
            right.Add(_consumablesScroll);

            var healFooter = new VisualElement();
            healFooter.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            healFooter.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            healFooter.style.alignItems = new StyleEnum<Align>(Align.Center);
            healFooter.style.flexShrink = new StyleFloat(0f);

            _lastHealLabel = NativeUiHelper.MakeMultilineLabel("", 13f, false, NativeUiHelper.MutedText);
            _lastHealLabel.style.flexGrow = new StyleFloat(1f);
            _lastHealLabel.style.marginRight = new StyleLength(10f);
            healFooter.Add(_lastHealLabel);

            _healNowHost = new VisualElement();
            _healNowHost.style.flexShrink = new StyleFloat(0f);
            healFooter.Add(_healNowHost);

            right.Add(healFooter);
            _teamUtilitiesColumnsRow.Add(right);
            _utilitiesShell.Add(_teamUtilitiesColumnsRow);
            _bodyHost.Add(_utilitiesShell);
        }

        private void RenderDungeonCards()
        {
            if (_dungeonCardsRow == null || _dungeonCardsSep == null || _dungeonSkipCard == null || _dungeonSkipToggleHost == null
                || _freeDungeonEntryCard == null || _freeDungeonEntryToggleHost == null
                || _featureCardsRow == null || _accountJobsCardsSep == null
                || _universalWorkbenchCard == null || _universalWorkbenchToggleHost == null
                || _accountWideJobsCard == null || _accountWideJobsToggleHost == null
                || _teamUtilitiesColumnsRow == null)
                return;

            bool showSkip = _flags.DungeonSkip;
            bool showFree = _flags.FreeDungeonEntry;
            bool showWorkbench = _flags.UniversalWorkbench;
            bool showAccountJobs = _flags.AccountWideJobs;

            _dungeonCardsRow.style.display = new StyleEnum<DisplayStyle>(showSkip || showFree ? DisplayStyle.Flex : DisplayStyle.None);
            _dungeonSkipCard.style.display = new StyleEnum<DisplayStyle>(showSkip ? DisplayStyle.Flex : DisplayStyle.None);
            _freeDungeonEntryCard.style.display = new StyleEnum<DisplayStyle>(showFree ? DisplayStyle.Flex : DisplayStyle.None);
            _dungeonCardsSep.style.display = new StyleEnum<DisplayStyle>(showSkip && showFree ? DisplayStyle.Flex : DisplayStyle.None);

            _featureCardsRow.style.display = new StyleEnum<DisplayStyle>(showWorkbench || showAccountJobs ? DisplayStyle.Flex : DisplayStyle.None);
            _universalWorkbenchCard.style.display = new StyleEnum<DisplayStyle>(showWorkbench ? DisplayStyle.Flex : DisplayStyle.None);
            _accountWideJobsCard.style.display = new StyleEnum<DisplayStyle>(showAccountJobs ? DisplayStyle.Flex : DisplayStyle.None);
            _accountJobsCardsSep.style.display = new StyleEnum<DisplayStyle>(showWorkbench && showAccountJobs ? DisplayStyle.Flex : DisplayStyle.None);

            _teamUtilitiesColumnsRow.style.display = new StyleEnum<DisplayStyle>(_flags.TeamUtilities ? DisplayStyle.Flex : DisplayStyle.None);

            if (showSkip)
            {
                _dungeonSkipToggleHost.Clear();
                string skipText = _dungeonSkipEnabled
                    ? LocalizationService.T("dofus_qol.hub.util.dungeon_skip_on")
                    : LocalizationService.T("dofus_qol.hub.util.dungeon_skip_off");
                var skipBtn = _dungeonSkipEnabled
                    ? NativeUiHelper.MakePrimaryButton(ToggleDungeonSkip, skipText, !_busy, 13f)
                    : NativeUiHelper.MakeSecondaryButton(ToggleDungeonSkip, skipText, !_busy, 13f);
                _dungeonSkipToggleHost.Add(skipBtn);
            }

            if (showFree)
            {
                _freeDungeonEntryToggleHost.Clear();
                string freeText = _freeDungeonEntryEnabled
                    ? LocalizationService.T("dofus_qol.hub.util.free_dungeon_on")
                    : LocalizationService.T("dofus_qol.hub.util.free_dungeon_off");
                var freeBtn = _freeDungeonEntryEnabled
                    ? NativeUiHelper.MakePrimaryButton(ToggleFreeDungeonEntry, freeText, !_busy, 13f)
                    : NativeUiHelper.MakeSecondaryButton(ToggleFreeDungeonEntry, freeText, !_busy, 13f);
                _freeDungeonEntryToggleHost.Add(freeBtn);
            }

            if (showWorkbench)
            {
                _universalWorkbenchToggleHost.Clear();
                string wbText = _universalWorkbenchEnabled
                    ? LocalizationService.T("dofus_qol.hub.util.workbench_on")
                    : LocalizationService.T("dofus_qol.hub.util.workbench_off");
                var wbBtn = _universalWorkbenchEnabled
                    ? NativeUiHelper.MakePrimaryButton(ToggleUniversalWorkbench, wbText, !_busy, 13f)
                    : NativeUiHelper.MakeSecondaryButton(ToggleUniversalWorkbench, wbText, !_busy, 13f);
                _universalWorkbenchToggleHost.Add(wbBtn);
            }

            if (showAccountJobs)
            {
                _accountWideJobsToggleHost.Clear();
                string jobsText = _accountWideJobsEnabled
                    ? LocalizationService.T("dofus_qol.hub.util.account_jobs_on")
                    : LocalizationService.T("dofus_qol.hub.util.account_jobs_off");
                var jobsBtn = _accountWideJobsEnabled
                    ? NativeUiHelper.MakePrimaryButton(ToggleAccountWideJobs, jobsText, !_busy, 13f)
                    : NativeUiHelper.MakeSecondaryButton(ToggleAccountWideJobs, jobsText, !_busy, 13f);
                _accountWideJobsToggleHost.Add(jobsBtn);
            }
        }

        private void RenderAlmanaxColumn()
        {
            if (_almanaxDateBadge == null || _almanaxOfferingHost == null || _almanaxBonusesHost == null || _almanaxHeroesScroll == null)
                return;

            _almanaxDateBadge.text = string.IsNullOrEmpty(_almanaxDateText) ? "" : _almanaxDateText;
            _almanaxOfferingHost.Clear();
            _almanaxBonusesHost.Clear();
            _almanaxHeroesScroll.Clear();

            if (!_almanaxAvailable)
            {
                _almanaxOfferingHost.Add(NativeUiHelper.MakeMultilineLabel(
                    LocalizationService.T("dofus_qol.hub.util.almanax_unavailable"),
                    14f,
                    false,
                    NativeUiHelper.MutedText));
                return;
            }

            // Offering card
            var offCard = new VisualElement();
            offCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            offCard.style.alignItems = new StyleEnum<Align>(Align.Center);
            offCard.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            offCard.style.paddingLeft = offCard.style.paddingRight = new StyleLength(10f);
            offCard.style.paddingTop = offCard.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(offCard, 4f);
            NativeUiHelper.SetBorder(offCard, 1f, NativeUiHelper.BorderSubtle);

            var (offName, offIcon) = _almanaxOfferingGid > 0
                ? NativeUiHelper.ItemOf(_almanaxOfferingGid)
                : ("-", 0);
            if (string.IsNullOrEmpty(offName)) offName = "#" + _almanaxOfferingGid;

            var tile = NativeUiHelper.IconTile(offIcon, 36f);
            tile.style.marginRight = new StyleLength(10f);
            offCard.Add(tile);

            var offCol = new VisualElement();
            offCol.style.flexGrow = new StyleFloat(1f);
            offCol.Add(NativeUiHelper.Label(
                LocalizationService.T("dofus_qol.hub.util.almanax_offering", _almanaxOfferingCount, offName),
                14f,
                true,
                UnityEngine.Color.white));
            offCol.Add(NativeUiHelper.Label(
                LocalizationService.T("dofus_qol.hub.util.almanax_stock",
                    LocalizationService.FormatNumber(_almanaxTeamBagQty),
                    LocalizationService.FormatNumber(_almanaxBankQty)),
                13f,
                false,
                NativeUiHelper.AccentEmerald));
            offCard.Add(offCol);
            AttachTooltipHandlers(offCard, _almanaxOfferingGid, null, _almanaxOfferingCount, 0);
            _almanaxOfferingHost.Add(offCard);

            // Bonuses
            var bonusesHdr = NativeUiHelper.Label(LocalizationService.T("dofus_qol.hub.util.almanax_bonuses"), 13f, true, NativeUiHelper.MutedText);
            bonusesHdr.style.marginBottom = new StyleLength(4f);
            _almanaxBonusesHost.Add(bonusesHdr);

            if (_almanaxBonuses.Count == 0)
            {
                _almanaxBonusesHost.Add(NativeUiHelper.Label("-", 13f, false, NativeUiHelper.MutedText));
            }
            else
            {
                foreach (var b in _almanaxBonuses)
                {
                    var pill = new VisualElement();
                    pill.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceBannerBg);
                    pill.style.paddingLeft = pill.style.paddingRight = new StyleLength(8f);
                    pill.style.paddingTop = pill.style.paddingBottom = new StyleLength(4f);
                    pill.style.marginBottom = new StyleLength(4f);
                    NativeUiHelper.Round(pill, 4f);
                    NativeUiHelper.SetBorder(pill, 1f, new UnityEngine.Color(NativeUiHelper.AccentGold.r, NativeUiHelper.AccentGold.g, NativeUiHelper.AccentGold.b, 0.5f));
                    pill.Add(NativeUiHelper.MakeMultilineLabel(FormatAlmanaxBonus(b.Type, b.Amount), 13f, true, NativeUiHelper.AccentGold));
                    _almanaxBonusesHost.Add(pill);
                }
            }

            // Heroes
            foreach (var h in _almanaxHeroes)
            {
                var row = MakeItemRowContainer();
                var leftInfo = new VisualElement();
                leftInfo.style.flexGrow = new StyleFloat(1f);
                leftInfo.Add(NativeUiHelper.Label($"{h.Name} ({LocalizationService.T("dofus_qol.hub.level_short", h.Level)})", 14f, true, UnityEngine.Color.white));
                leftInfo.Add(NativeUiHelper.Label(
                    LocalizationService.T("dofus_qol.hub.util.hero_offering_bag", h.BagQty, _almanaxOfferingCount),
                    12f,
                    false,
                    NativeUiHelper.MutedText));
                row.Add(leftInfo);

                string tag;
                UnityEngine.Color tagCol;
                if (h.DoneToday)
                {
                    tag = LocalizationService.T("dofus_qol.hub.util.almanax_done");
                    tagCol = NativeUiHelper.AccentEmerald;
                }
                else if (h.TooLow)
                {
                    tag = LocalizationService.T("dofus_qol.hub.util.almanax_min_level");
                    tagCol = NativeUiHelper.MutedText;
                }
                else if (h.InProgress)
                {
                    tag = LocalizationService.T("dofus_qol.hub.util.almanax_in_progress");
                    tagCol = NativeUiHelper.AccentGold;
                }
                else
                {
                    tag = LocalizationService.T("dofus_qol.hub.util.almanax_pending");
                    tagCol = NativeUiHelper.AccentAmber;
                }
                row.Add(MakeTagPill(tag, tagCol));
                _almanaxHeroesScroll.Add(row);
            }
        }

        private void RenderAutoHealColumn()
        {
            if (_autoHealToggleHost == null || _teamLifeScroll == null || _consumablesScroll == null || _lastHealLabel == null || _healNowHost == null)
                return;

            _autoHealToggleHost.Clear();
            string toggleText = _autoHealEnabled
                ? LocalizationService.T("dofus_qol.hub.util.auto_heal_on")
                : LocalizationService.T("dofus_qol.hub.util.auto_heal_off");
            var toggleBtn = _autoHealEnabled
                ? NativeUiHelper.MakePrimaryButton(ToggleAutoHeal, toggleText, !_busy, 13f)
                : NativeUiHelper.MakeSecondaryButton(ToggleAutoHeal, toggleText, !_busy, 13f);
            _autoHealToggleHost.Add(toggleBtn);

            _teamLifeScroll.Clear();
            foreach (var m in _teamLife)
            {
                var row = MakeItemRowContainer();
                row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                row.style.alignItems = new StyleEnum<Align>(Align.Stretch);

                var top = new VisualElement();
                top.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                top.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                top.style.marginBottom = new StyleLength(4f);

                string nameText = m.IsMaster ? $"{m.Name} ({LocalizationService.T("dofus_qol.hub.leader_tag")})" : m.Name;
                top.Add(NativeUiHelper.Label(nameText, 14f, true, UnityEngine.Color.white));

                string hpText = m.InFight
                    ? LocalizationService.T("dofus_qol.hub.util.in_fight_tag")
                    : $"{LocalizationService.FormatNumber(m.CurrentHp)} / {LocalizationService.FormatNumber(m.MaxHp)}";
                UnityEngine.Color hpCol = m.MissingHp == 0 ? NativeUiHelper.AccentEmerald : NativeUiHelper.AccentAmber;
                top.Add(NativeUiHelper.Label(hpText, 13f, true, hpCol));
                row.Add(top);

                var track = new VisualElement();
                track.style.height = new StyleLength(6f);
                track.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
                NativeUiHelper.Round(track, 3f);

                float pct = m.MaxHp > 0 ? Math.Clamp(100f * m.CurrentHp / m.MaxHp, 0f, 100f) : 100f;
                var fill = new VisualElement();
                fill.style.height = new StyleLength(6f);
                fill.style.width = new StyleLength(new Length(pct, LengthUnit.Percent));
                fill.style.backgroundColor = new StyleColor(m.MissingHp == 0 ? NativeUiHelper.AccentEmerald : NativeUiHelper.AccentAmber);
                NativeUiHelper.Round(fill, 3f);
                track.Add(fill);
                row.Add(track);

                _teamLifeScroll.Add(row);
            }

            _consumablesScroll.Clear();
            if (_consumables.Count == 0)
            {
                var empty = NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.hub.util.no_consumables"), 13f, false, NativeUiHelper.AccentAmber);
                empty.style.marginTop = new StyleLength(12f);
                empty.style.marginLeft = new StyleLength(8f);
                empty.style.marginRight = new StyleLength(8f);
                _consumablesScroll.Add(empty);
            }
            else
            {
                foreach (var c in _consumables)
                {
                    var row = MakeItemRowContainer();
                    var tile = NativeUiHelper.IconTile(c.IconId, 30f);
                    tile.style.marginRight = new StyleLength(8f);
                    row.Add(tile);

                    var info = new VisualElement();
                    info.style.flexGrow = new StyleFloat(1f);
                    info.Add(NativeUiHelper.Label($"{c.Name} x{LocalizationService.FormatNumber(c.Quantity)}", 14f, true, UnityEngine.Color.white));
                    string range = c.MaxHeal > c.MinHeal ? $"{c.MinHeal}-{c.MaxHeal}" : c.MinHeal.ToString();
                    info.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.hub.util.heal_amount", range), 12f, false, NativeUiHelper.AccentEmerald));
                    row.Add(info);

                    if (c.Locked)
                        row.Add(MakeTagPill(LocalizationService.T("dofus_qol.hub.locked_tag"), NativeUiHelper.AccentAmber));

                    AttachTooltipHandlers(row, c.Gid, null, c.Quantity, 0);
                    _consumablesScroll.Add(row);
                }
            }

            _lastHealLabel.text = _lastHealLine;

            _healNowHost.Clear();
            bool anyWounded = _teamLife.Any(m => m.MissingHp > 0 && !m.InFight);
            bool anyInFight = _teamLife.Any(m => m.IsMaster && m.InFight);
            bool canHeal = !_busy && !anyInFight && anyWounded && _consumables.Count > 0;
            _healNowHost.Add(NativeUiHelper.MakePrimaryButton(
                HealTeamNow,
                LocalizationService.T("dofus_qol.hub.util.heal_now_btn"),
                canHeal,
                14f));
        }

        private string FormatAlmanaxBonus(int type, int amount)
        {
            string key = "dofus_qol.hub.almanax.bonus." + type;
            string translated = LocalizationService.T(key, amount);
            if (!string.IsNullOrEmpty(translated) && translated != key)
                return translated;
            return LocalizationService.T("dofus_qol.hub.almanax.bonus.generic", amount, type);
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SERVER ACTIONS
        // ─────────────────────────────────────────────────────────────────────────────

        private void LoadBankState()
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/bank/state");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    _lastHttpCode = code;
                    if (_root == null) return;

                    if (code == 200 && body is JsonElement b)
                    {
                        _bankKamas = Long(b, "bankKamas");
                        _bankItems.Clear();
                        if (b.TryGetProperty("bankItems", out var bArr) && bArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var it in bArr.EnumerateArray())
                            {
                                int gid = Int(it, "gid");
                                var (name, icon) = NativeUiHelper.ItemOf(gid);
                                _bankItems.Add(new BankItemEntry
                                {
                                    Uid = Long(it, "uid"),
                                    Gid = gid,
                                    Name = string.IsNullOrEmpty(name) ? ("#" + gid) : name,
                                    IconId = icon,
                                    Quantity = Int(it, "quantity"),
                                    TypeId = Int(it, "typeId"),
                                    Category = Str(it, "category"),
                                    UnitWeight = Int(it, "unitWeight"),
                                    Effects = it.TryGetProperty("effects", out var ef) ? ef.Clone() : null
                                });
                            }
                        }

                        _bankHeroes.Clear();
                        if (b.TryGetProperty("heroes", out var hArr) && hArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var h in hArr.EnumerateArray())
                            {
                                var hero = new BankHeroInfo
                                {
                                    CharacterId = Long(h, "characterId"),
                                    Name = Str(h, "name"),
                                    Level = Int(h, "level"),
                                    IsMaster = Bool(h, "isMaster"),
                                    InFight = Bool(h, "inFight"),
                                    Kamas = Long(h, "kamas"),
                                    PodsCarried = Long(h, "podsCarried"),
                                    PodsCapacity = Long(h, "podsCapacity")
                                };
                                if (h.TryGetProperty("bagItems", out var bagArr) && bagArr.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var it in bagArr.EnumerateArray())
                                    {
                                        int gid = Int(it, "gid");
                                        var (name, icon) = NativeUiHelper.ItemOf(gid);
                                        hero.BagItems.Add(new BagItemEntry
                                        {
                                            Uid = Long(it, "uid"),
                                            Gid = gid,
                                            Name = string.IsNullOrEmpty(name) ? ("#" + gid) : name,
                                            IconId = icon,
                                            Quantity = Int(it, "quantity"),
                                            TypeId = Int(it, "typeId"),
                                            Category = Str(it, "category"),
                                            UnitWeight = Int(it, "unitWeight"),
                                            Locked = Bool(it, "locked"),
                                            CharacterBound = Bool(it, "characterBound"),
                                            Effects = it.TryGetProperty("effects", out var ef) ? ef.Clone() : null
                                        });
                                    }
                                }
                                _bankHeroes.Add(hero);
                            }
                        }

                        if (_bankHeroes.Count > 0 && !_bankHeroes.Any(h => h.CharacterId == _selectedBankHeroId))
                            _selectedBankHeroId = _bankHeroes[0].CharacterId;
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }

                    RefreshHeaderStatus();
                    RenderCachedState();
                });
            });
        }

        private void DepositBankItem(long heroId, long uid, int quantity)
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/bank/deposit", new Dictionary<string, object>
                {
                    ["characterId"] = heroId,
                    ["objectUid"] = uid,
                    ["quantity"] = quantity
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadBankState();
                });
            });
        }

        private void WithdrawBankItem(long bankUid, int quantity)
        {
            var hero = _bankHeroes.FirstOrDefault(h => h.CharacterId == _selectedBankHeroId) ?? _bankHeroes.FirstOrDefault();
            if (_busy || hero == null) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/bank/withdraw", new Dictionary<string, object>
                {
                    ["targetCharacterId"] = hero.CharacterId,
                    ["bankUid"] = bankUid,
                    ["quantity"] = quantity
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadBankState();
                });
            });
        }

        private void DepositBankBatch(string mode)
        {
            var hero = _bankHeroes.FirstOrDefault(h => h.CharacterId == _selectedBankHeroId) ?? _bankHeroes.FirstOrDefault();
            if (_busy || hero == null) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/bank/deposit-batch", new Dictionary<string, object>
                {
                    ["characterId"] = hero.CharacterId,
                    ["mode"] = mode,
                    ["category"] = _bankCategory
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadBankState();
                });
            });
        }

        private void MoveKamas(bool deposit)
        {
            var hero = _bankHeroes.FirstOrDefault(h => h.CharacterId == _selectedBankHeroId) ?? _bankHeroes.FirstOrDefault();
            if (_busy || hero == null) return;
            if (!long.TryParse((_kamasAmountText ?? "").Trim(), out long amount) || amount <= 0)
            {
                SetFeedback(LocalizationService.T("dofus_qol.error.invalid_request"), true);
                return;
            }

            long signed = deposit ? amount : -amount;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/bank/kamas", new Dictionary<string, object>
                {
                    ["characterId"] = hero.CharacterId,
                    ["amount"] = signed
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadBankState();
                });
            });
        }

        private void LoadTravelState()
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/travel/state");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    _lastHttpCode = code;
                    if (_root == null) return;

                    if (code == 200 && body is JsonElement b)
                    {
                        _travelInFight = Bool(b, "inFight");
                        _travelLevel = Int(b, "level");
                        _travelKamas = Long(b, "kamas");
                        _travelCurrentMapId = Long(b, "currentMapId");
                        _travelCurrentSubAreaId = Int(b, "currentSubAreaId");
                        _travelCurrentSubAreaName = Str(b, "currentSubAreaName");
                        _travelCurrentX = Int(b, "currentX");
                        _travelCurrentY = Int(b, "currentY");
                        _travelInHavenBag = Bool(b, "inHavenBag");
                        _havenBagMinLevel = Math.Max(1, Int(b, "havenBagMinLevel"));
                        _currentMapHasZaap = Bool(b, "currentMapHasZaap");
                        _savedZaapMapId = Long(b, "savedMapId");
                        _savedZaapName = Str(b, "savedSubAreaName");

                        _zaaps.Clear();
                        if (b.TryGetProperty("zaaps", out var zArr) && zArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var z in zArr.EnumerateArray())
                            {
                                _zaaps.Add(new ZaapEntry
                                {
                                    MapId = Long(z, "mapId"),
                                    SubAreaId = Int(z, "subAreaId"),
                                    SubAreaName = Str(z, "subAreaName"),
                                    PosX = Int(z, "posX"),
                                    PosY = Int(z, "posY"),
                                    Level = Int(z, "level"),
                                    Cost = Long(z, "cost"),
                                    IsFavorite = Bool(z, "isFavorite"),
                                    IsSaved = Bool(z, "isSaved"),
                                    IsCurrent = Bool(z, "isCurrent"),
                                    FrigostLocked = Bool(z, "frigostLocked")
                                });
                            }
                        }
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }

                    RefreshHeaderStatus();
                    RenderCachedState();
                });
            });
        }

        private void ToggleFavoriteZaap(long mapId)
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/travel/favorite", new Dictionary<string, object>
                {
                    ["mapId"] = mapId
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        bool fav = Bool(b, "favorite");
                        var target = _zaaps.FirstOrDefault(z => z.MapId == mapId);
                        if (target != null) target.IsFavorite = fav;
                        if (b.TryGetProperty("messageKey", out _))
                            SetFeedback(LocalizationService.FormatServerMessage(b), false);
                        RefreshHeaderStatus();
                        RenderCachedState();
                        return;
                    }
                    LoadTravelState();
                });
            });
        }

        private void TravelToZaap(long mapId)
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/travel/zaap", new Dictionary<string, object>
                {
                    ["mapId"] = mapId
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadTravelState();
                });
            });
        }

        private void SaveCurrentZaap()
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/travel/save-zaap");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadTravelState();
                });
            });
        }

        private void ToggleHavenBag()
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/travel/haven-bag");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadTravelState();
                });
            });
        }

        private void LoadUtilitiesState()
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/utilities/state");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    _lastHttpCode = code;
                    if (_root == null) return;

                    if (code == 200 && body is JsonElement b)
                    {
                        _autoHealEnabled = Bool(b, "autoHealEnabled");
                        if (b.TryGetProperty("dungeonSkipEnabled", out _))
                            _dungeonSkipEnabled = Bool(b, "dungeonSkipEnabled");
                        if (b.TryGetProperty("freeDungeonEntryEnabled", out _))
                            _freeDungeonEntryEnabled = Bool(b, "freeDungeonEntryEnabled");
                        if (b.TryGetProperty("universalWorkbenchEnabled", out _))
                            _universalWorkbenchEnabled = Bool(b, "universalWorkbenchEnabled");
                        if (b.TryGetProperty("accountWideJobsEnabled", out _))
                            _accountWideJobsEnabled = Bool(b, "accountWideJobsEnabled");

                        if (b.TryGetProperty("almanax", out var alm) && alm.ValueKind == JsonValueKind.Object)
                        {
                            _almanaxAvailable = Bool(alm, "available");
                            _almanaxDateText = Str(alm, "dateText");
                            _almanaxOfferingGid = Int(alm, "offeringGid");
                            _almanaxOfferingCount = Int(alm, "offeringCount");
                            _almanaxTeamBagQty = Long(alm, "teamBagOfferingQty");
                            _almanaxBankQty = Long(alm, "bankOfferingQty");

                            _almanaxBonuses.Clear();
                            if (alm.TryGetProperty("bonuses", out var bonusArr) && bonusArr.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var bn in bonusArr.EnumerateArray())
                                {
                                    _almanaxBonuses.Add(new AlmanaxBonusInfo
                                    {
                                        Type = Int(bn, "type"),
                                        Amount = Int(bn, "amount")
                                    });
                                }
                            }

                            _almanaxHeroes.Clear();
                            if (alm.TryGetProperty("heroes", out var hArr) && hArr.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var h in hArr.EnumerateArray())
                                {
                                    _almanaxHeroes.Add(new AlmanaxHeroStatus
                                    {
                                        CharacterId = Long(h, "characterId"),
                                        Name = Str(h, "name"),
                                        Level = Int(h, "level"),
                                        IsMaster = Bool(h, "isMaster"),
                                        BagQty = Int(h, "bagQty"),
                                        DoneToday = Bool(h, "doneToday"),
                                        InProgress = Bool(h, "inProgress"),
                                        TooLow = Bool(h, "tooLow")
                                    });
                                }
                            }
                        }

                        _teamLife.Clear();
                        if (b.TryGetProperty("teamLife", out var lifeArr) && lifeArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var m in lifeArr.EnumerateArray())
                            {
                                _teamLife.Add(new TeamLifeInfo
                                {
                                    CharacterId = Long(m, "characterId"),
                                    Name = Str(m, "name"),
                                    IsMaster = Bool(m, "isMaster"),
                                    InFight = Bool(m, "inFight"),
                                    CurrentHp = Int(m, "currentHp"),
                                    MaxHp = Int(m, "maxHp"),
                                    MissingHp = Int(m, "missingHp")
                                });
                            }
                        }

                        _consumables.Clear();
                        if (b.TryGetProperty("leaderConsumables", out var cArr) && cArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var c in cArr.EnumerateArray())
                            {
                                int gid = Int(c, "gid");
                                var (name, icon) = NativeUiHelper.ItemOf(gid);
                                _consumables.Add(new ConsumableEntry
                                {
                                    Uid = Long(c, "uid"),
                                    Gid = gid,
                                    Name = string.IsNullOrEmpty(name) ? ("#" + gid) : name,
                                    IconId = icon,
                                    Quantity = Int(c, "quantity"),
                                    MinHeal = Int(c, "minHeal"),
                                    MaxHeal = Int(c, "maxHeal"),
                                    Locked = Bool(c, "locked")
                                });
                            }
                        }

                        if (b.TryGetProperty("lastHeal", out var lh) && lh.ValueKind == JsonValueKind.Object)
                        {
                            string time = Str(lh, "timestampUtc");
                            string reasonKey = Str(lh, "reasonKey");
                            int restored = Int(lh, "totalHpRestored");
                            int consumed = Int(lh, "consumedUnits");
                            int members = Int(lh, "healedMembers");
                            _lastHealLine = restored > 0
                                ? LocalizationService.T("dofus_qol.hub.util.last_heal_entry", time, members, restored, consumed)
                                : LocalizationService.T(reasonKey);
                        }
                        else
                        {
                            _lastHealLine = "";
                        }
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }

                    RefreshHeaderStatus();
                    RenderCachedState();
                });
            });
        }

        private void ToggleAutoHeal()
        {
            if (_busy) return;
            bool next = !_autoHealEnabled;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/utilities/auto-heal-toggle", new Dictionary<string, object>
                {
                    ["enabled"] = next
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _autoHealEnabled = Bool(b, "autoHealEnabled");
                        if (b.TryGetProperty("dungeonSkipEnabled", out _))
                            _dungeonSkipEnabled = Bool(b, "dungeonSkipEnabled");
                        if (b.TryGetProperty("freeDungeonEntryEnabled", out _))
                            _freeDungeonEntryEnabled = Bool(b, "freeDungeonEntryEnabled");
                        if (b.TryGetProperty("universalWorkbenchEnabled", out _))
                            _universalWorkbenchEnabled = Bool(b, "universalWorkbenchEnabled");
                        if (b.TryGetProperty("accountWideJobsEnabled", out _))
                            _accountWideJobsEnabled = Bool(b, "accountWideJobsEnabled");
                        if (b.TryGetProperty("messageKey", out _))
                            SetFeedback(LocalizationService.FormatServerMessage(b), false);
                        RenderCachedState();
                        return;
                    }
                    LoadUtilitiesState();
                });
            });
        }

        private void ToggleDungeonSkip()
        {
            if (_busy) return;
            bool next = !_dungeonSkipEnabled;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/utilities/dungeon-skip-toggle", new Dictionary<string, object>
                {
                    ["enabled"] = next
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _dungeonSkipEnabled = Bool(b, "dungeonSkipEnabled");
                        if (b.TryGetProperty("messageKey", out _))
                            SetFeedback(LocalizationService.FormatServerMessage(b), false);
                        RefreshHeaderStatus();
                        RenderCachedState();
                        return;
                    }
                    LoadUtilitiesState();
                });
            });
        }

        private void ToggleFreeDungeonEntry()
        {
            if (_busy) return;
            bool next = !_freeDungeonEntryEnabled;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/utilities/free-dungeon-toggle", new Dictionary<string, object>
                {
                    ["enabled"] = next
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _freeDungeonEntryEnabled = Bool(b, "freeDungeonEntryEnabled");
                        if (b.TryGetProperty("messageKey", out _))
                            SetFeedback(LocalizationService.FormatServerMessage(b), false);
                        RefreshHeaderStatus();
                        RenderCachedState();
                        return;
                    }
                    LoadUtilitiesState();
                });
            });
        }

        private void ToggleUniversalWorkbench()
        {
            if (_busy) return;
            bool next = !_universalWorkbenchEnabled;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/utilities/universal-workbench-toggle", new Dictionary<string, object>
                {
                    ["enabled"] = next
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _universalWorkbenchEnabled = Bool(b, "universalWorkbenchEnabled");
                        if (b.TryGetProperty("messageKey", out _))
                            SetFeedback(LocalizationService.FormatServerMessage(b), false);
                        RefreshHeaderStatus();
                        RenderCachedState();
                        return;
                    }
                    LoadUtilitiesState();
                });
            });
        }

        private void ToggleAccountWideJobs()
        {
            if (_busy) return;
            bool next = !_accountWideJobsEnabled;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/utilities/account-jobs-toggle", new Dictionary<string, object>
                {
                    ["enabled"] = next
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _accountWideJobsEnabled = Bool(b, "accountWideJobsEnabled");
                        if (b.TryGetProperty("messageKey", out _))
                            SetFeedback(LocalizationService.FormatServerMessage(b), false);
                        RefreshHeaderStatus();
                        RenderCachedState();
                        return;
                    }
                    LoadUtilitiesState();
                });
            });
        }

        private void HealTeamNow()
        {
            if (_busy) return;
            _busy = true;
            RefreshHeaderStatus();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("hub/utilities/heal-now");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadUtilitiesState();
                });
            });
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SHARED UI BUILDERS & TOOLTIP
        // ─────────────────────────────────────────────────────────────────────────────

        private static ScrollView CreateWellScroll()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = new StyleFloat(1f);
            scroll.style.minHeight = new StyleLength(0f);
            scroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            scroll.style.paddingLeft = scroll.style.paddingRight = new StyleLength(6f);
            scroll.style.paddingTop = scroll.style.paddingBottom = new StyleLength(6f);
            NativeUiHelper.Round(scroll, 4f);
            NativeUiHelper.SetBorder(scroll, 1f, NativeUiHelper.BorderSubtle);
            return scroll;
        }

        private static VisualElement MakeItemRowContainer()
        {
            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            row.style.alignItems = new StyleEnum<Align>(Align.Center);
            row.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            row.style.paddingLeft = row.style.paddingRight = new StyleLength(8f);
            row.style.paddingTop = row.style.paddingBottom = new StyleLength(6f);
            row.style.marginBottom = new StyleLength(5f);
            row.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            row.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.Round(row, 4f);
            NativeUiHelper.SetBorder(row, 1f, NativeUiHelper.BorderSubtle);
            return row;
        }

        private static VisualElement MakeItemIconAndInfo(int iconId, string name, int qty, int gid, int typeId, int unitWeight)
        {
            var left = new VisualElement();
            left.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            left.style.alignItems = new StyleEnum<Align>(Align.Center);
            left.style.flexGrow = new StyleFloat(1f);
            left.style.flexShrink = new StyleFloat(1f);
            left.style.marginRight = new StyleLength(8f);

            var tile = NativeUiHelper.IconTile(iconId, 30f);
            tile.style.marginRight = new StyleLength(8f);
            left.Add(tile);

            var col = new VisualElement();
            col.style.flexGrow = new StyleFloat(1f);
            col.style.flexShrink = new StyleFloat(1f);

            string title = qty > 1 ? $"{name} x{LocalizationService.FormatNumber(qty)}" : name;
            col.Add(NativeUiHelper.Label(title, 14f, true, UnityEngine.Color.white));

            string typeName = NativeUiHelper.GetItemTypeName(typeId, gid);
            string sub = string.IsNullOrEmpty(typeName) ? "-" : typeName;
            if (unitWeight > 0)
                sub += $" · {LocalizationService.FormatNumber((long)unitWeight * qty)} Pods";
            col.Add(NativeUiHelper.Label(sub, 12f, false, NativeUiHelper.MutedText));

            left.Add(col);
            return left;
        }

        private static VisualElement MakeTagPill(string text, UnityEngine.Color color)
        {
            var pill = new VisualElement();
            pill.style.paddingLeft = pill.style.paddingRight = new StyleLength(7f);
            pill.style.paddingTop = pill.style.paddingBottom = new StyleLength(3f);
            pill.style.backgroundColor = new StyleColor(NativeUiHelper.SecondaryBtnBg);
            pill.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.Round(pill, 4f);
            NativeUiHelper.SetBorder(pill, 1f, color);
            var lbl = NativeUiHelper.Label(text, 11f, true, color);
            lbl.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            pill.Add(lbl);
            return pill;
        }

        private void AttachTooltipHandlers(VisualElement target, int gid, JsonElement? effects, int qty, int weight)
        {
            if (target == null || gid <= 0) return;
            target.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                new Action<PointerEnterEvent>(_ => ShowItemTooltip(target, gid, effects, qty, weight))), TrickleDown.NoTrickleDown);
            target.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                new Action<PointerLeaveEvent>(_ => HideTooltip())), TrickleDown.NoTrickleDown);
        }

        private VisualElement EnsureTooltipBoxCreated()
        {
            var root = NativeUiHelper.FindRootLayer();
            if (root == null) return null;

            if (_tooltipBox == null || _tooltipBox.panel == null)
            {
                _tooltipBox = new VisualElement();
                _tooltipBox.pickingMode = PickingMode.Ignore;
                _tooltipBox.style.position = new StyleEnum<Position>(Position.Absolute);
                _tooltipBox.style.width = new StyleLength(StyleKeyword.Auto);
                _tooltipBox.style.height = new StyleLength(StyleKeyword.Auto);
                _tooltipBox.style.minWidth = new StyleLength(300f);
                _tooltipBox.style.maxWidth = new StyleLength(460f);
                _tooltipBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                _tooltipBox.style.flexShrink = new StyleFloat(0f);
                _tooltipBox.style.overflow = new StyleEnum<Overflow>(Overflow.Visible);
                _tooltipBox.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.05f, 0.07f, 0.11f, 0.99f));
                _tooltipBox.style.paddingLeft = _tooltipBox.style.paddingRight = new StyleLength(14f);
                _tooltipBox.style.paddingTop = new StyleLength(12f);
                _tooltipBox.style.paddingBottom = new StyleLength(14f);
                NativeUiHelper.Round(_tooltipBox, 6f);
                NativeUiHelper.SetBorder(_tooltipBox, 1.5f, NativeUiHelper.AccentGold);

                _tooltipTitle = MakeTooltipLabel("", 18f, true, UnityEngine.Color.white);
                _tooltipBox.Add(_tooltipTitle);

                _tooltipSubtitle = MakeTooltipLabel("", 15f, true, NativeUiHelper.AccentGold);
                _tooltipSubtitle.style.marginTop = new StyleLength(3f);
                _tooltipBox.Add(_tooltipSubtitle);

                _tooltipEffectsBox = new VisualElement();
                _tooltipEffectsBox.pickingMode = PickingMode.Ignore;
                _tooltipEffectsBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                _tooltipEffectsBox.style.flexShrink = new StyleFloat(0f);
                _tooltipEffectsBox.style.marginTop = new StyleLength(8f);
                _tooltipEffectsBox.style.paddingTop = new StyleLength(7f);
                _tooltipEffectsBox.style.borderTopWidth = new StyleFloat(1f);
                _tooltipEffectsBox.style.borderTopColor = new StyleColor(NativeUiHelper.BorderSubtle);
                _tooltipBox.Add(_tooltipEffectsBox);

                _tooltipDesc = MakeTooltipLabel("", 14f, false, NativeUiHelper.MutedText);
                _tooltipDesc.style.marginTop = new StyleLength(8f);
                _tooltipBox.Add(_tooltipDesc);

                _tooltipFooterBox = new VisualElement();
                _tooltipFooterBox.pickingMode = PickingMode.Ignore;
                _tooltipFooterBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                _tooltipFooterBox.style.flexShrink = new StyleFloat(0f);
                _tooltipFooterBox.style.marginTop = new StyleLength(8f);
                _tooltipFooterBox.style.paddingTop = new StyleLength(8f);
                _tooltipFooterBox.style.borderTopWidth = new StyleFloat(1f);
                _tooltipFooterBox.style.borderTopColor = new StyleColor(NativeUiHelper.BorderSubtle);

                _tooltipFooter = MakeTooltipLabel("", 14f, false, NativeUiHelper.MutedText);
                _tooltipFooterBox.Add(_tooltipFooter);
                _tooltipBox.Add(_tooltipFooterBox);

                _tooltipBox.RegisterCallback<GeometryChangedEvent>(DelegateSupport.ConvertDelegate<EventCallback<GeometryChangedEvent>>(
                    new Action<GeometryChangedEvent>(_ =>
                    {
                        if (_tooltipBox == null || _tooltipBox.resolvedStyle.display == DisplayStyle.None) return;
                        var layer = NativeUiHelper.FindRootLayer();
                        if (layer != null)
                            NativeUiHelper.ClampOverlayToViewport(_tooltipBox, _tooltipAnchorRect, layer, 12f);
                    })), TrickleDown.NoTrickleDown);

                root.Add(_tooltipBox);
            }
            return root;
        }

        private void ShowItemTooltip(VisualElement anchor, int gid, JsonElement? effects, int quantity, int unitWeight)
        {
            try
            {
                var root = EnsureTooltipBoxCreated();
                if (root == null) return;

                var details = NativeUiHelper.GetItemDetails(gid, effects);
                _tooltipTitle.text = quantity > 1
                    ? $"{details.Name} x{LocalizationService.FormatNumber(quantity)}"
                    : details.Name;

                string typeText = string.IsNullOrEmpty(details.TypeName) ? "-" : details.TypeName;
                _tooltipSubtitle.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                _tooltipSubtitle.text = LocalizationService.T("dofus_qol.inv.tooltip_level_type", details.Level, typeText);

                _tooltipEffectsBox.Clear();
                if (details.Effects.Count > 0)
                {
                    _tooltipEffectsBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                    var effHeader = MakeTooltipLabel(LocalizationService.T("dofus_qol.inv.tooltip_effects_header"), 13f, true, NativeUiHelper.MutedText);
                    effHeader.style.marginBottom = new StyleLength(4f);
                    _tooltipEffectsBox.Add(effHeader);

                    foreach (var line in details.Effects)
                    {
                        var col = line.IsNegative
                            ? new UnityEngine.Color(0.96f, 0.45f, 0.45f, 1f)
                            : new UnityEngine.Color(0.55f, 0.94f, 0.72f, 1f);
                        var effLbl = MakeTooltipLabel("• " + line.Text, 15f, false, col);
                        effLbl.style.marginBottom = new StyleLength(3f);
                        _tooltipEffectsBox.Add(effLbl);
                    }
                }
                else
                {
                    _tooltipEffectsBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }

                if (!string.IsNullOrWhiteSpace(details.Description))
                {
                    _tooltipDesc.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                    _tooltipDesc.text = details.Description;
                }
                else
                {
                    _tooltipDesc.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }

                if (unitWeight > 0)
                {
                    _tooltipFooterBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                    _tooltipFooter.text = LocalizationService.T("dofus_qol.inv.tooltip_weight", unitWeight, LocalizationService.FormatNumber((long)unitWeight * quantity));
                }
                else
                {
                    _tooltipFooterBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }

                _tooltipAnchorRect = anchor.worldBound;
                _tooltipBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                NativeUiHelper.ClampOverlayToViewport(_tooltipBox, _tooltipAnchorRect, root, 12f);
                _tooltipBox.BringToFront();
            }
            catch { }
        }

        private static DofusLabel MakeTooltipLabel(string text, float size, bool bold, UnityEngine.Color color)
        {
            var label = NativeUiHelper.Label(text, size, bold, color);
            label.pickingMode = PickingMode.Ignore;
            ApplyMultilineTooltipStyle(label, size);
            label.RegisterCallback<CustomStyleResolvedEvent>(DelegateSupport.ConvertDelegate<EventCallback<CustomStyleResolvedEvent>>(
                new Action<CustomStyleResolvedEvent>(_ => ApplyMultilineTooltipStyle(label, size))),
                TrickleDown.NoTrickleDown);
            return label;
        }

        private static void ApplyMultilineTooltipStyle(DofusLabel label, float size)
        {
            if (label == null) return;
            try { label.isSingleLine = false; } catch { }
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            label.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Clip);
            label.style.overflow = new StyleEnum<Overflow>(Overflow.Visible);
            label.style.height = new StyleLength(StyleKeyword.Auto);
            label.style.minHeight = new StyleLength(size + 8f);
            label.style.maxHeight = new StyleLength(StyleKeyword.None);
            label.style.flexShrink = new StyleFloat(0f);
            label.style.maxWidth = new StyleLength(428f);
        }

        private void HideTooltip()
        {
            if (_tooltipBox != null)
            {
                try { _tooltipBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); }
                catch { }
            }
        }

        private static bool Bool(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

        private static int Int(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int val) ? val : 0;

        private static long Long(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long val) ? val : 0;

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
    }
}
