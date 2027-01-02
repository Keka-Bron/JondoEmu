using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DofusQoL.Client.Core;
using DofusQoL.Client.Modules.MultiHeroInventory;
using Il2CppCore.UILogic.Components;
using Il2CppInterop.Runtime;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Modules.UnifiedMarket
{
    internal sealed class UnifiedMarketView : IQoLModuleView
    {
        private const int PageSize = 30;
        private static readonly int[] HouseOrder = { 1261, 1262, 1263, 1264, 1265, 1266, 1267 };
        private static readonly int[] EquipmentSlotOrder = { 16, 17, 1, 9, 10, 11, 82, 23, 151, 217, 169 };

        private sealed class CatalogEntry
        {
            public int HouseId { get; init; }
            public int Gid { get; init; }
            public int TypeId { get; init; }
            public bool IsWeapon { get; init; }
            public string TypeName { get; init; }
            public string Name { get; init; }
            public int IconId { get; init; }
            public int Level { get; init; }
            public long MinPrice { get; init; }
            public long AvgPrice { get; init; }
            public int LotCount { get; init; }
            public int MinLot { get; init; }
        }

        private sealed class TypeOption
        {
            public int TypeId { get; init; }
            public int Count { get; init; }
            public bool IsWeapon { get; init; }
            public string Name { get; set; }
        }

        private sealed class TeamInfo
        {
            public long CharacterId { get; init; }
            public string Name { get; init; }
            public int Level { get; init; }
            public bool IsMaster { get; init; }
            public bool InFight { get; init; }
            public long Kamas { get; init; }
            public long PodsCarried { get; init; }
            public long PodsCapacity { get; init; }
        }

        private readonly QoLApiClient _api;
        private readonly FeatureFlagsState _flags;

        private VisualElement _root;
        private DofusLabel _econBadge;
        private DofusLabel _walletLabel;
        private VisualElement _subTabsHost;
        private VisualElement _bodyHost;
        private DofusLabel _statusLabel;

        private string _activeSubTab = "buy";
        private bool _busy;
        private int _lastHttpCode = -1;
        private string _feedbackText = "";
        private bool _feedbackIsError;

        // Shared team/wallet state
        private bool _dynamicEconomyActive;
        private long _bankKamas;
        private long _leaderKamas;
        private readonly List<TeamInfo> _members = new List<TeamInfo>();
        private readonly List<CatalogEntry> _catalogItems = new List<CatalogEntry>();
        private readonly Dictionary<int, float> _houseTaxes = new Dictionary<int, float>();
        private readonly Dictionary<int, (int My, int Max)> _houseSlots = new Dictionary<int, (int, int)>();
        private readonly Dictionary<int, List<TypeOption>> _houseAvailableTypes = new Dictionary<int, List<TypeOption>>();

        // Buy sub-tab persistent state & controls
        private int _selectedHouseFilter; // 0 = All
        private string _selectedTypeMode = "all"; // all | weapons | type
        private int _selectedTypeId;
        private int _catalogRequestSeq;
        private string _searchText = "";
        private string _minLvlText = "";
        private string _maxLvlText = "";
        private int _pageIndex;
        private long _buyerCharId;
        private CatalogEntry _selectedCatalogItem;
        private JsonElement? _selectedOffersData;

        private VisualElement _buyShell;
        private VisualElement _buyHouseBar;
        private DofusTextField _searchInput;
        private VisualElement _typeDropdownBtnHost;
        private VisualElement _typeDropdownBackdrop;
        private VisualElement _typeDropdownMenu;
        private bool _typeDropdownOpen;
        private DofusTextField _minLvlInput;
        private DofusTextField _maxLvlInput;
        private ScrollView _catalogScroll;
        private VisualElement _pagerRow;
        private DofusLabel _pagerLabel;
        private VisualElement _buyerBannerCard;
        private VisualElement _offersHeaderBox;
        private ScrollView _offersScroll;

        // Sell & My Listings sub-tab persistent state & controls
        private long _sellerCharId;
        private long _withdrawCharId;
        private JsonElement? _sellableData;
        private JsonElement? _myListingsData;
        private JsonElement? _selectedSellItem;
        private int _selectedSellLot = 1;
        private string _sellPriceText = "";

        private VisualElement _sellShell;
        private VisualElement _sellLeftHeader;
        private VisualElement _sellerStrip;
        private ScrollView _sellableScroll;
        private VisualElement _sellQuoteBox;
        private DofusTextField _sellPriceInput;
        private VisualElement _sellActionButtonsHost;
        private DofusLabel _sellTaxLabel;
        private DofusLabel _sellAllPreviewLabel;
        private VisualElement _sellRightHeader;
        private VisualElement _withdrawStrip;
        private ScrollView _myListingsScroll;

        // Batch Loot sub-tab state & controls
        private bool _batchResources = true;
        private bool _batchConsumables;
        private bool _batchRunes;
        private bool _batchIgnoredExpanded;
        private JsonElement? _batchPreviewData;

        private VisualElement _batchShell;
        private VisualElement _batchFilterRow;
        private VisualElement _batchSummaryStrip;
        private VisualElement _batchIgnoredSection;
        private VisualElement _batchIgnoredHeader;
        private ScrollView _batchIgnoredScroll;
        private ScrollView _batchPreviewScroll;
        private VisualElement _batchConfirmBtnHost;

        // Tooltip overlay
        private VisualElement _tooltipBox;
        private DofusLabel _tooltipTitle;
        private DofusLabel _tooltipSubtitle;
        private VisualElement _tooltipEffectsBox;
        private DofusLabel _tooltipDesc;
        private VisualElement _tooltipFooterBox;
        private DofusLabel _tooltipFooter;
        private UnityEngine.Rect _tooltipAnchorRect;

        public string Id => "unified_market";
        public string TitleKey => "dofus_qol.tab.market";

        public UnifiedMarketView(QoLApiClient api, FeatureFlagsState flags)
        {
            _api = api;
            _flags = flags;
        }

        public bool IsEnabled(FeatureFlagsState flags) => flags.Enabled && flags.UnifiedMarket;

        public VisualElement BuildContent()
        {
            ResetUiRefs();

            _root = new VisualElement();
            _root.style.flexGrow = new StyleFloat(1f);
            _root.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);

            // Top bar: sub-tabs + Dynamic Economy status + Wallet + Refresh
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

            _econBadge = NativeUiHelper.Label("", 14f, true, NativeUiHelper.MutedText);
            _econBadge.style.marginRight = new StyleLength(14f);
            rightInfo.Add(_econBadge);

            _walletLabel = NativeUiHelper.Label("", 14f, true, NativeUiHelper.AccentGold);
            _walletLabel.style.marginRight = new StyleLength(12f);
            rightInfo.Add(_walletLabel);

            var refreshBtn = NativeUiHelper.MakeSecondaryButton(
                RefreshActiveSubTab,
                LocalizationService.T("dofus_qol.market.refresh_btn"),
                true,
                13f);
            rightInfo.Add(refreshBtn);

            topBar.Add(rightInfo);
            _root.Add(topBar);

            // Persistent body host
            _bodyHost = new VisualElement();
            _bodyHost.style.flexGrow = new StyleFloat(1f);
            _bodyHost.style.minHeight = new StyleLength(0f);
            _root.Add(_bodyHost);

            // Footer status bar
            var footer = new VisualElement();
            footer.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            footer.style.alignItems = new StyleEnum<Align>(Align.Center);
            footer.style.marginTop = new StyleLength(8f);
            footer.style.minHeight = new StyleLength(28f);
            footer.style.flexShrink = new StyleFloat(0f);

            _statusLabel = NativeUiHelper.Label("", 15f, true, NativeUiHelper.MutedText);
            footer.Add(_statusLabel);
            _root.Add(footer);

            if (_activeSubTab == "batch" && !_flags.TeamLootBatchSell)
                _activeSubTab = "buy";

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
            if (!flags.TeamLootBatchSell && _activeSubTab == "batch")
                _activeSubTab = "buy";
            RenderSubTabs();
            ShowActiveSubTabShell();
            RenderCachedState();
        }

        public void Tick(float unscaledTime) { }

        public void OnWindowClosed()
        {
            ResetUiRefs();
        }

        private void ResetUiRefs()
        {
            HideTooltip();
            CloseTypeDropdown();
            try { _buyShell?.RemoveFromHierarchy(); } catch { }
            try { _sellShell?.RemoveFromHierarchy(); } catch { }
            try { _batchShell?.RemoveFromHierarchy(); } catch { }
            try { _bodyHost?.Clear(); } catch { }
            _root = null;
            _econBadge = null;
            _walletLabel = null;
            _subTabsHost = null;
            _bodyHost = null;
            _statusLabel = null;
            _buyShell = null;
            _buyHouseBar = null;
            _searchInput = null;
            _typeDropdownBtnHost = null;
            _minLvlInput = null;
            _maxLvlInput = null;
            _catalogScroll = null;
            _pagerRow = null;
            _pagerLabel = null;
            _buyerBannerCard = null;
            _offersHeaderBox = null;
            _offersScroll = null;
            _sellShell = null;
            _sellLeftHeader = null;
            _sellerStrip = null;
            _sellableScroll = null;
            _sellQuoteBox = null;
            _sellPriceInput = null;
            _sellActionButtonsHost = null;
            _sellTaxLabel = null;
            _sellAllPreviewLabel = null;
            _sellRightHeader = null;
            _withdrawStrip = null;
            _myListingsScroll = null;
            _batchShell = null;
            _batchFilterRow = null;
            _batchSummaryStrip = null;
            _batchIgnoredSection = null;
            _batchIgnoredHeader = null;
            _batchIgnoredScroll = null;
            _batchPreviewScroll = null;
            _batchConfirmBtnHost = null;
        }

        private void RenderCachedState()
        {
            RenderBuyHouseBar();
            RenderTypeDropdownTrigger();
            if (_lastHttpCode >= 0 || _catalogItems.Count > 0)
            {
                RenderBuyerStrip();
                RenderCatalogList();
            }
            RenderOffersPane();

            if (_members.Count > 0)
                RenderSellerAndWithdrawStrips();
            if (_sellableData != null || _activeSubTab == "sell")
                RenderSellableList();
            if (_myListingsData != null || _activeSubTab == "sell")
                RenderMyListingsList();

            RenderBatchFilterRow();
            if (_batchPreviewData != null || _activeSubTab == "batch")
                RenderBatchPreview();
        }

        private void RenderSubTabs()
        {
            if (_subTabsHost == null) return;
            _subTabsHost.Clear();

            var tabs = new List<(string Id, string Key)>
            {
                ("buy", "dofus_qol.market.sub.buy"),
                ("sell", "dofus_qol.market.sub.sell")
            };
            if (_flags.TeamLootBatchSell)
                tabs.Add(("batch", "dofus_qol.market.sub.batch_loot"));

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
            if (subTab == "batch" && !_flags.TeamLootBatchSell) return;
            _activeSubTab = subTab;
            HideTooltip();
            CloseTypeDropdown();
            RenderSubTabs();
            ShowActiveSubTabShell();
            RefreshActiveSubTab();
        }

        private void RefreshActiveSubTab()
        {
            if (_activeSubTab == "buy")
                LoadCatalog(selectFirstOrKeep: true);
            else if (_activeSubTab == "sell")
                LoadSellAndListings();
            else if (_activeSubTab == "batch" && _flags.TeamLootBatchSell)
                LoadBatchPreview();
        }

        private void ShowActiveSubTabShell()
        {
            if (_bodyHost == null) return;
            EnsureBuyShell();
            EnsureSellShell();
            EnsureBatchShell();
            PruneBodyHostExcept(_bodyHost, _buyShell, _sellShell, _batchShell);

            _buyShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "buy" ? DisplayStyle.Flex : DisplayStyle.None);
            _sellShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "sell" ? DisplayStyle.Flex : DisplayStyle.None);
            _batchShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "batch" && _flags.TeamLootBatchSell ? DisplayStyle.Flex : DisplayStyle.None);
        }

        private static void PruneBodyHostExcept(VisualElement host, VisualElement first, VisualElement second, VisualElement third)
        {
            if (host == null) return;
            try
            {
                for (int i = host.childCount - 1; i >= 0; i--)
                {
                    var child = host.ElementAt(i);
                    if (child == null) continue;
                    if (NativeUiHelper.IsSameElement(child, first)
                        || NativeUiHelper.IsSameElement(child, second)
                        || NativeUiHelper.IsSameElement(child, third))
                        continue;
                    host.RemoveAt(i);
                }
            }
            catch { }
        }

        private void RefreshHeaderStatus()
        {
            if (_econBadge != null)
            {
                _econBadge.text = LocalizationService.T(_dynamicEconomyActive
                    ? "dofus_qol.market.econ_active"
                    : "dofus_qol.market.econ_offline");
                _econBadge.style.color = new StyleColor(_dynamicEconomyActive
                    ? NativeUiHelper.AccentEmerald
                    : NativeUiHelper.MutedText);
            }

            if (_walletLabel != null)
            {
                _walletLabel.text = $"{LocalizationService.T("dofus_qol.inv.kamas", LocalizationService.FormatNumber(_leaderKamas))}  ·  {LocalizationService.T("dofus_qol.market.bank_kamas", LocalizationService.FormatNumber(_bankKamas))}";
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
        // SUB-TAB 1: BUY (All 7 HDVs Unified)
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureBuyShell()
        {
            if (_bodyHost == null) return;
            if (_buyShell != null && NativeUiHelper.IsChildOf(_buyShell, _bodyHost)) return;
            if (_buyShell != null)
            {
                try { _buyShell.RemoveFromHierarchy(); } catch { }
                _buyShell = null;
            }

            _buyShell = new VisualElement();
            _buyShell.style.flexGrow = new StyleFloat(1f);
            _buyShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _buyShell.style.minHeight = new StyleLength(0f);

            // Left column: Filters + Paginated catalog
            var left = new VisualElement();
            left.style.flexGrow = new StyleFloat(1.1f);
            left.style.flexBasis = new StyleLength(0f);
            left.style.minHeight = new StyleLength(0f);
            left.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            left.style.paddingLeft = left.style.paddingRight = new StyleLength(10f);
            left.style.paddingTop = left.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(left, 5f);
            NativeUiHelper.SetBorder(left, 1f, NativeUiHelper.BorderSubtle);

            _buyHouseBar = new VisualElement();
            _buyHouseBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _buyHouseBar.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _buyHouseBar.style.flexShrink = new StyleFloat(0f);
            _buyHouseBar.style.marginBottom = new StyleLength(6f);
            left.Add(_buyHouseBar);

            // Persistent filter bar
            var filterRow = new VisualElement();
            filterRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            filterRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            filterRow.style.flexShrink = new StyleFloat(0f);
            filterRow.style.marginBottom = new StyleLength(6f);

            _searchInput = new DofusTextField();
            _searchInput.maxLength = 48;
            _searchInput.placeholder = LocalizationService.T("dofus_qol.market.search_placeholder");
            _searchInput.text = _searchText;
            _searchInput.style.flexGrow = new StyleFloat(1f);
            _searchInput.style.marginRight = new StyleLength(8f);
            NativeUiHelper.StyleTextField(_searchInput, 15f, 36f);
            _searchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _searchText = e.newValue ?? "";
                    _pageIndex = 0;
                    RenderCatalogList();
                })));
            filterRow.Add(_searchInput);

            _typeDropdownBtnHost = new VisualElement();
            _typeDropdownBtnHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _typeDropdownBtnHost.style.alignItems = new StyleEnum<Align>(Align.Center);
            _typeDropdownBtnHost.style.flexShrink = new StyleFloat(0f);
            _typeDropdownBtnHost.style.marginRight = new StyleLength(8f);
            filterRow.Add(_typeDropdownBtnHost);

            _minLvlInput = new DofusTextField();
            _minLvlInput.maxLength = 3;
            _minLvlInput.placeholder = LocalizationService.T("dofus_qol.market.min_lvl");
            _minLvlInput.text = _minLvlText;
            _minLvlInput.style.width = new StyleLength(90f);
            _minLvlInput.style.marginRight = new StyleLength(6f);
            NativeUiHelper.StyleTextField(_minLvlInput, 15f, 36f);
            _minLvlInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _minLvlText = e.newValue ?? "";
                    _pageIndex = 0;
                    RenderCatalogList();
                })));
            filterRow.Add(_minLvlInput);

            _maxLvlInput = new DofusTextField();
            _maxLvlInput.maxLength = 3;
            _maxLvlInput.placeholder = LocalizationService.T("dofus_qol.market.max_lvl");
            _maxLvlInput.text = _maxLvlText;
            _maxLvlInput.style.width = new StyleLength(90f);
            NativeUiHelper.StyleTextField(_maxLvlInput, 15f, 36f);
            _maxLvlInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _maxLvlText = e.newValue ?? "";
                    _pageIndex = 0;
                    RenderCatalogList();
                })));
            filterRow.Add(_maxLvlInput);

            left.Add(filterRow);

            _catalogScroll = new ScrollView(ScrollViewMode.Vertical);
            _catalogScroll.style.flexGrow = new StyleFloat(1f);
            _catalogScroll.style.minHeight = new StyleLength(0f);
            _catalogScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _catalogScroll.style.paddingLeft = _catalogScroll.style.paddingRight = new StyleLength(6f);
            _catalogScroll.style.paddingTop = _catalogScroll.style.paddingBottom = new StyleLength(6f);
            NativeUiHelper.Round(_catalogScroll, 4f);
            NativeUiHelper.SetBorder(_catalogScroll, 1f, NativeUiHelper.BorderSubtle);
            left.Add(_catalogScroll);

            _pagerRow = new VisualElement();
            _pagerRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _pagerRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _pagerRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            _pagerRow.style.flexShrink = new StyleFloat(0f);
            _pagerRow.style.marginTop = new StyleLength(6f);

            var prevBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                if (_pageIndex > 0)
                {
                    _pageIndex--;
                    RenderCatalogList();
                }
            }, LocalizationService.T("dofus_qol.market.prev_page"), true, 13f);
            _pagerRow.Add(prevBtn);

            _pagerLabel = NativeUiHelper.Label("", 14f, true, NativeUiHelper.MutedText);
            _pagerRow.Add(_pagerLabel);

            var nextBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                int totalFiltered = GetFilteredCatalog().Count;
                int maxPage = Math.Max(0, (totalFiltered - 1) / PageSize);
                if (_pageIndex < maxPage)
                {
                    _pageIndex++;
                    RenderCatalogList();
                }
            }, LocalizationService.T("dofus_qol.market.next_page"), true, 13f);
            _pagerRow.Add(nextBtn);

            left.Add(_pagerRow);
            _buyShell.Add(left);

            var sep = new VisualElement();
            sep.style.width = new StyleLength(10f);
            sep.style.flexShrink = new StyleFloat(0f);
            _buyShell.Add(sep);

            // Right column: Highlighted Buyer Banner + Offers list
            var right = new VisualElement();
            right.style.flexGrow = new StyleFloat(0.95f);
            right.style.flexBasis = new StyleLength(0f);
            right.style.minHeight = new StyleLength(0f);
            right.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            right.style.paddingLeft = right.style.paddingRight = new StyleLength(10f);
            right.style.paddingTop = right.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(right, 5f);
            NativeUiHelper.SetBorder(right, 1f, NativeUiHelper.BorderSubtle);

            _buyerBannerCard = new VisualElement();
            _buyerBannerCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _buyerBannerCard.style.flexShrink = new StyleFloat(0f);
            _buyerBannerCard.style.marginBottom = new StyleLength(8f);
            _buyerBannerCard.style.paddingLeft = _buyerBannerCard.style.paddingRight = new StyleLength(10f);
            _buyerBannerCard.style.paddingTop = _buyerBannerCard.style.paddingBottom = new StyleLength(8f);
            _buyerBannerCard.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceBannerBg);
            NativeUiHelper.Round(_buyerBannerCard, 5f);
            NativeUiHelper.SetBorder(_buyerBannerCard, 1.5f, NativeUiHelper.AccentEmerald);
            right.Add(_buyerBannerCard);

            _offersHeaderBox = new VisualElement();
            _offersHeaderBox.style.flexShrink = new StyleFloat(0f);
            _offersHeaderBox.style.marginBottom = new StyleLength(8f);
            _offersHeaderBox.style.paddingLeft = _offersHeaderBox.style.paddingRight = new StyleLength(10f);
            _offersHeaderBox.style.paddingTop = _offersHeaderBox.style.paddingBottom = new StyleLength(8f);
            _offersHeaderBox.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(_offersHeaderBox, 4f);
            NativeUiHelper.SetBorder(_offersHeaderBox, 1f, NativeUiHelper.BorderSubtle);
            right.Add(_offersHeaderBox);

            _offersScroll = new ScrollView(ScrollViewMode.Vertical);
            _offersScroll.style.flexGrow = new StyleFloat(1f);
            _offersScroll.style.minHeight = new StyleLength(0f);
            _offersScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _offersScroll.style.paddingLeft = _offersScroll.style.paddingRight = new StyleLength(8f);
            _offersScroll.style.paddingTop = _offersScroll.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_offersScroll, 4f);
            NativeUiHelper.SetBorder(_offersScroll, 1f, NativeUiHelper.BorderSubtle);
            right.Add(_offersScroll);

            _buyShell.Add(right);
            _bodyHost.Add(_buyShell);
            RenderBuyHouseBar();
        }

        private void RenderBuyHouseBar()
        {
            if (_buyHouseBar == null) return;
            _buyHouseBar.Clear();

            AddHouseFilterButton(0, LocalizationService.T("dofus_qol.market.house.all"));
            foreach (int hid in HouseOrder)
                AddHouseFilterButton(hid, LocalizationService.T("dofus_qol.market.house." + hid));
        }

        private void AddHouseFilterButton(int houseId, string label)
        {
            bool active = _selectedHouseFilter == houseId;
            var btn = NativeUiHelper.MakeSegmentedOption(
                () =>
                {
                    _selectedHouseFilter = houseId;
                    _selectedTypeMode = "all";
                    _selectedTypeId = 0;
                    _pageIndex = 0;
                    CloseTypeDropdown();
                    RenderBuyHouseBar();
                    RenderTypeDropdownTrigger();
                    RenderCatalogList();
                    LoadCatalog(selectFirstOrKeep: false);
                },
                label,
                active,
                true,
                13f);
            btn.style.marginRight = new StyleLength(6f);
            btn.style.marginBottom = new StyleLength(4f);
            _buyHouseBar.Add(btn);
        }

        private void RenderTypeDropdownTrigger()
        {
            if (_typeDropdownBtnHost == null) return;
            _typeDropdownBtnHost.Clear();

            if (_selectedHouseFilter <= 0)
            {
                _typeDropdownBtnHost.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                CloseTypeDropdown();
                return;
            }

            _typeDropdownBtnHost.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);

            string activeLabel;
            if (_selectedTypeMode == "weapons")
            {
                activeLabel = LocalizationService.T("dofus_qol.market.type_weapons_all");
            }
            else if (_selectedTypeMode == "type" && _selectedTypeId > 0)
            {
                string found = null;
                if (_houseAvailableTypes.TryGetValue(_selectedHouseFilter, out var opts))
                    found = opts.FirstOrDefault(o => o.TypeId == _selectedTypeId)?.Name;
                if (string.IsNullOrEmpty(found))
                    found = NativeUiHelper.GetItemTypeName(_selectedTypeId);
                activeLabel = string.IsNullOrEmpty(found) ? ("#" + _selectedTypeId) : found;
            }
            else
            {
                activeLabel = LocalizationService.T("dofus_qol.market.type_all");
            }

            VisualElement triggerBtn = null;
            triggerBtn = NativeUiHelper.MakeSegmentedOption(
                () =>
                {
                    if (_typeDropdownOpen) CloseTypeDropdown();
                    else OpenTypeDropdown(triggerBtn);
                },
                LocalizationService.T("dofus_qol.market.type_btn", activeLabel),
                _selectedTypeMode != "all" || _typeDropdownOpen,
                true,
                13f);
            triggerBtn.style.minHeight = new StyleLength(34f);
            _typeDropdownBtnHost.Add(triggerBtn);
        }

        private void OpenTypeDropdown(VisualElement anchor)
        {
            CloseTypeDropdown();
            HideTooltip();
            if (anchor == null || _selectedHouseFilter <= 0) return;

            var root = NativeUiHelper.FindRootLayer();
            if (root == null) return;

            _houseAvailableTypes.TryGetValue(_selectedHouseFilter, out var rawOpts);
            var options = rawOpts ?? new List<TypeOption>();
            int totalInHouse = options.Sum(o => o.Count);

            _typeDropdownBackdrop = new VisualElement();
            _typeDropdownBackdrop.style.position = new StyleEnum<Position>(Position.Absolute);
            _typeDropdownBackdrop.style.left = new StyleLength(0f);
            _typeDropdownBackdrop.style.top = new StyleLength(0f);
            _typeDropdownBackdrop.style.right = new StyleLength(0f);
            _typeDropdownBackdrop.style.bottom = new StyleLength(0f);
            _typeDropdownBackdrop.style.backgroundColor = new StyleColor(new UnityEngine.Color(0f, 0f, 0f, 0.01f));
            _typeDropdownBackdrop.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                new Action<PointerDownEvent>(e =>
                {
                    e.StopPropagation();
                    CloseTypeDropdown();
                })), TrickleDown.NoTrickleDown);

            _typeDropdownMenu = new VisualElement();
            _typeDropdownMenu.style.position = new StyleEnum<Position>(Position.Absolute);
            _typeDropdownMenu.style.minWidth = new StyleLength(240f);
            _typeDropdownMenu.style.maxWidth = new StyleLength(340f);
            _typeDropdownMenu.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _typeDropdownMenu.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.06f, 0.08f, 0.12f, 0.99f));
            _typeDropdownMenu.style.paddingLeft = _typeDropdownMenu.style.paddingRight = new StyleLength(6f);
            _typeDropdownMenu.style.paddingTop = _typeDropdownMenu.style.paddingBottom = new StyleLength(6f);
            NativeUiHelper.Round(_typeDropdownMenu, 5f);
            NativeUiHelper.SetBorder(_typeDropdownMenu, 1.5f, NativeUiHelper.AccentEmerald);
            NativeUiHelper.KeepPointerEventsInside(_typeDropdownMenu);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.maxHeight = new StyleLength(360f);
            _typeDropdownMenu.Add(scroll);

            void SelectSubtype(string mode, int typeId)
            {
                _selectedTypeMode = mode;
                _selectedTypeId = typeId;
                _pageIndex = 0;
                CloseTypeDropdown();
                RenderCatalogList();
                LoadCatalog(selectFirstOrKeep: false);
            }

            void AddOptionRow(string label, int? count, bool active, Action onSelect, bool indent = false, bool bold = false)
            {
                var optRow = new VisualElement();
                optRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                optRow.style.alignItems = new StyleEnum<Align>(Align.Center);
                optRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                optRow.style.paddingLeft = new StyleLength(indent ? 18f : 10f);
                optRow.style.paddingRight = new StyleLength(10f);
                optRow.style.paddingTop = optRow.style.paddingBottom = new StyleLength(6f);
                optRow.style.marginBottom = new StyleLength(3f);
                optRow.style.backgroundColor = new StyleColor(active ? NativeUiHelper.RowSelectedBg : NativeUiHelper.SecondaryBtnBg);
                NativeUiHelper.Round(optRow, 4f);
                NativeUiHelper.SetBorder(optRow, active ? 1.5f : 1f, active ? NativeUiHelper.AccentEmerald : NativeUiHelper.BorderSubtle);

                var nameLbl = NativeUiHelper.Label(label, 13f, bold || active, active ? UnityEngine.Color.white : new UnityEngine.Color(0.92f, 0.95f, 0.98f, 1f));
                nameLbl.pickingMode = PickingMode.Ignore;
                nameLbl.style.marginRight = new StyleLength(10f);
                optRow.Add(nameLbl);

                if (count.HasValue)
                {
                    var cntLbl = NativeUiHelper.Label($"({count.Value})", 12f, active, active ? NativeUiHelper.AccentGold : NativeUiHelper.MutedText);
                    cntLbl.pickingMode = PickingMode.Ignore;
                    optRow.Add(cntLbl);
                }

                optRow.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(e =>
                    {
                        if (e.button != 0) return;
                        e.StopPropagation();
                        onSelect();
                    })), TrickleDown.NoTrickleDown);
                NativeUiHelper.MakeLively(optRow);
                scroll.Add(optRow);
            }

            AddOptionRow(
                LocalizationService.T("dofus_qol.market.type_all_count", totalInHouse),
                null,
                _selectedTypeMode == "all",
                () => SelectSubtype("all", 0),
                indent: false,
                bold: true);

            string DisplayName(TypeOption o) => string.IsNullOrEmpty(o.Name) ? ("#" + o.TypeId) : o.Name;

            if (_selectedHouseFilter == 1262)
            {
                var nonWeapons = options.Where(o => !o.IsWeapon).ToList();
                var orderedGear = new List<TypeOption>();
                foreach (int slotId in EquipmentSlotOrder)
                {
                    var match = nonWeapons.FirstOrDefault(o => o.TypeId == slotId);
                    if (match != null) orderedGear.Add(match);
                }
                foreach (var rest in nonWeapons
                    .Where(o => !EquipmentSlotOrder.Contains(o.TypeId))
                    .OrderBy(DisplayName, StringComparer.CurrentCultureIgnoreCase))
                {
                    orderedGear.Add(rest);
                }

                foreach (var g in orderedGear)
                {
                    int capturedId = g.TypeId;
                    AddOptionRow(DisplayName(g), g.Count, _selectedTypeMode == "type" && _selectedTypeId == capturedId,
                        () => SelectSubtype("type", capturedId));
                }

                var weapons = options.Where(o => o.IsWeapon)
                    .OrderBy(DisplayName, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                if (weapons.Count > 0)
                {
                    var div = new VisualElement();
                    div.style.height = new StyleLength(1f);
                    div.style.marginTop = new StyleLength(4f);
                    div.style.marginBottom = new StyleLength(6f);
                    div.style.backgroundColor = new StyleColor(NativeUiHelper.DividerColor);
                    scroll.Add(div);

                    int weaponSum = weapons.Sum(w => w.Count);
                    AddOptionRow(
                        LocalizationService.T("dofus_qol.market.type_weapons_all"),
                        weaponSum,
                        _selectedTypeMode == "weapons",
                        () => SelectSubtype("weapons", 0),
                        indent: false,
                        bold: true);

                    foreach (var w in weapons)
                    {
                        int capturedId = w.TypeId;
                        AddOptionRow(DisplayName(w), w.Count, _selectedTypeMode == "type" && _selectedTypeId == capturedId,
                            () => SelectSubtype("type", capturedId), indent: true);
                    }
                }
            }
            else
            {
                foreach (var o in options.OrderBy(DisplayName, StringComparer.CurrentCultureIgnoreCase))
                {
                    int capturedId = o.TypeId;
                    AddOptionRow(DisplayName(o), o.Count, _selectedTypeMode == "type" && _selectedTypeId == capturedId,
                        () => SelectSubtype("type", capturedId));
                }
            }

            var anchorRect = anchor.worldBound;
            void PositionMenu()
            {
                if (_typeDropdownMenu == null) return;
                var rb = root.worldBound;
                if (rb.width <= 0f || rb.height <= 0f) return;

                float mw = _typeDropdownMenu.worldBound.width;
                if (float.IsNaN(mw) || mw <= 1f) mw = 260f;
                float mh = _typeDropdownMenu.worldBound.height;
                if (float.IsNaN(mh) || mh <= 1f) mh = 280f;

                float left = Math.Clamp(anchorRect.x - rb.x, 12f, Math.Max(12f, rb.width - mw - 12f));
                float belowTop = anchorRect.yMax - rb.y + 4f;
                float top = belowTop + mh <= rb.height - 12f
                    ? belowTop
                    : Math.Max(12f, anchorRect.y - rb.y - mh - 4f);

                _typeDropdownMenu.style.left = new StyleLength(left);
                _typeDropdownMenu.style.top = new StyleLength(top);
            }

            _typeDropdownMenu.RegisterCallback<GeometryChangedEvent>(DelegateSupport.ConvertDelegate<EventCallback<GeometryChangedEvent>>(
                new Action<GeometryChangedEvent>(_ => PositionMenu())), TrickleDown.NoTrickleDown);

            root.Add(_typeDropdownBackdrop);
            root.Add(_typeDropdownMenu);
            PositionMenu();
            _typeDropdownMenu.BringToFront();
            _typeDropdownOpen = true;
            RenderTypeDropdownTrigger();
        }

        private void CloseTypeDropdown()
        {
            bool wasOpen = _typeDropdownOpen;
            _typeDropdownOpen = false;
            try { _typeDropdownMenu?.RemoveFromHierarchy(); } catch { }
            try { _typeDropdownBackdrop?.RemoveFromHierarchy(); } catch { }
            _typeDropdownMenu = null;
            _typeDropdownBackdrop = null;
            if (wasOpen && _typeDropdownBtnHost != null && _root != null)
                RenderTypeDropdownTrigger();
        }

        private List<CatalogEntry> GetFilteredCatalog()
        {
            string query = (_searchText ?? "").Trim().ToLowerInvariant();
            int minLvl = int.TryParse((_minLvlText ?? "").Trim(), out int mn) ? Math.Max(0, mn) : 0;
            int maxLvl = int.TryParse((_maxLvlText ?? "").Trim(), out int mx) && mx > 0 ? mx : int.MaxValue;

            return _catalogItems
                .Where(c => (_selectedHouseFilter == 0 || c.HouseId == _selectedHouseFilter)
                         && (_selectedHouseFilter <= 0
                             || _selectedTypeMode == "all"
                             || (_selectedTypeMode == "weapons" && c.IsWeapon)
                             || (_selectedTypeMode == "type" && (_selectedTypeId <= 0 || c.TypeId == _selectedTypeId)))
                         && c.Level >= minLvl && c.Level <= maxLvl
                         && (query.Length == 0 || c.Name.ToLowerInvariant().IndexOf(query, StringComparison.Ordinal) >= 0))
                .OrderBy(c => c.MinPrice)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private void RenderCatalogList()
        {
            if (_catalogScroll == null) return;
            HideTooltip();
            _catalogScroll.contentContainer.Clear();
            _catalogScroll.Clear();

            var filtered = GetFilteredCatalog();
            int totalPages = Math.Max(1, (filtered.Count + PageSize - 1) / PageSize);
            _pageIndex = Math.Clamp(_pageIndex, 0, totalPages - 1);

            if (_pagerLabel != null)
                _pagerLabel.text = LocalizationService.T("dofus_qol.market.page_info", _pageIndex + 1, totalPages, filtered.Count);

            if (filtered.Count == 0)
            {
                _catalogScroll.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.no_items"), 15f, false, NativeUiHelper.MutedText));
                return;
            }

            foreach (var entry in filtered.Skip(_pageIndex * PageSize).Take(PageSize))
            {
                bool isSelected = _selectedCatalogItem != null
                    && _selectedCatalogItem.HouseId == entry.HouseId
                    && _selectedCatalogItem.Gid == entry.Gid;

                var row = new VisualElement();
                row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                row.style.alignItems = new StyleEnum<Align>(Align.Center);
                row.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                row.style.paddingLeft = row.style.paddingRight = new StyleLength(8f);
                row.style.paddingTop = row.style.paddingBottom = new StyleLength(6f);
                row.style.marginBottom = new StyleLength(5f);
                row.style.backgroundColor = new StyleColor(isSelected ? NativeUiHelper.RowSelectedBg : NativeUiHelper.CardBg);
                NativeUiHelper.Round(row, 4f);
                NativeUiHelper.SetBorder(row, isSelected ? 1.5f : 1f, isSelected ? NativeUiHelper.AccentEmerald : NativeUiHelper.BorderSubtle);
                row.style.borderLeftWidth = new StyleFloat(isSelected ? 4f : 3f);

                var leftPart = new VisualElement();
                leftPart.pickingMode = PickingMode.Ignore;
                leftPart.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                leftPart.style.alignItems = new StyleEnum<Align>(Align.Center);
                leftPart.style.flexGrow = new StyleFloat(1f);

                var tile = NativeUiHelper.IconTile(entry.IconId, 42f);
                tile.style.marginRight = new StyleLength(10f);
                leftPart.Add(tile);

                var textCol = new VisualElement();
                textCol.pickingMode = PickingMode.Ignore;
                textCol.style.flexGrow = new StyleFloat(1f);

                var titleLbl = NativeUiHelper.Label(entry.Name, 15f, true);
                titleLbl.pickingMode = PickingMode.Ignore;
                textCol.Add(titleLbl);

                string typeLabel = !string.IsNullOrEmpty(entry.TypeName)
                    ? entry.TypeName
                    : LocalizationService.T("dofus_qol.market.house." + entry.HouseId);
                string sub = $"{LocalizationService.T("dofus_qol.market.lvl_short", entry.Level)}  ·  {typeLabel}";
                var subLbl = NativeUiHelper.Label(sub, 13f, false, NativeUiHelper.MutedText);
                subLbl.pickingMode = PickingMode.Ignore;
                textCol.Add(subLbl);

                leftPart.Add(textCol);
                row.Add(leftPart);

                var priceCol = new VisualElement();
                priceCol.pickingMode = PickingMode.Ignore;
                priceCol.style.alignItems = new StyleEnum<Align>(Align.FlexEnd);
                priceCol.style.flexShrink = new StyleFloat(0f);

                var minLbl = NativeUiHelper.Label(
                    LocalizationService.T("dofus_qol.market.min_price", LocalizationService.FormatNumber(entry.MinPrice), entry.LotCount),
                    14f, true, NativeUiHelper.AccentGold);
                minLbl.pickingMode = PickingMode.Ignore;
                priceCol.Add(minLbl);

                if (entry.AvgPrice > 0)
                {
                    var avgLbl = NativeUiHelper.Label(
                        LocalizationService.T("dofus_qol.market.avg_price", LocalizationService.FormatNumber(entry.AvgPrice)),
                        12f, false, NativeUiHelper.MutedText);
                    avgLbl.pickingMode = PickingMode.Ignore;
                    priceCol.Add(avgLbl);
                }

                row.Add(priceCol);

                var captured = entry;
                row.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(e =>
                    {
                        if (e.button != 0) return;
                        _selectedCatalogItem = captured;
                        RenderCatalogList();
                        LoadItemOffers(captured.HouseId, captured.Gid);
                    })), TrickleDown.NoTrickleDown);

                row.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ => ShowSimpleItemTooltip(row, captured.Gid, null, 1, 0))),
                    TrickleDown.NoTrickleDown);
                row.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ => HideTooltip())),
                    TrickleDown.NoTrickleDown);

                _catalogScroll.Add(row);
            }
        }

        private void RenderBuyerStrip()
        {
            if (_buyerBannerCard == null) return;
            _buyerBannerCard.Clear();

            var buyer = _members.FirstOrDefault(m => m.CharacterId == _buyerCharId) ?? _members.FirstOrDefault();

            var topSummary = new VisualElement();
            topSummary.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            topSummary.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            topSummary.style.alignItems = new StyleEnum<Align>(Align.Center);

            var leftCol = new VisualElement();
            leftCol.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            leftCol.style.alignItems = new StyleEnum<Align>(Align.Center);
            string buyerName = buyer != null
                ? $"{LocalizationService.T("dofus_qol.market.buyer_label")} {buyer.Name}"
                : LocalizationService.T("dofus_qol.market.buyer_label");
            leftCol.Add(NativeUiHelper.Label(buyerName, 16f, true, UnityEngine.Color.white));
            topSummary.Add(leftCol);

            if (buyer != null)
            {
                var rightCol = new VisualElement();
                rightCol.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                rightCol.style.alignItems = new StyleEnum<Align>(Align.Center);
                rightCol.Add(NativeUiHelper.Label(
                    LocalizationService.T("dofus_qol.market.buyer_kamas_available", LocalizationService.FormatNumber(buyer.Kamas)),
                    15f, true, NativeUiHelper.AccentGold));
                topSummary.Add(rightCol);
            }
            _buyerBannerCard.Add(topSummary);

            if (_members.Count > 1)
            {
                var switchRow = new VisualElement();
                switchRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                switchRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                switchRow.style.alignItems = new StyleEnum<Align>(Align.Center);
                switchRow.style.marginTop = new StyleLength(6f);

                var lbl = NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.buyer_switch_label"), 13f, false, NativeUiHelper.MutedText);
                lbl.style.marginRight = new StyleLength(6f);
                lbl.style.marginBottom = new StyleLength(3f);
                switchRow.Add(lbl);

                foreach (var m in _members)
                {
                    bool active = _buyerCharId == m.CharacterId;
                    long capturedId = m.CharacterId;
                    string btnText = $"{m.Name} ({LocalizationService.FormatNumber(m.Kamas)} k)";
                    var btn = NativeUiHelper.MakeSegmentedOption(
                        () =>
                        {
                            _buyerCharId = capturedId;
                            RenderBuyerStrip();
                            RenderOffersPane();
                        },
                        btnText,
                        active,
                        !m.InFight,
                        13f);
                    btn.style.marginRight = new StyleLength(5f);
                    btn.style.marginBottom = new StyleLength(3f);
                    switchRow.Add(btn);
                }
                _buyerBannerCard.Add(switchRow);
            }
        }

        private void RenderOffersPane()
        {
            if (_offersHeaderBox == null || _offersScroll == null) return;
            _offersHeaderBox.Clear();
            _offersScroll.contentContainer.Clear();
            _offersScroll.Clear();

            if (_selectedCatalogItem == null)
            {
                _offersHeaderBox.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.select_item_hint"), 15f, false, NativeUiHelper.MutedText));
                return;
            }

            var headerRow = new VisualElement();
            headerRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            headerRow.style.alignItems = new StyleEnum<Align>(Align.Center);

            var icon = NativeUiHelper.IconTile(_selectedCatalogItem.IconId, 48f);
            icon.style.marginRight = new StyleLength(12f);
            headerRow.Add(icon);

            var info = new VisualElement();
            info.style.flexGrow = new StyleFloat(1f);
            info.Add(NativeUiHelper.Label(_selectedCatalogItem.Name, 17f, true));
            string itemTypeLabel = !string.IsNullOrEmpty(_selectedCatalogItem.TypeName)
                ? _selectedCatalogItem.TypeName
                : LocalizationService.T("dofus_qol.market.house." + _selectedCatalogItem.HouseId);
            string avgStr = _selectedCatalogItem.AvgPrice > 0
                ? $"{itemTypeLabel}  ·  {LocalizationService.T("dofus_qol.market.avg_price", LocalizationService.FormatNumber(_selectedCatalogItem.AvgPrice))}"
                : itemTypeLabel;
            info.Add(NativeUiHelper.Label($"{LocalizationService.T("dofus_qol.market.lvl_short", _selectedCatalogItem.Level)}  ·  {avgStr}", 14f, false, NativeUiHelper.AccentGold));
            headerRow.Add(info);
            _offersHeaderBox.Add(headerRow);

            if (!(_selectedOffersData is JsonElement data) || !data.TryGetProperty("offers", out var offersEl))
            {
                _offersScroll.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.loading"), 15f, false, NativeUiHelper.MutedText));
                return;
            }

            var lots = data.TryGetProperty("lots", out var lotsEl)
                ? lotsEl.EnumerateArray().Select(x => x.GetInt32()).ToList()
                : new List<int> { 1, 10, 100, 1000 };

            var offers = offersEl.EnumerateArray().ToList();
            if (offers.Count == 0)
            {
                _offersScroll.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.no_offers"), 15f, false, NativeUiHelper.MutedText));
                return;
            }

            int houseId = _selectedCatalogItem.HouseId;
            int gid = _selectedCatalogItem.Gid;

            foreach (var offer in offers)
            {
                int offerId = Int(offer, "offerId");
                var prices = offer.TryGetProperty("prices", out var pArr)
                    ? pArr.EnumerateArray().Select(x => x.GetInt64()).ToList()
                    : new List<long>();
                JsonElement? effEl = offer.TryGetProperty("effects", out var eArr) ? eArr : (JsonElement?)null;

                var card = new VisualElement();
                card.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                card.style.paddingLeft = card.style.paddingRight = new StyleLength(10f);
                card.style.paddingTop = card.style.paddingBottom = new StyleLength(8f);
                card.style.marginBottom = new StyleLength(8f);
                card.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
                NativeUiHelper.Round(card, 4f);
                NativeUiHelper.SetBorder(card, 1f, NativeUiHelper.BorderSubtle);

                var details = NativeUiHelper.GetItemDetails(gid, effEl);
                if (details.Effects.Count > 0)
                {
                    var effHeader = NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.effects_title"), 13f, true, NativeUiHelper.MutedText);
                    effHeader.style.marginBottom = new StyleLength(3f);
                    card.Add(effHeader);

                    foreach (var line in details.Effects.Take(8))
                    {
                        var col = line.IsNegative
                            ? new UnityEngine.Color(0.96f, 0.45f, 0.45f, 1f)
                            : new UnityEngine.Color(0.55f, 0.94f, 0.72f, 1f);
                        var effLbl = NativeUiHelper.Label("• " + line.Text, 14f, false, col);
                        effLbl.style.marginBottom = new StyleLength(2f);
                        card.Add(effLbl);
                    }
                }

                var btnRow = new VisualElement();
                btnRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                btnRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                btnRow.style.marginTop = new StyleLength(6f);

                var buyer = _members.FirstOrDefault(m => m.CharacterId == _buyerCharId);

                for (int i = 0; i < Math.Min(lots.Count, prices.Count); i++)
                {
                    long price = prices[i];
                    if (price <= 0) continue;
                    int lotQty = lots[i];
                    long capturedPrice = price;
                    int capturedLot = lotQty;
                    bool canAfford = !_busy && buyer != null && !buyer.InFight && buyer.Kamas >= capturedPrice;

                    var buyBtn = NativeUiHelper.MakePrimaryButton(
                        () => ExecuteBuy(houseId, offerId, capturedLot, capturedPrice),
                        LocalizationService.T("dofus_qol.market.lot_btn", capturedLot, LocalizationService.FormatNumber(capturedPrice)),
                        canAfford,
                        14f,
                        goldAccent: false);
                    buyBtn.style.marginRight = new StyleLength(8f);
                    buyBtn.style.marginBottom = new StyleLength(4f);
                    btnRow.Add(buyBtn);
                }

                card.Add(btnRow);

                card.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ => ShowSimpleItemTooltip(card, gid, effEl, 1, 0))),
                    TrickleDown.NoTrickleDown);
                card.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ => HideTooltip())),
                    TrickleDown.NoTrickleDown);

                _offersScroll.Add(card);
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SUB-TAB 2: SELL & MY LISTINGS
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureSellShell()
        {
            if (_bodyHost == null) return;
            if (_sellShell != null && NativeUiHelper.IsChildOf(_sellShell, _bodyHost)) return;
            if (_sellShell != null)
            {
                try { _sellShell.RemoveFromHierarchy(); } catch { }
                _sellShell = null;
            }

            _sellShell = new VisualElement();
            _sellShell.style.flexGrow = new StyleFloat(1f);
            _sellShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _sellShell.style.minHeight = new StyleLength(0f);

            // Left: Character Bag Sell + Quote Panel
            var left = new VisualElement();
            left.style.flexGrow = new StyleFloat(1f);
            left.style.flexBasis = new StyleLength(0f);
            left.style.minHeight = new StyleLength(0f);
            left.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            left.style.paddingLeft = left.style.paddingRight = new StyleLength(10f);
            left.style.paddingTop = left.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(left, 5f);
            NativeUiHelper.SetBorder(left, 1f, NativeUiHelper.BorderSubtle);

            _sellLeftHeader = new VisualElement();
            _sellLeftHeader.style.flexShrink = new StyleFloat(0f);
            _sellLeftHeader.style.marginBottom = new StyleLength(6f);
            _sellLeftHeader.Add(NativeUiHelper.MakeSectionHeader(
                LocalizationService.T("dofus_qol.market.sell_section_title", 0),
                NativeUiHelper.AccentEmerald, 15f));
            left.Add(_sellLeftHeader);

            _sellerStrip = new VisualElement();
            _sellerStrip.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _sellerStrip.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _sellerStrip.style.alignItems = new StyleEnum<Align>(Align.Center);
            _sellerStrip.style.flexShrink = new StyleFloat(0f);
            _sellerStrip.style.marginBottom = new StyleLength(6f);
            left.Add(_sellerStrip);

            _sellableScroll = new ScrollView(ScrollViewMode.Vertical);
            _sellableScroll.style.flexGrow = new StyleFloat(1f);
            _sellableScroll.style.minHeight = new StyleLength(0f);
            _sellableScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _sellableScroll.style.paddingLeft = _sellableScroll.style.paddingRight = new StyleLength(8f);
            _sellableScroll.style.paddingTop = _sellableScroll.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_sellableScroll, 4f);
            NativeUiHelper.SetBorder(_sellableScroll, 1f, NativeUiHelper.BorderSubtle);
            left.Add(_sellableScroll);

            // Persistent Quote & Sell Input Box
            var sellPanel = new VisualElement();
            sellPanel.style.flexShrink = new StyleFloat(0f);
            sellPanel.style.marginTop = new StyleLength(8f);
            sellPanel.style.paddingLeft = sellPanel.style.paddingRight = new StyleLength(10f);
            sellPanel.style.paddingTop = sellPanel.style.paddingBottom = new StyleLength(8f);
            sellPanel.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(sellPanel, 4f);
            NativeUiHelper.SetBorder(sellPanel, 1f, NativeUiHelper.BorderSubtle);

            _sellQuoteBox = new VisualElement();
            _sellQuoteBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _sellQuoteBox.style.marginBottom = new StyleLength(6f);
            sellPanel.Add(_sellQuoteBox);

            var priceRow = new VisualElement();
            priceRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            priceRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            priceRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);

            _sellPriceInput = new DofusTextField();
            _sellPriceInput.maxLength = 15;
            _sellPriceInput.placeholder = LocalizationService.T("dofus_qol.market.price_placeholder");
            _sellPriceInput.text = _sellPriceText;
            _sellPriceInput.style.width = new StyleLength(170f);
            _sellPriceInput.style.marginRight = new StyleLength(8f);
            NativeUiHelper.StyleTextField(_sellPriceInput, 15f, 36f);
            _sellPriceInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _sellPriceText = e.newValue ?? "";
                    UpdateSellTaxPreview();
                })));
            priceRow.Add(_sellPriceInput);

            var compBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                long suggested = GetSuggestedSellPrice();
                if (suggested > 0)
                {
                    _sellPriceText = suggested.ToString();
                    try { _sellPriceInput?.SetValueWithoutNotify(_sellPriceText); } catch { }
                    if (_sellPriceInput != null) _sellPriceInput.text = _sellPriceText;
                    UpdateSellTaxPreview();
                }
            }, LocalizationService.T("dofus_qol.market.competitive_btn"), true, 13f);
            compBtn.style.marginRight = new StyleLength(8f);
            priceRow.Add(compBtn);

            _sellActionButtonsHost = new VisualElement();
            _sellActionButtonsHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _sellActionButtonsHost.style.alignItems = new StyleEnum<Align>(Align.Center);
            _sellActionButtonsHost.style.marginLeft = new StyleLength(StyleKeyword.Auto);
            _sellActionButtonsHost.style.flexShrink = new StyleFloat(0f);
            priceRow.Add(_sellActionButtonsHost);

            sellPanel.Add(priceRow);

            _sellTaxLabel = NativeUiHelper.MakeMultilineLabel("", 14f, false, NativeUiHelper.AccentGold);
            _sellTaxLabel.style.marginTop = new StyleLength(5f);
            sellPanel.Add(_sellTaxLabel);

            _sellAllPreviewLabel = NativeUiHelper.MakeMultilineLabel("", 13f, false, NativeUiHelper.MutedText);
            _sellAllPreviewLabel.style.marginTop = new StyleLength(3f);
            sellPanel.Add(_sellAllPreviewLabel);

            left.Add(sellPanel);
            _sellShell.Add(left);

            var sep = new VisualElement();
            sep.style.width = new StyleLength(12f);
            sep.style.flexShrink = new StyleFloat(0f);
            sep.style.alignItems = new StyleEnum<Align>(Align.Center);
            var sepLine = new VisualElement();
            sepLine.style.width = new StyleLength(1f);
            sepLine.style.flexGrow = new StyleFloat(1f);
            sepLine.style.backgroundColor = new StyleColor(NativeUiHelper.DividerColor);
            sep.Add(sepLine);
            _sellShell.Add(sep);

            // Right: My Active Listings across all 7 HDVs
            var right = new VisualElement();
            right.style.flexGrow = new StyleFloat(1f);
            right.style.flexBasis = new StyleLength(0f);
            right.style.minHeight = new StyleLength(0f);
            right.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            right.style.paddingLeft = right.style.paddingRight = new StyleLength(10f);
            right.style.paddingTop = right.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(right, 5f);
            NativeUiHelper.SetBorder(right, 1f, NativeUiHelper.BorderSubtle);

            _sellRightHeader = new VisualElement();
            _sellRightHeader.style.flexShrink = new StyleFloat(0f);
            _sellRightHeader.style.marginBottom = new StyleLength(6f);
            _sellRightHeader.Add(NativeUiHelper.MakeSectionHeader(
                LocalizationService.T("dofus_qol.market.listings_section_title", 0),
                NativeUiHelper.AccentGold, 15f));
            right.Add(_sellRightHeader);

            _withdrawStrip = new VisualElement();
            _withdrawStrip.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _withdrawStrip.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _withdrawStrip.style.alignItems = new StyleEnum<Align>(Align.Center);
            _withdrawStrip.style.flexShrink = new StyleFloat(0f);
            _withdrawStrip.style.marginBottom = new StyleLength(6f);
            right.Add(_withdrawStrip);

            _myListingsScroll = new ScrollView(ScrollViewMode.Vertical);
            _myListingsScroll.style.flexGrow = new StyleFloat(1f);
            _myListingsScroll.style.minHeight = new StyleLength(0f);
            _myListingsScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _myListingsScroll.style.paddingLeft = _myListingsScroll.style.paddingRight = new StyleLength(8f);
            _myListingsScroll.style.paddingTop = _myListingsScroll.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_myListingsScroll, 4f);
            NativeUiHelper.SetBorder(_myListingsScroll, 1f, NativeUiHelper.BorderSubtle);
            right.Add(_myListingsScroll);

            _sellShell.Add(right);
            _bodyHost.Add(_sellShell);
        }

        private void RenderSellerAndWithdrawStrips()
        {
            if (_sellerStrip != null)
            {
                _sellerStrip.Clear();
                var lbl = NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.seller_char_label"), 14f, true, NativeUiHelper.MutedText);
                lbl.style.marginRight = new StyleLength(6f);
                lbl.style.marginBottom = new StyleLength(4f);
                _sellerStrip.Add(lbl);

                foreach (var m in _members)
                {
                    bool active = _sellerCharId == m.CharacterId;
                    long cid = m.CharacterId;
                    var btn = NativeUiHelper.MakeSegmentedOption(
                        () =>
                        {
                            _sellerCharId = cid;
                            _selectedSellItem = null;
                            RenderSellerAndWithdrawStrips();
                            LoadSellableOnly();
                        },
                        m.Name,
                        active,
                        true,
                        13f);
                    btn.style.marginRight = new StyleLength(5f);
                    btn.style.marginBottom = new StyleLength(4f);
                    _sellerStrip.Add(btn);
                }
            }

            if (_withdrawStrip != null)
            {
                _withdrawStrip.Clear();
                var lbl = NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.withdraw_to_label"), 14f, true, NativeUiHelper.MutedText);
                lbl.style.marginRight = new StyleLength(6f);
                lbl.style.marginBottom = new StyleLength(4f);
                _withdrawStrip.Add(lbl);

                foreach (var m in _members)
                {
                    bool active = _withdrawCharId == m.CharacterId;
                    long cid = m.CharacterId;
                    var btn = NativeUiHelper.MakeSegmentedOption(
                        () =>
                        {
                            _withdrawCharId = cid;
                            RenderSellerAndWithdrawStrips();
                        },
                        $"{m.Name} ({LocalizationService.FormatNumber(m.PodsCarried)}/{LocalizationService.FormatNumber(m.PodsCapacity)})",
                        active,
                        !m.InFight,
                        12f,
                        NativeUiHelper.AccentBlue);
                    btn.style.marginRight = new StyleLength(5f);
                    btn.style.marginBottom = new StyleLength(4f);
                    _withdrawStrip.Add(btn);
                }
            }
        }

        private void RenderSellableList()
        {
            if (_sellableScroll == null) return;
            _sellableScroll.contentContainer.Clear();
            _sellableScroll.Clear();

            if (!(_sellableData is JsonElement data) || !data.TryGetProperty("items", out var arr))
            {
                if (_sellLeftHeader != null)
                {
                    _sellLeftHeader.Clear();
                    _sellLeftHeader.Add(NativeUiHelper.MakeSectionHeader(
                        LocalizationService.T("dofus_qol.market.sell_section_title", 0),
                        NativeUiHelper.AccentEmerald, 15f));
                }
                _sellableScroll.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.loading"), 15f, false, NativeUiHelper.MutedText));
                RenderSellQuoteBox();
                return;
            }

            var items = arr.EnumerateArray().ToList();
            if (_sellLeftHeader != null)
            {
                _sellLeftHeader.Clear();
                _sellLeftHeader.Add(NativeUiHelper.MakeSectionHeader(
                    LocalizationService.T("dofus_qol.market.sell_section_title", items.Count),
                    NativeUiHelper.AccentEmerald, 15f));
            }

            if (items.Count == 0)
            {
                _sellableScroll.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.market.no_sellable"), 14f, false, NativeUiHelper.MutedText));
                _selectedSellItem = null;
                RenderSellQuoteBox();
                return;
            }

            long selectedUid = _selectedSellItem is JsonElement sel ? Long(sel, "uid") : 0;
            JsonElement? matched = null;
            foreach (var it in items)
            {
                if (Long(it, "uid") == selectedUid)
                {
                    matched = it;
                    break;
                }
            }
            _selectedSellItem = matched;

            foreach (var item in items)
            {
                long uid = Long(item, "uid");
                int gid = Int(item, "gid");
                int qty = Int(item, "quantity");
                int houseId = Int(item, "houseId");
                int unitWeight = Int(item, "unitWeight");
                long avg = Long(item, "avgPrice");
                var (name, iconId) = NativeUiHelper.ItemOf(gid);
                string itemName = string.IsNullOrEmpty(name) ? ("#" + gid) : name;

                bool active = uid == (_selectedSellItem is JsonElement cur ? Long(cur, "uid") : 0);
                var row = new VisualElement();
                row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                row.style.alignItems = new StyleEnum<Align>(Align.Center);
                row.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                row.style.paddingLeft = row.style.paddingRight = new StyleLength(8f);
                row.style.paddingTop = row.style.paddingBottom = new StyleLength(6f);
                row.style.marginBottom = new StyleLength(5f);
                row.style.backgroundColor = new StyleColor(active ? NativeUiHelper.RowSelectedBg : NativeUiHelper.CardBg);
                NativeUiHelper.Round(row, 4f);
                NativeUiHelper.SetBorder(row, active ? 1.5f : 1f, active ? NativeUiHelper.AccentEmerald : NativeUiHelper.BorderSubtle);
                row.style.borderLeftWidth = new StyleFloat(active ? 4f : 3f);

                var leftPart = new VisualElement();
                leftPart.pickingMode = PickingMode.Ignore;
                leftPart.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                leftPart.style.alignItems = new StyleEnum<Align>(Align.Center);
                leftPart.style.flexGrow = new StyleFloat(1f);

                var tile = NativeUiHelper.IconTile(iconId, 40f);
                tile.style.marginRight = new StyleLength(10f);
                leftPart.Add(tile);

                var textCol = new VisualElement();
                textCol.pickingMode = PickingMode.Ignore;
                textCol.Add(NativeUiHelper.Label($"{itemName} ×{LocalizationService.FormatNumber(qty)}", 15f, true));
                textCol.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.house." + houseId), 13f, false, NativeUiHelper.MutedText));
                leftPart.Add(textCol);
                row.Add(leftPart);

                if (avg > 0)
                {
                    var avgLbl = NativeUiHelper.Label(
                        LocalizationService.T("dofus_qol.market.avg_price", LocalizationService.FormatNumber(avg)),
                        13f, true, NativeUiHelper.AccentGold);
                    avgLbl.pickingMode = PickingMode.Ignore;
                    row.Add(avgLbl);
                }

                JsonElement captured = item.Clone();
                JsonElement? effEl = captured.TryGetProperty("effects", out var eArr) ? eArr : (JsonElement?)null;

                row.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(e =>
                    {
                        if (e.button != 0) return;
                        _selectedSellItem = captured;
                        _selectedSellLot = PickDefaultLot(captured);
                        long sug = GetSuggestedSellPrice();
                        if (sug > 0)
                        {
                            _sellPriceText = sug.ToString();
                            try { _sellPriceInput?.SetValueWithoutNotify(_sellPriceText); } catch { }
                            if (_sellPriceInput != null) _sellPriceInput.text = _sellPriceText;
                        }
                        RenderSellableList();
                    })), TrickleDown.NoTrickleDown);

                row.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ => ShowSimpleItemTooltip(row, gid, effEl, qty, unitWeight))),
                    TrickleDown.NoTrickleDown);
                row.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ => HideTooltip())),
                    TrickleDown.NoTrickleDown);

                _sellableScroll.Add(row);
            }

            RenderSellQuoteBox();
        }

        private void RenderSellQuoteBox()
        {
            if (_sellQuoteBox == null) return;
            _sellQuoteBox.Clear();

            if (!(_selectedSellItem is JsonElement item))
            {
                _sellQuoteBox.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.market.select_sell_hint"), 14f, false, NativeUiHelper.MutedText));
                UpdateSellTaxPreview();
                return;
            }

            int gid = Int(item, "gid");
            int qty = Int(item, "quantity");
            int houseId = Int(item, "houseId");
            int myCount = Int(item, "myListingCount");
            int maxListings = Int(item, "maxListings");
            var (name, _) = NativeUiHelper.ItemOf(gid);
            string itemName = string.IsNullOrEmpty(name) ? ("#" + gid) : name;

            _sellQuoteBox.Add(NativeUiHelper.Label(
                $"{itemName}  ·  {LocalizationService.T("dofus_qol.market.house." + houseId)}  ·  {LocalizationService.T("dofus_qol.market.listing_slots", myCount, maxListings)}",
                15f, true, NativeUiHelper.AccentGold));

            var lotsRow = new VisualElement();
            lotsRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            lotsRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            lotsRow.style.marginTop = new StyleLength(6f);

            var lots = item.TryGetProperty("lots", out var lEl)
                ? lEl.EnumerateArray().Select(x => x.GetInt32()).ToList()
                : new List<int> { 1 };
            var lowest = item.TryGetProperty("lowestPrices", out var pEl)
                ? pEl.EnumerateArray().Select(x => x.GetInt64()).ToList()
                : new List<long>();

            for (int i = 0; i < lots.Count; i++)
            {
                int lQty = lots[i];
                bool enabled = qty >= lQty;
                bool active = _selectedSellLot == lQty;
                long low = i < lowest.Count ? lowest[i] : 0;
                string txt = low > 0 ? $"x{lQty} ({LocalizationService.FormatNumber(low)} k)" : $"x{lQty}";
                int capturedLot = lQty;

                var lotBtn = NativeUiHelper.MakeSegmentedOption(
                    () =>
                    {
                        _selectedSellLot = capturedLot;
                        long sug = GetSuggestedSellPrice();
                        if (sug > 0)
                        {
                            _sellPriceText = sug.ToString();
                            try { _sellPriceInput?.SetValueWithoutNotify(_sellPriceText); } catch { }
                            if (_sellPriceInput != null) _sellPriceInput.text = _sellPriceText;
                        }
                        RenderSellQuoteBox();
                    },
                    txt,
                    active,
                    enabled,
                    13f);
                lotBtn.style.marginRight = new StyleLength(6f);
                lotBtn.style.marginBottom = new StyleLength(4f);
                lotsRow.Add(lotBtn);
            }

            _sellQuoteBox.Add(lotsRow);
            UpdateSellTaxPreview();
        }

        private void UpdateSellTaxPreview()
        {
            if (_sellTaxLabel == null) return;
            if (!(_selectedSellItem is JsonElement item))
            {
                _sellTaxLabel.text = "";
                if (_sellAllPreviewLabel != null)
                {
                    _sellAllPreviewLabel.text = "";
                    _sellAllPreviewLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }
                RenderSellActionButtons(false, false, 0);
                return;
            }

            string raw = !string.IsNullOrWhiteSpace(_sellPriceInput?.text) ? _sellPriceInput.text : _sellPriceText;
            bool hasManual = MultiHeroInventoryView.TryParseKamasAmount(raw, out long price) && price > 0;

            int houseId = Int(item, "houseId");
            int qty = Int(item, "quantity");
            int myCount = Int(item, "myListingCount");
            int maxListings = Int(item, "maxListings");
            int slotsLeft = maxListings > 0 ? Math.Max(0, maxListings - myCount) : int.MaxValue;
            float pct = _houseTaxes.TryGetValue(houseId, out float t) ? t : 2f;
            if (item.TryGetProperty("taxPercentage", out var tpEl) && tpEl.TryGetSingle(out float tpVal))
                pct = tpVal;

            if (!hasManual)
            {
                _sellTaxLabel.text = LocalizationService.T("dofus_qol.market.tax_label", 0);
            }
            else
            {
                long tax = ComputeMarketTax(price, pct);
                _sellTaxLabel.text = LocalizationService.T("dofus_qol.market.tax_label", LocalizationService.FormatNumber(tax));
            }

            var preview = BuildSellAllPreview(item, hasManual ? price : 0L, pct);
            if (_sellAllPreviewLabel != null)
            {
                if (preview.TotalLots <= 0)
                {
                    _sellAllPreviewLabel.text = "";
                    _sellAllPreviewLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }
                else if (preview.LeftoverUnits > 0)
                {
                    _sellAllPreviewLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                    _sellAllPreviewLabel.style.color = new StyleColor(NativeUiHelper.AccentAmber);
                    _sellAllPreviewLabel.text = LocalizationService.T(
                        "dofus_qol.market.sell_all_preview_partial",
                        preview.BreakdownText,
                        LocalizationService.FormatNumber(preview.TotalRevenue),
                        LocalizationService.FormatNumber(preview.TotalTax),
                        LocalizationService.FormatNumber(preview.LeftoverUnits));
                }
                else
                {
                    _sellAllPreviewLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                    _sellAllPreviewLabel.style.color = new StyleColor(NativeUiHelper.MutedText);
                    _sellAllPreviewLabel.text = LocalizationService.T(
                        "dofus_qol.market.sell_all_preview",
                        preview.BreakdownText,
                        LocalizationService.FormatNumber(preview.TotalRevenue),
                        LocalizationService.FormatNumber(preview.TotalTax));
                }
            }

            int selectedLot = _selectedSellLot > 0 ? _selectedSellLot : 1;
            bool canPublishSingle = !_busy && hasManual && qty >= selectedLot && slotsLeft > 0;
            bool canPublishAll = !_busy && preview.TotalLots > 0;
            RenderSellActionButtons(canPublishSingle, canPublishAll, preview.TotalLots);
        }

        private void RenderSellActionButtons(bool canPublishSingle, bool canPublishAll, int sellAllLotCount)
        {
            if (_sellActionButtonsHost == null) return;
            _sellActionButtonsHost.Clear();

            var publishBtn = NativeUiHelper.MakePrimaryButton(
                PublishSelectedSellItem,
                LocalizationService.T("dofus_qol.market.publish_btn"),
                canPublishSingle,
                14f,
                goldAccent: false);
            _sellActionButtonsHost.Add(publishBtn);

            string allLabel = sellAllLotCount > 0
                ? LocalizationService.T("dofus_qol.market.publish_all_btn_count", sellAllLotCount)
                : LocalizationService.T("dofus_qol.market.publish_all_btn");
            var publishAllBtn = NativeUiHelper.MakePrimaryButton(
                PublishSelectedSellStackAll,
                allLabel,
                canPublishAll,
                14f,
                goldAccent: true);
            publishAllBtn.style.marginLeft = new StyleLength(8f);
            _sellActionButtonsHost.Add(publishAllBtn);
        }

        private static long ComputeMarketTax(long price, float pct)
        {
            if (price <= 0 || pct <= 0f) return 0;
            return (long)Math.Max(Math.Round((double)((float)price * pct / 100f), MidpointRounding.ToEven), 1.0);
        }

        private (int TotalLots, int TotalUnits, int LeftoverUnits, long TotalRevenue, long TotalTax, string BreakdownText) BuildSellAllPreview(
            JsonElement item, long manualPrice, float taxPct)
        {
            int qty = Int(item, "quantity");
            int myCount = Int(item, "myListingCount");
            int maxListings = Int(item, "maxListings");
            int remainingSlots = maxListings > 0 ? Math.Max(0, maxListings - myCount) : int.MaxValue;
            if (qty <= 0 || remainingSlots <= 0)
                return (0, 0, qty, 0, 0, "");

            bool itemStacks = !item.TryGetProperty("itemStacks", out var stEl) || stEl.ValueKind != JsonValueKind.False;
            var lots = item.TryGetProperty("lots", out var lEl)
                ? lEl.EnumerateArray().Select(x => x.GetInt32()).ToList()
                : new List<int> { 1 };
            var lowest = item.TryGetProperty("lowestPrices", out var pEl)
                ? pEl.EnumerateArray().Select(x => x.GetInt64()).ToList()
                : new List<long>();
            var suggested = item.TryGetProperty("suggestedPrices", out var sEl)
                ? sEl.EnumerateArray().Select(x => x.GetInt64()).ToList()
                : new List<long>();
            long avgUnit = Long(item, "avgPrice");

            IEnumerable<int> candidateSizes = itemStacks
                ? lots.Where(l => l > 0).Distinct().OrderByDescending(l => l)
                : (lots.Contains(1) ? (IEnumerable<int>)new[] { 1 } : Array.Empty<int>());

            int selectedLot = _selectedSellLot > 0 ? _selectedSellLot : 1;
            int remainingQty = qty;
            int slotsLeft = remainingSlots;
            int totalLots = 0;
            int totalUnits = 0;
            long totalRevenue = 0;
            long totalTax = 0;
            var breakdownParts = new List<string>();

            foreach (int lotSize in candidateSizes)
            {
                if (remainingQty < lotSize || slotsLeft <= 0)
                    continue;

                int idx = lots.IndexOf(lotSize);
                long lotPrice = 0;
                if (manualPrice > 0 && lotSize == selectedLot)
                {
                    lotPrice = manualPrice;
                }
                else
                {
                    if (idx >= 0 && idx < suggested.Count && suggested[idx] > 0)
                    {
                        lotPrice = suggested[idx];
                    }
                    else
                    {
                        long low = (idx >= 0 && idx < lowest.Count) ? lowest[idx] : 0;
                        if (low > 1) lotPrice = low - 1;
                        else if (low == 1) lotPrice = 1;
                        else if (avgUnit > 0) lotPrice = Math.Max(1L, avgUnit * lotSize);
                    }

                    if (lotPrice <= 0 && manualPrice > 0)
                        lotPrice = Math.Max(1L, (long)Math.Round((double)manualPrice * lotSize / selectedLot, MidpointRounding.AwayFromZero));
                }

                if (lotPrice <= 0)
                    continue;

                int countForSize = Math.Min(remainingQty / lotSize, slotsLeft);
                if (countForSize <= 0)
                    continue;

                long taxPerLot = ComputeMarketTax(lotPrice, taxPct);
                totalLots += countForSize;
                totalUnits += countForSize * lotSize;
                totalRevenue += lotPrice * countForSize;
                totalTax += taxPerLot * countForSize;
                remainingQty -= countForSize * lotSize;
                slotsLeft -= countForSize;
                breakdownParts.Add($"{countForSize} × (x{lotSize})");
            }

            return (totalLots, totalUnits, Math.Max(0, remainingQty), totalRevenue, totalTax, string.Join(" + ", breakdownParts));
        }

        private void RenderMyListingsList()
        {
            if (_myListingsScroll == null) return;
            _myListingsScroll.contentContainer.Clear();
            _myListingsScroll.Clear();

            if (!(_myListingsData is JsonElement data) || !data.TryGetProperty("listings", out var arr))
            {
                if (_sellRightHeader != null)
                {
                    _sellRightHeader.Clear();
                    _sellRightHeader.Add(NativeUiHelper.MakeSectionHeader(
                        LocalizationService.T("dofus_qol.market.listings_section_title", 0),
                        NativeUiHelper.AccentGold, 15f));
                }
                _myListingsScroll.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.loading"), 15f, false, NativeUiHelper.MutedText));
                return;
            }

            var listings = arr.EnumerateArray().ToList();
            if (_sellRightHeader != null)
            {
                _sellRightHeader.Clear();
                _sellRightHeader.Add(NativeUiHelper.MakeSectionHeader(
                    LocalizationService.T("dofus_qol.market.listings_section_title", listings.Count),
                    NativeUiHelper.AccentGold, 15f));
            }

            if (listings.Count == 0)
            {
                _myListingsScroll.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.market.no_listings"), 14f, false, NativeUiHelper.MutedText));
                return;
            }

            foreach (var l in listings)
            {
                int id = Int(l, "id");
                int houseId = Int(l, "houseId");
                int gid = Int(l, "gid");
                int qty = Int(l, "quantity");
                long price = Long(l, "price");
                long hoursLeft = Long(l, "hoursLeft");
                long lowest = Long(l, "lowestForLot");
                var (name, iconId) = NativeUiHelper.ItemOf(gid);
                string itemName = string.IsNullOrEmpty(name) ? ("#" + gid) : name;

                var card = new VisualElement();
                card.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                card.style.paddingLeft = card.style.paddingRight = new StyleLength(10f);
                card.style.paddingTop = card.style.paddingBottom = new StyleLength(8f);
                card.style.marginBottom = new StyleLength(6f);
                card.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
                NativeUiHelper.Round(card, 4f);
                NativeUiHelper.SetBorder(card, 1f, NativeUiHelper.BorderSubtle);

                var top = new VisualElement();
                top.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                top.style.alignItems = new StyleEnum<Align>(Align.Center);
                top.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);

                var leftInfo = new VisualElement();
                leftInfo.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                leftInfo.style.alignItems = new StyleEnum<Align>(Align.Center);
                var tile = NativeUiHelper.IconTile(iconId, 38f);
                tile.style.marginRight = new StyleLength(10f);
                leftInfo.Add(tile);

                var labels = new VisualElement();
                labels.Add(NativeUiHelper.Label($"{itemName} ×{qty}  ·  {LocalizationService.FormatNumber(price)} k", 15f, true));
                string meta = $"{LocalizationService.T("dofus_qol.market.house." + houseId)}  ·  {LocalizationService.T("dofus_qol.market.time_left_h", hoursLeft)}";
                if (lowest > 0)
                    meta += $"  ·  {LocalizationService.T("dofus_qol.market.lowest_label", qty, LocalizationService.FormatNumber(lowest))}";
                labels.Add(NativeUiHelper.Label(meta, 13f, false, NativeUiHelper.MutedText));
                leftInfo.Add(labels);
                top.Add(leftInfo);
                card.Add(top);

                var controls = new VisualElement();
                controls.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                controls.style.alignItems = new StyleEnum<Align>(Align.Center);
                controls.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                controls.style.marginTop = new StyleLength(6f);

                var priceField = new DofusTextField();
                priceField.maxLength = 15;
                priceField.placeholder = LocalizationService.T("dofus_qol.market.price_placeholder");
                priceField.text = (lowest > 1 && lowest < price ? lowest - 1 : price).ToString();
                priceField.style.width = new StyleLength(145f);
                priceField.style.marginRight = new StyleLength(6f);
                NativeUiHelper.StyleTextField(priceField, 14f, 34f);
                controls.Add(priceField);

                int capturedId = id;
                var repriceBtn = NativeUiHelper.MakeSecondaryButton(() =>
                {
                    if (!MultiHeroInventoryView.TryParseKamasAmount(priceField.text, out long newPrice) || newPrice <= 0)
                    {
                        SetFeedback(LocalizationService.T("dofus_qol.error.invalid_request"), true);
                        return;
                    }
                    ModifyListingPrice(capturedId, newPrice);
                }, LocalizationService.T("dofus_qol.market.reprice_btn"), !_busy, 13f);
                repriceBtn.style.marginRight = new StyleLength(6f);
                controls.Add(repriceBtn);

                var withdrawBtn = NativeUiHelper.MakeDangerButton(() => WithdrawListing(capturedId),
                    LocalizationService.T("dofus_qol.market.withdraw_btn"), !_busy, 13f);
                controls.Add(withdrawBtn);

                card.Add(controls);

                JsonElement? effEl = l.TryGetProperty("effects", out var eArr) ? eArr.Clone() : (JsonElement?)null;
                card.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ => ShowSimpleItemTooltip(card, gid, effEl, qty, 0))),
                    TrickleDown.NoTrickleDown);
                card.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ => HideTooltip())),
                    TrickleDown.NoTrickleDown);

                _myListingsScroll.Add(card);
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SUB-TAB 3: TEAM LOOT BATCH SELL
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureBatchShell()
        {
            if (_bodyHost == null) return;
            if (_batchShell != null && NativeUiHelper.IsChildOf(_batchShell, _bodyHost)) return;
            if (_batchShell != null)
            {
                try { _batchShell.RemoveFromHierarchy(); } catch { }
                _batchShell = null;
            }

            _batchShell = new VisualElement();
            _batchShell.style.flexGrow = new StyleFloat(1f);
            _batchShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _batchShell.style.minHeight = new StyleLength(0f);
            _batchShell.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            _batchShell.style.paddingLeft = _batchShell.style.paddingRight = new StyleLength(12f);
            _batchShell.style.paddingTop = _batchShell.style.paddingBottom = new StyleLength(10f);
            NativeUiHelper.Round(_batchShell, 5f);
            NativeUiHelper.SetBorder(_batchShell, 1f, NativeUiHelper.BorderSubtle);

            var intro = new VisualElement();
            intro.style.flexShrink = new StyleFloat(0f);
            intro.style.marginBottom = new StyleLength(8f);
            intro.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.market.batch_title"), NativeUiHelper.AccentGold, 16f));
            var desc = NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.market.batch_desc"), 13f, false, NativeUiHelper.MutedText);
            desc.style.marginTop = new StyleLength(4f);
            intro.Add(desc);
            _batchShell.Add(intro);

            _batchFilterRow = new VisualElement();
            _batchFilterRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _batchFilterRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _batchFilterRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            _batchFilterRow.style.flexShrink = new StyleFloat(0f);
            _batchFilterRow.style.marginBottom = new StyleLength(8f);
            _batchShell.Add(_batchFilterRow);

            // Clean 3-column KPI Summary Strip at top
            _batchSummaryStrip = new VisualElement();
            _batchSummaryStrip.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _batchSummaryStrip.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _batchSummaryStrip.style.alignItems = new StyleEnum<Align>(Align.Center);
            _batchSummaryStrip.style.flexShrink = new StyleFloat(0f);
            _batchSummaryStrip.style.paddingLeft = _batchSummaryStrip.style.paddingRight = new StyleLength(14f);
            _batchSummaryStrip.style.paddingTop = _batchSummaryStrip.style.paddingBottom = new StyleLength(9f);
            _batchSummaryStrip.style.marginBottom = new StyleLength(8f);
            _batchSummaryStrip.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceBannerBg);
            NativeUiHelper.Round(_batchSummaryStrip, 5f);
            NativeUiHelper.SetBorder(_batchSummaryStrip, 1.5f, NativeUiHelper.AccentEmerald);
            _batchShell.Add(_batchSummaryStrip);

            _batchPreviewScroll = new ScrollView(ScrollViewMode.Vertical);
            _batchPreviewScroll.style.flexGrow = new StyleFloat(1f);
            _batchPreviewScroll.style.minHeight = new StyleLength(0f);
            _batchPreviewScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _batchPreviewScroll.style.paddingLeft = _batchPreviewScroll.style.paddingRight = new StyleLength(8f);
            _batchPreviewScroll.style.paddingTop = _batchPreviewScroll.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_batchPreviewScroll, 4f);
            NativeUiHelper.SetBorder(_batchPreviewScroll, 1f, NativeUiHelper.BorderSubtle);
            _batchShell.Add(_batchPreviewScroll);

            // Compact / Collapsible Ignored & Unpriced Section
            _batchIgnoredSection = new VisualElement();
            _batchIgnoredSection.style.flexShrink = new StyleFloat(0f);
            _batchIgnoredSection.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _batchIgnoredSection.style.marginTop = new StyleLength(8f);
            _batchIgnoredSection.style.paddingLeft = _batchIgnoredSection.style.paddingRight = new StyleLength(10f);
            _batchIgnoredSection.style.paddingTop = _batchIgnoredSection.style.paddingBottom = new StyleLength(6f);
            _batchIgnoredSection.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(_batchIgnoredSection, 4f);
            NativeUiHelper.SetBorder(_batchIgnoredSection, 1f, NativeUiHelper.BorderSubtle);

            _batchIgnoredHeader = new VisualElement();
            _batchIgnoredHeader.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _batchIgnoredHeader.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _batchIgnoredHeader.style.alignItems = new StyleEnum<Align>(Align.Center);
            _batchIgnoredSection.Add(_batchIgnoredHeader);

            _batchIgnoredScroll = new ScrollView(ScrollViewMode.Vertical);
            _batchIgnoredScroll.style.maxHeight = new StyleLength(120f);
            _batchIgnoredScroll.style.marginTop = new StyleLength(6f);
            _batchIgnoredScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _batchIgnoredScroll.style.paddingLeft = _batchIgnoredScroll.style.paddingRight = new StyleLength(8f);
            _batchIgnoredScroll.style.paddingTop = _batchIgnoredScroll.style.paddingBottom = new StyleLength(6f);
            NativeUiHelper.Round(_batchIgnoredScroll, 4f);
            NativeUiHelper.SetBorder(_batchIgnoredScroll, 1f, NativeUiHelper.BorderSubtle);
            _batchIgnoredSection.Add(_batchIgnoredScroll);

            _batchIgnoredSection.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _batchShell.Add(_batchIgnoredSection);

            // Fixed Bottom Footer
            _batchConfirmBtnHost = new VisualElement();
            _batchConfirmBtnHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _batchConfirmBtnHost.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _batchConfirmBtnHost.style.alignItems = new StyleEnum<Align>(Align.Center);
            _batchConfirmBtnHost.style.flexShrink = new StyleFloat(0f);
            _batchConfirmBtnHost.style.marginTop = new StyleLength(8f);
            _batchConfirmBtnHost.style.paddingTop = new StyleLength(8f);
            _batchConfirmBtnHost.style.borderTopWidth = new StyleFloat(1f);
            _batchConfirmBtnHost.style.borderTopColor = new StyleColor(NativeUiHelper.DividerColor);
            _batchShell.Add(_batchConfirmBtnHost);

            _bodyHost.Add(_batchShell);
            RenderBatchFilterRow();
        }

        private void RenderBatchFilterRow()
        {
            if (_batchFilterRow == null) return;
            _batchFilterRow.Clear();

            void AddToggle(string key, bool state, Action onToggle)
            {
                string mark = state ? "[x] " : "[ ] ";
                var btn = NativeUiHelper.MakeSegmentedOption(() =>
                {
                    onToggle();
                    RenderBatchFilterRow();
                    LoadBatchPreview();
                }, mark + LocalizationService.T(key), state, true, 13f);
                btn.style.marginRight = new StyleLength(8f);
                btn.style.marginBottom = new StyleLength(4f);
                _batchFilterRow.Add(btn);
            }

            AddToggle("dofus_qol.market.batch_cat_resources", _batchResources, () => _batchResources = !_batchResources);
            AddToggle("dofus_qol.market.batch_cat_consumables", _batchConsumables, () => _batchConsumables = !_batchConsumables);
            AddToggle("dofus_qol.market.batch_cat_runes", _batchRunes, () => _batchRunes = !_batchRunes);

            var prevBtn = NativeUiHelper.MakeSecondaryButton(LoadBatchPreview, LocalizationService.T("dofus_qol.market.batch_preview_btn"), !_busy, 13f);
            prevBtn.style.marginLeft = new StyleLength(StyleKeyword.Auto);
            prevBtn.style.marginBottom = new StyleLength(4f);
            _batchFilterRow.Add(prevBtn);
        }

        private void RenderBatchPreview()
        {
            if (_batchSummaryStrip == null || _batchPreviewScroll == null || _batchIgnoredSection == null || _batchConfirmBtnHost == null)
                return;

            _batchSummaryStrip.Clear();
            _batchPreviewScroll.contentContainer.Clear();
            _batchPreviewScroll.Clear();
            _batchIgnoredHeader?.Clear();
            if (_batchIgnoredScroll != null)
            {
                _batchIgnoredScroll.contentContainer.Clear();
                _batchIgnoredScroll.Clear();
            }
            _batchConfirmBtnHost.Clear();

            if (!(_batchPreviewData is JsonElement data))
            {
                _batchSummaryStrip.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.loading"), 14f, true, NativeUiHelper.MutedText));
                _batchIgnoredSection.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return;
            }

            int totalLots = Int(data, "totalLots");
            int totalUnits = Int(data, "totalUnits");
            long totalKamas = Long(data, "totalEstimatedKamas");
            long totalTax = Long(data, "totalTax");
            long leaderKamas = Long(data, "leaderKamas");
            int skipLocked = Int(data, "skippedLocked");
            int skipBound = Int(data, "skippedBound");
            int skipNoPrice = Int(data, "skippedNoPrice");
            int skipLimit = Int(data, "skippedLimit");

            void AddMetricCol(string caption, string value, UnityEngine.Color valueColor)
            {
                var col = new VisualElement();
                col.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                col.style.flexGrow = new StyleFloat(1f);
                col.Add(NativeUiHelper.Label(caption, 12f, false, NativeUiHelper.MutedText));
                var valLbl = NativeUiHelper.Label(value, 15f, true, valueColor);
                valLbl.style.marginTop = new StyleLength(2f);
                col.Add(valLbl);
                _batchSummaryStrip.Add(col);
            }

            AddMetricCol(
                LocalizationService.T("dofus_qol.market.batch_kpi_lots"),
                LocalizationService.T("dofus_qol.market.batch_kpi_lots_val", totalLots, LocalizationService.FormatNumber(totalUnits)),
                UnityEngine.Color.white);
            AddMetricCol(
                LocalizationService.T("dofus_qol.market.batch_kpi_tax"),
                LocalizationService.T("dofus_qol.inv.kamas", LocalizationService.FormatNumber(totalTax)),
                leaderKamas >= totalTax ? NativeUiHelper.AccentGold : NativeUiHelper.AccentCrimson);
            AddMetricCol(
                LocalizationService.T("dofus_qol.market.batch_kpi_value"),
                LocalizationService.T("dofus_qol.inv.kamas", LocalizationService.FormatNumber(totalKamas)),
                NativeUiHelper.AccentEmerald);

            var entries = data.TryGetProperty("entries", out var eArr) ? eArr.EnumerateArray().ToList() : new List<JsonElement>();
            var unpriced = data.TryGetProperty("unpricedItems", out var uArr) ? uArr.EnumerateArray().ToList() : new List<JsonElement>();

            if (entries.Count == 0)
            {
                _batchPreviewScroll.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.market.batch_empty_preview"), 14f, false, NativeUiHelper.MutedText));
            }
            else
            {
                foreach (var entry in entries)
                {
                    int gid = Int(entry, "gid");
                    string owner = Str(entry, "characterName");
                    int lotSize = Int(entry, "lotSize");
                    int lotCount = Int(entry, "lotCount");
                    long perLot = Long(entry, "pricePerLot");
                    long subTotal = Long(entry, "totalPrice");
                    long tax = Long(entry, "totalTax");
                    var (name, iconId) = NativeUiHelper.ItemOf(gid);
                    string itemName = string.IsNullOrEmpty(name) ? ("#" + gid) : name;

                    var row = new VisualElement();
                    row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                    row.style.alignItems = new StyleEnum<Align>(Align.Center);
                    row.style.paddingLeft = row.style.paddingRight = new StyleLength(10f);
                    row.style.paddingTop = row.style.paddingBottom = new StyleLength(6f);
                    row.style.marginBottom = new StyleLength(5f);
                    row.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
                    NativeUiHelper.Round(row, 4f);
                    NativeUiHelper.SetBorder(row, 1f, NativeUiHelper.BorderSubtle);

                    var tile = NativeUiHelper.IconTile(iconId, 34f);
                    tile.style.marginRight = new StyleLength(10f);
                    row.Add(tile);

                    var lbl = NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.market.batch_row_format",
                        $"{owner} · {itemName}",
                        lotCount,
                        lotSize,
                        LocalizationService.FormatNumber(perLot),
                        LocalizationService.FormatNumber(subTotal),
                        LocalizationService.FormatNumber(tax)), 14f, false);
                    lbl.style.flexGrow = new StyleFloat(1f);
                    row.Add(lbl);

                    _batchPreviewScroll.Add(row);
                }
            }

            // Compact / Collapsible Ignored Block
            int totalIgnored = skipLocked + skipBound + skipNoPrice + skipLimit;
            if (totalIgnored == 0 && unpriced.Count == 0)
            {
                _batchIgnoredSection.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            }
            else
            {
                _batchIgnoredSection.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                if (_batchIgnoredHeader != null)
                {
                    var skipLbl = NativeUiHelper.MakeMultilineLabel(
                        LocalizationService.T("dofus_qol.market.batch_skipped_summary", skipLocked, skipBound, skipNoPrice, skipLimit),
                        13f, false, NativeUiHelper.MutedText);
                    skipLbl.style.flexGrow = new StyleFloat(1f);
                    skipLbl.style.marginRight = new StyleLength(8f);
                    _batchIgnoredHeader.Add(skipLbl);

                    if (unpriced.Count > 0)
                    {
                        var toggleIgnoredBtn = NativeUiHelper.MakeSecondaryButton(() =>
                        {
                            _batchIgnoredExpanded = !_batchIgnoredExpanded;
                            RenderBatchPreview();
                        }, LocalizationService.T(_batchIgnoredExpanded
                            ? "dofus_qol.market.batch_ignored_toggle_hide"
                            : "dofus_qol.market.batch_ignored_toggle_show", unpriced.Count), true, 12f);
                        toggleIgnoredBtn.style.paddingLeft = toggleIgnoredBtn.style.paddingRight = new StyleLength(8f);
                        toggleIgnoredBtn.style.paddingTop = toggleIgnoredBtn.style.paddingBottom = new StyleLength(3f);
                        _batchIgnoredHeader.Add(toggleIgnoredBtn);
                    }
                }

                if (_batchIgnoredScroll != null)
                {
                    if (_batchIgnoredExpanded && unpriced.Count > 0)
                    {
                        _batchIgnoredScroll.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                        foreach (var u in unpriced)
                        {
                            int gid = Int(u, "gid");
                            string owner = Str(u, "characterName");
                            int qty = Int(u, "quantity");
                            var (name, _) = NativeUiHelper.ItemOf(gid);
                            string itemName = string.IsNullOrEmpty(name) ? ("#" + gid) : name;
                            var uLbl = NativeUiHelper.Label($"• {owner} · {itemName} ×{LocalizationService.FormatNumber(qty)}", 13f, false, NativeUiHelper.MutedText);
                            uLbl.style.marginBottom = new StyleLength(3f);
                            _batchIgnoredScroll.Add(uLbl);
                        }
                    }
                    else
                    {
                        _batchIgnoredScroll.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                    }
                }
            }

            // Fixed Bottom Footer
            bool insufficientTax = totalLots > 0 && leaderKamas < totalTax;
            var leftFooter = NativeUiHelper.MakeMultilineLabel(
                insufficientTax ? LocalizationService.T("dofus_qol.market.batch_insufficient_tax_hint") : "",
                13f, insufficientTax, NativeUiHelper.AccentCrimson);
            leftFooter.style.flexGrow = new StyleFloat(1f);
            leftFooter.style.marginRight = new StyleLength(10f);
            _batchConfirmBtnHost.Add(leftFooter);

            bool canConfirm = !_busy && totalLots > 0 && leaderKamas >= totalTax;
            var confirmBtn = NativeUiHelper.MakePrimaryButton(
                ExecuteBatchLootSell,
                LocalizationService.T("dofus_qol.market.batch_confirm_btn_count", totalLots),
                canConfirm,
                15f,
                goldAccent: false);
            _batchConfirmBtnHost.Add(confirmBtn);
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SERVER REQUESTS
        // ─────────────────────────────────────────────────────────────────────────────

        private List<int> BuildActiveTypeFilterIds()
        {
            if (_selectedHouseFilter <= 0 || _selectedTypeMode == "all")
                return null;

            if (_selectedTypeMode == "type" && _selectedTypeId > 0)
                return new List<int> { _selectedTypeId };

            if (_selectedTypeMode == "weapons"
                && _houseAvailableTypes.TryGetValue(_selectedHouseFilter, out var opts))
            {
                var ids = opts.Where(o => o.IsWeapon).Select(o => o.TypeId).ToList();
                if (ids.Count > 0) return ids;
            }

            return null;
        }

        private void LoadCatalog(bool selectFirstOrKeep)
        {
            int reqSeq = ++_catalogRequestSeq;
            _busy = true;
            int houseId = _selectedHouseFilter;
            var typeIds = BuildActiveTypeFilterIds();
            Dictionary<string, object> payload = null;
            if (houseId > 0 || (typeIds != null && typeIds.Count > 0))
            {
                payload = new Dictionary<string, object> { ["houseId"] = houseId };
                if (typeIds != null && typeIds.Count > 0)
                    payload["typeIds"] = typeIds;
            }

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/catalog", payload);
                _api.EnqueueUnity(() =>
                {
                    if (reqSeq == _catalogRequestSeq)
                        _busy = false;
                    if (_root == null || reqSeq != _catalogRequestSeq) return;
                    _lastHttpCode = code;
                    if (code == 200 && body is JsonElement b)
                    {
                        ApplyCatalogSnapshot(b, updateCatalogItems: true);
                        RenderBuyHouseBar();
                        RenderTypeDropdownTrigger();
                        RenderBuyerStrip();
                        RenderSellerAndWithdrawStrips();
                        RenderCatalogList();

                        if (selectFirstOrKeep && _selectedCatalogItem != null)
                        {
                            var match = _catalogItems.FirstOrDefault(c =>
                                c.HouseId == _selectedCatalogItem.HouseId && c.Gid == _selectedCatalogItem.Gid);
                            if (match != null)
                            {
                                _selectedCatalogItem = match;
                                LoadItemOffers(match.HouseId, match.Gid);
                                return;
                            }
                            _selectedCatalogItem = null;
                            _selectedOffersData = null;
                        }
                        RenderOffersPane();
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }
                });
            });
        }

        private void ApplyCatalogSnapshot(JsonElement b, bool updateCatalogItems = true)
        {
            if (b.TryGetProperty("flags", out var fEl))
                _flags.UpdateFromJson(fEl);

            _dynamicEconomyActive = Bool(b, "dynamicEconomyActive");
            _bankKamas = Long(b, "bankKamas");
            _leaderKamas = Long(b, "leaderKamas");

            _members.Clear();
            if (b.TryGetProperty("members", out var mArr) && mArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in mArr.EnumerateArray())
                {
                    _members.Add(new TeamInfo
                    {
                        CharacterId = Long(m, "characterId"),
                        Name = Str(m, "name"),
                        Level = Int(m, "level"),
                        IsMaster = Bool(m, "isMaster"),
                        InFight = Bool(m, "inFight"),
                        Kamas = Long(m, "kamas"),
                        PodsCarried = Long(m, "podsCarried"),
                        PodsCapacity = Long(m, "podsCapacity")
                    });
                }
            }

            if (_members.Count > 0)
            {
                if (!_members.Any(m => m.CharacterId == _buyerCharId))
                    _buyerCharId = _members[0].CharacterId;
                if (!_members.Any(m => m.CharacterId == _sellerCharId))
                    _sellerCharId = _members[0].CharacterId;
                if (!_members.Any(m => m.CharacterId == _withdrawCharId))
                    _withdrawCharId = _members[0].CharacterId;
            }

            _houseTaxes.Clear();
            _houseSlots.Clear();
            _houseAvailableTypes.Clear();
            if (b.TryGetProperty("houses", out var hArr) && hArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var h in hArr.EnumerateArray())
                {
                    int hid = Int(h, "id");
                    float tax = h.TryGetProperty("taxPercentage", out var tp) && tp.TryGetDouble(out double td) ? (float)td : 2f;
                    _houseTaxes[hid] = tax;
                    _houseSlots[hid] = (Int(h, "myListingCount"), Int(h, "maxListings"));

                    var availList = new List<TypeOption>();
                    if (h.TryGetProperty("availableTypes", out var atArr) && atArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var at in atArr.EnumerateArray())
                        {
                            int tid = Int(at, "typeId");
                            if (tid <= 0) continue;
                            availList.Add(new TypeOption
                            {
                                TypeId = tid,
                                Count = Int(at, "count"),
                                IsWeapon = Bool(at, "isWeapon"),
                                Name = NativeUiHelper.GetItemTypeName(tid)
                            });
                        }
                    }
                    _houseAvailableTypes[hid] = availList;
                }
            }

            if (updateCatalogItems)
            {
                _catalogItems.Clear();
                if (b.TryGetProperty("items", out var iArr) && iArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in iArr.EnumerateArray())
                    {
                        int hid = Int(it, "houseId");
                        int gid = Int(it, "gid");
                        int typeId = Int(it, "typeId");
                        string typeName = NativeUiHelper.GetItemTypeName(typeId, gid);
                        var (name, iconId) = NativeUiHelper.ItemOf(gid);

                        if (typeId > 0 && !string.IsNullOrEmpty(typeName)
                            && _houseAvailableTypes.TryGetValue(hid, out var availOpts))
                        {
                            var opt = availOpts.FirstOrDefault(o => o.TypeId == typeId && string.IsNullOrEmpty(o.Name));
                            if (opt != null) opt.Name = typeName;
                        }

                        _catalogItems.Add(new CatalogEntry
                        {
                            HouseId = hid,
                            Gid = gid,
                            TypeId = typeId,
                            IsWeapon = Bool(it, "isWeapon"),
                            TypeName = typeName,
                            Name = string.IsNullOrEmpty(name) ? ("#" + gid) : name,
                            IconId = iconId,
                            Level = Int(it, "level"),
                            MinPrice = Long(it, "minPrice"),
                            AvgPrice = Long(it, "avgPrice"),
                            LotCount = Int(it, "lotCount"),
                            MinLot = Int(it, "minLot")
                        });
                    }
                }
            }

            RefreshHeaderStatus();
        }

        private void LoadItemOffers(int houseId, int gid)
        {
            _selectedOffersData = null;
            RenderOffersPane();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/offers", new Dictionary<string, object>
                {
                    ["houseId"] = houseId,
                    ["gid"] = gid
                });
                _api.EnqueueUnity(() =>
                {
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _selectedOffersData = b.Clone();
                        RenderOffersPane();
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }
                });
            });
        }

        private void ExecuteBuy(int houseId, int offerId, int lot, long expectedPrice)
        {
            if (_busy || _buyerCharId <= 0) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/buy", new Dictionary<string, object>
                {
                    ["buyerCharacterId"] = _buyerCharId,
                    ["houseId"] = houseId,
                    ["offerId"] = offerId,
                    ["lot"] = lot,
                    ["price"] = expectedPrice
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    else
                        SetFeedback(LocalizationService.T("dofus_qol.server_error", code), code != 200);

                    LoadCatalog(selectFirstOrKeep: true);
                });
            });
        }

        private void LoadSellAndListings()
        {
            if (_busy) return;
            _busy = true;
            Task.Run(async () =>
            {
                var catTask = _api.PostAsync("market/catalog");
                var sellTask = _api.PostAsync("market/sellable", new Dictionary<string, object> { ["characterId"] = _sellerCharId });
                var listTask = _api.PostAsync("market/my-listings");
                await Task.WhenAll(catTask, sellTask, listTask);

                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (catTask.Result.Code == 200 && catTask.Result.Body is JsonElement cat)
                        ApplyCatalogSnapshot(cat, updateCatalogItems: false);
                    if (sellTask.Result.Code == 200 && sellTask.Result.Body is JsonElement sb)
                        _sellableData = sb.Clone();
                    if (listTask.Result.Code == 200 && listTask.Result.Body is JsonElement lb)
                        _myListingsData = lb.Clone();

                    RenderSellerAndWithdrawStrips();
                    RenderSellableList();
                    RenderMyListingsList();
                });
            });
        }

        private void LoadSellableOnly()
        {
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/sellable", new Dictionary<string, object>
                {
                    ["characterId"] = _sellerCharId
                });
                _api.EnqueueUnity(() =>
                {
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement sb)
                    {
                        _sellableData = sb.Clone();
                        RenderSellableList();
                    }
                });
            });
        }

        private void PublishSelectedSellItem()
        {
            if (_busy || !(_selectedSellItem is JsonElement item))
            {
                SetFeedback(LocalizationService.T("dofus_qol.error.invalid_request"), true);
                return;
            }

            string raw = !string.IsNullOrWhiteSpace(_sellPriceInput?.text) ? _sellPriceInput.text : _sellPriceText;
            if (!MultiHeroInventoryView.TryParseKamasAmount(raw, out long price) || price <= 0)
            {
                SetFeedback(LocalizationService.T("dofus_qol.error.invalid_request"), true);
                return;
            }

            long uid = Long(item, "uid");
            int lot = _selectedSellLot > 0 ? _selectedSellLot : 1;
            _busy = true;
            UpdateSellTaxPreview();
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/sell", new Dictionary<string, object>
                {
                    ["characterId"] = _sellerCharId,
                    ["objectUid"] = uid,
                    ["lot"] = lot,
                    ["price"] = price
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadSellAndListings();
                });
            });
        }

        private void PublishSelectedSellStackAll()
        {
            if (_busy || !(_selectedSellItem is JsonElement item))
            {
                SetFeedback(LocalizationService.T("dofus_qol.error.invalid_request"), true);
                return;
            }

            string raw = !string.IsNullOrWhiteSpace(_sellPriceInput?.text) ? _sellPriceInput.text : _sellPriceText;
            long manualPrice = MultiHeroInventoryView.TryParseKamasAmount(raw, out long parsed) && parsed > 0 ? parsed : 0L;

            long uid = Long(item, "uid");
            int selectedLot = _selectedSellLot > 0 ? _selectedSellLot : 1;
            _busy = true;
            UpdateSellTaxPreview();
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/sell-all", new Dictionary<string, object>
                {
                    ["characterId"] = _sellerCharId,
                    ["objectUid"] = uid,
                    ["selectedLot"] = selectedLot,
                    ["price"] = manualPrice
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadSellAndListings();
                });
            });
        }

        private void ModifyListingPrice(int listingId, long newPrice)
        {
            if (_busy) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/modify-price", new Dictionary<string, object>
                {
                    ["listingId"] = listingId,
                    ["newPrice"] = newPrice
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadSellAndListings();
                });
            });
        }

        private void WithdrawListing(int listingId)
        {
            if (_busy) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/withdraw", new Dictionary<string, object>
                {
                    ["listingId"] = listingId,
                    ["targetCharacterId"] = _withdrawCharId
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadSellAndListings();
                });
            });
        }

        private void LoadBatchPreview()
        {
            if (_busy || !_flags.TeamLootBatchSell) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/batch-loot/preview", new Dictionary<string, object>
                {
                    ["includeResources"] = _batchResources,
                    ["includeConsumables"] = _batchConsumables,
                    ["includeRunes"] = _batchRunes
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _batchPreviewData = b.Clone();
                        _dynamicEconomyActive = Bool(b, "dynamicEconomyActive");
                        _leaderKamas = Long(b, "leaderKamas");
                        RefreshHeaderStatus();
                        RenderBatchPreview();
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }
                });
            });
        }

        private void ExecuteBatchLootSell()
        {
            if (_busy || !_flags.TeamLootBatchSell) return;
            _busy = true;
            RenderBatchPreview();
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("market/batch-loot/execute", new Dictionary<string, object>
                {
                    ["includeResources"] = _batchResources,
                    ["includeConsumables"] = _batchConsumables,
                    ["includeRunes"] = _batchRunes
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadBatchPreview();
                });
            });
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // HELPERS & TOOLTIP
        // ─────────────────────────────────────────────────────────────────────────────

        private static int PickDefaultLot(JsonElement item)
        {
            int qty = Int(item, "quantity");
            if (item.TryGetProperty("lots", out var lEl))
            {
                int first = 1;
                foreach (var l in lEl.EnumerateArray())
                {
                    int val = l.GetInt32();
                    if (first == 1) first = val;
                    if (qty >= val) return val;
                }
                return first;
            }
            return 1;
        }

        private long GetSuggestedSellPrice()
        {
            if (!(_selectedSellItem is JsonElement item)) return 0;
            var lots = item.TryGetProperty("lots", out var lEl)
                ? lEl.EnumerateArray().Select(x => x.GetInt32()).ToList()
                : new List<int>();
            var suggested = item.TryGetProperty("suggestedPrices", out var sEl)
                ? sEl.EnumerateArray().Select(x => x.GetInt64()).ToList()
                : new List<long>();

            int idx = lots.IndexOf(_selectedSellLot);
            return idx >= 0 && idx < suggested.Count ? suggested[idx] : 0;
        }

        private void ShowSimpleItemTooltip(VisualElement anchor, int gid, JsonElement? effects, int quantity, int unitWeight)
        {
            if (_typeDropdownOpen) return;
            try
            {
                var root = NativeUiHelper.FindRootLayer();
                if (root == null) return;

                var details = NativeUiHelper.GetItemDetails(gid, effects);
                if (_tooltipBox == null || _tooltipBox.panel == null)
                {
                    _tooltipBox = new VisualElement();
                    _tooltipBox.pickingMode = PickingMode.Ignore;
                    _tooltipBox.style.position = new StyleEnum<Position>(Position.Absolute);
                    _tooltipBox.style.width = new StyleLength(StyleKeyword.Auto);
                    _tooltipBox.style.height = new StyleLength(StyleKeyword.Auto);
                    _tooltipBox.style.minWidth = new StyleLength(300f);
                    _tooltipBox.style.maxWidth = new StyleLength(460f);
                    _tooltipBox.style.minHeight = new StyleLength(StyleKeyword.Auto);
                    _tooltipBox.style.maxHeight = new StyleLength(StyleKeyword.None);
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
                    _tooltipDesc.style.marginBottom = new StyleLength(2f);
                    _tooltipBox.Add(_tooltipDesc);

                    _tooltipFooterBox = new VisualElement();
                    _tooltipFooterBox.pickingMode = PickingMode.Ignore;
                    _tooltipFooterBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
                    _tooltipFooterBox.style.flexShrink = new StyleFloat(0f);
                    _tooltipFooterBox.style.marginTop = new StyleLength(8f);
                    _tooltipFooterBox.style.paddingTop = new StyleLength(8f);
                    _tooltipFooterBox.style.paddingBottom = new StyleLength(2f);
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

                _tooltipTitle.text = quantity > 1
                    ? $"{details.Name} ×{LocalizationService.FormatNumber(quantity)}"
                    : details.Name;

                string typeText = string.IsNullOrEmpty(details.TypeName) ? "-" : details.TypeName;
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
            label.style.paddingTop = new StyleLength(1f);
            label.style.paddingBottom = new StyleLength(2f);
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
