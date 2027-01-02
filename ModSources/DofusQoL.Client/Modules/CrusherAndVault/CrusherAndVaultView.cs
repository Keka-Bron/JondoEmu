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

namespace DofusQoL.Client.Modules.CrusherAndVault
{
    internal sealed class CrusherAndVaultView : IQoLModuleView
    {
        private sealed class TeamInfo
        {
            public long CharacterId { get; init; }
            public string Name { get; init; }
            public int Level { get; init; }
            public bool IsMaster { get; init; }
            public bool InFight { get; init; }
            public long PodsCarried { get; init; }
            public long PodsCapacity { get; init; }
        }

        private sealed class CrushableItem
        {
            public long CharacterId { get; init; }
            public string CharacterName { get; init; }
            public long Uid { get; init; }
            public int Gid { get; init; }
            public string Name { get; init; }
            public int IconId { get; init; }
            public int Quantity { get; init; }
            public int Level { get; init; }
            public int UnitWeight { get; init; }
            public double CoefficientPercent { get; init; }
            public List<(int EffectId, int BaseRuneGid)> FocusEffects { get; } = new List<(int, int)>();
            public JsonElement? Effects { get; init; }
        }

        private sealed class VaultRuneEntry
        {
            public int Gid { get; init; }
            public string Name { get; init; }
            public int IconId { get; init; }
            public long Quantity { get; init; }
            public bool IsTranscendence { get; init; }
            public int UnitWeight { get; init; }
            public long AvgPrice { get; init; }
            public List<long> LowestPrices { get; init; } = new List<long>();
            public List<long> SuggestedPrices { get; init; } = new List<long>();
            public bool CanFuse { get; init; }
            public int FuseTargetGid { get; init; }
            public int FuseRequiredQty { get; init; }
            public long MaxFusions { get; init; }
        }

        private sealed class BagRuneEntry
        {
            public long CharacterId { get; init; }
            public string CharacterName { get; init; }
            public long Uid { get; init; }
            public int Gid { get; init; }
            public string Name { get; init; }
            public int IconId { get; init; }
            public int Quantity { get; init; }
            public bool IsTranscendence { get; init; }
            public int UnitWeight { get; init; }
        }

        private readonly QoLApiClient _api;
        private readonly FeatureFlagsState _flags;

        private VisualElement _root;
        private VisualElement _subTabsHost;
        private DofusLabel _summaryBadge;
        private VisualElement _bodyHost;
        private DofusLabel _statusLabel;

        private string _activeSubTab = "crush";
        private bool _busy;
        private int _lastHttpCode = -1;
        private string _feedbackText = "";
        private bool _feedbackIsError;

        // Shared team state
        private readonly List<TeamInfo> _members = new List<TeamInfo>();

        // Sub-tab 1: Crusher state
        private readonly List<CrushableItem> _crushItems = new List<CrushableItem>();
        private readonly HashSet<(long CharId, long Uid)> _selectedCrush = new HashSet<(long, long)>();
        private long _crushHeroFilter; // 0 = All
        private string _crushSearchText = "";
        private int _focusEffectId; // 0 = No focus
        private bool _crushToVault = true;
        private long _bagReceiverCharId;
        private JsonElement? _previewData;
        private JsonElement? _lastCrushResult;

        private VisualElement _crushShell;
        private VisualElement _crushHeroBar;
        private DofusTextField _crushSearchInput;
        private VisualElement _crushActionRow;
        private ScrollView _crushItemsScroll;
        private VisualElement _focusStrip;
        private VisualElement _destRow;
        private VisualElement _receiverStrip;
        private DofusLabel _previewSummaryLabel;
        private ScrollView _previewRunesScroll;
        private VisualElement _lastResultBox;
        private VisualElement _crushConfirmHost;

        // Sub-tab 2: Vault state
        private readonly List<VaultRuneEntry> _vaultRunes = new List<VaultRuneEntry>();
        private readonly List<BagRuneEntry> _bagRunes = new List<BagRuneEntry>();
        private readonly HashSet<int> _selectedFuseGids = new HashSet<int>();
        private string _vaultSearchText = "";
        private string _vaultFilter = "all"; // all | common | trans | fusable
        private int _selectedVaultRuneGid;
        private long _withdrawCharId;
        private bool _vaultMarketEnabled;
        private long _leaderKamas;
        private long _bankKamas;
        private float _runeHouseTax = 2f;
        private int _runeHouseMyListings;
        private int _runeHouseMaxListings;
        private List<int> _runeHouseLots = new List<int> { 1, 10, 100 };
        private int _selectedSellLot = 1;
        private string _sellPriceText = "";

        private VisualElement _vaultShell;
        private VisualElement _vaultTopActions;
        private VisualElement _vaultDepositAllHost;
        private DofusTextField _vaultSearchInput;
        private VisualElement _vaultFilterRow;
        private VisualElement _vaultBatchFuseBar;
        private ScrollView _vaultRunesScroll;
        private VisualElement _vaultSelectedHeader;
        private VisualElement _vaultWithdrawBox;
        private VisualElement _vaultFusionBox;
        private VisualElement _vaultSellBox;
        private VisualElement _vaultSellInfoBox;
        private DofusTextField _sellPriceInput;
        private DofusLabel _sellTaxLabel;
        private VisualElement _bagRunesSection;
        private VisualElement _bagRunesHeaderRow;
        private ScrollView _bagRunesScroll;

        private long _selectedWithdrawQty = 10;
        private long _selectedFuseCount;
        private bool _bagRunesExpanded = true;

        // Tooltip overlay
        private VisualElement _tooltipBox;
        private DofusLabel _tooltipTitle;
        private DofusLabel _tooltipSubtitle;
        private VisualElement _tooltipEffectsBox;
        private DofusLabel _tooltipDesc;
        private VisualElement _tooltipFooterBox;
        private DofusLabel _tooltipFooter;
        private UnityEngine.Rect _tooltipAnchorRect;

        public string Id => "crusher_and_vault";
        public string TitleKey => "dofus_qol.tab.crusher";

        public CrusherAndVaultView(QoLApiClient api, FeatureFlagsState flags)
        {
            _api = api;
            _flags = flags;
        }

        public bool IsEnabled(FeatureFlagsState flags) => flags.Enabled && (flags.ItemCrusher || flags.RuneVault);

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

            var refreshBtn = NativeUiHelper.MakeSecondaryButton(
                RefreshActiveSubTab,
                LocalizationService.T("dofus_qol.crusher.refresh_btn"),
                true,
                13f);
            rightInfo.Add(refreshBtn);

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
            footer.style.minHeight = new StyleLength(28f);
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
            try { _crushShell?.RemoveFromHierarchy(); } catch { }
            try { _vaultShell?.RemoveFromHierarchy(); } catch { }
            try { _bodyHost?.Clear(); } catch { }
            _root = null;
            _subTabsHost = null;
            _summaryBadge = null;
            _bodyHost = null;
            _statusLabel = null;
            _crushShell = null;
            _crushHeroBar = null;
            _crushSearchInput = null;
            _crushActionRow = null;
            _crushItemsScroll = null;
            _focusStrip = null;
            _destRow = null;
            _receiverStrip = null;
            _previewSummaryLabel = null;
            _previewRunesScroll = null;
            _lastResultBox = null;
            _crushConfirmHost = null;
            _vaultShell = null;
            _vaultTopActions = null;
            _vaultDepositAllHost = null;
            _vaultSearchInput = null;
            _vaultFilterRow = null;
            _vaultBatchFuseBar = null;
            _vaultRunesScroll = null;
            _vaultSelectedHeader = null;
            _vaultWithdrawBox = null;
            _vaultFusionBox = null;
            _vaultSellBox = null;
            _vaultSellInfoBox = null;
            _sellPriceInput = null;
            _sellTaxLabel = null;
            _bagRunesSection = null;
            _bagRunesHeaderRow = null;
            _bagRunesScroll = null;
        }

        private void ClampActiveSubTab()
        {
            if (_activeSubTab == "crush" && !_flags.ItemCrusher && _flags.RuneVault)
                _activeSubTab = "vault";
            else if (_activeSubTab == "vault" && !_flags.RuneVault && _flags.ItemCrusher)
                _activeSubTab = "crush";
        }

        private void RenderSubTabs()
        {
            if (_subTabsHost == null) return;
            _subTabsHost.Clear();

            var tabs = new List<(string Id, string Key)>();
            if (_flags.ItemCrusher)
                tabs.Add(("crush", "dofus_qol.crusher.sub.crush"));
            if (_flags.RuneVault)
                tabs.Add(("vault", "dofus_qol.crusher.sub.vault"));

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
            if (subTab == "crush" && !_flags.ItemCrusher) return;
            if (subTab == "vault" && !_flags.RuneVault) return;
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
            if (_activeSubTab == "crush" && _flags.ItemCrusher)
                LoadCrusherState();
            else if (_activeSubTab == "vault" && _flags.RuneVault)
                LoadVaultState();
        }

        private void ShowActiveSubTabShell()
        {
            if (_bodyHost == null) return;

            if (_flags.ItemCrusher)
                EnsureCrushShell();
            else if (_crushShell != null)
            {
                try { _crushShell.RemoveFromHierarchy(); } catch { }
                _crushShell = null;
            }

            if (_flags.RuneVault)
                EnsureVaultShell();
            else if (_vaultShell != null)
            {
                try { _vaultShell.RemoveFromHierarchy(); } catch { }
                _vaultShell = null;
            }

            PruneBodyHostExcept(_bodyHost, _crushShell, _vaultShell);

            if (_crushShell != null)
                _crushShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "crush" && _flags.ItemCrusher ? DisplayStyle.Flex : DisplayStyle.None);
            if (_vaultShell != null)
                _vaultShell.style.display = new StyleEnum<DisplayStyle>(_activeSubTab == "vault" && _flags.RuneVault ? DisplayStyle.Flex : DisplayStyle.None);
        }

        private static void PruneBodyHostExcept(VisualElement host, VisualElement first, VisualElement second)
        {
            if (host == null) return;
            try
            {
                for (int i = host.childCount - 1; i >= 0; i--)
                {
                    var child = host.ElementAt(i);
                    if (child == null) continue;
                    if (NativeUiHelper.IsSameElement(child, first) || NativeUiHelper.IsSameElement(child, second))
                        continue;
                    host.RemoveAt(i);
                }
            }
            catch { }
        }

        private void RenderCachedState()
        {
            if (_activeSubTab == "crush" && _flags.ItemCrusher)
            {
                RenderCrushHeroBar();
                RenderCrushActionRow();
                RenderCrushItemsList();
                RenderFocusAndDestination();
                RenderPreviewPane();
            }
            else if (_activeSubTab == "vault" && _flags.RuneVault)
            {
                RenderVaultTopActions();
                RenderVaultFilterRow();
                RenderVaultBatchFuseBar();
                RenderVaultRunesList();
                RenderVaultActionPane();
                RenderBagRunesList();
            }
        }

        private void RefreshHeaderStatus()
        {
            if (_summaryBadge != null)
            {
                if (_activeSubTab == "crush")
                {
                    _summaryBadge.text = LocalizationService.T("dofus_qol.crusher.header_summary", _crushItems.Count);
                }
                else
                {
                    long totalUnits = _vaultRunes.Sum(r => r.Quantity);
                    long totalValue = _vaultRunes.Sum(r => r.AvgPrice > 0 ? r.AvgPrice * r.Quantity : 0L);
                    _summaryBadge.text = LocalizationService.T("dofus_qol.vault.header_summary",
                        LocalizationService.FormatNumber(totalUnits),
                        LocalizationService.FormatNumber(totalValue));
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
        // SUB-TAB 1: ITEM CRUSHER
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureCrushShell()
        {
            if (_bodyHost == null) return;
            if (_crushShell != null && NativeUiHelper.IsChildOf(_crushShell, _bodyHost)) return;
            if (_crushShell != null)
            {
                try { _crushShell.RemoveFromHierarchy(); } catch { }
                _crushShell = null;
            }

            _crushShell = new VisualElement();
            _crushShell.style.flexGrow = new StyleFloat(1f);
            _crushShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _crushShell.style.minHeight = new StyleLength(0f);

            // Left column: Team gear filter + crushable list
            var left = new VisualElement();
            left.style.flexGrow = new StyleFloat(1.05f);
            left.style.flexBasis = new StyleLength(0f);
            left.style.minHeight = new StyleLength(0f);
            left.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            left.style.paddingLeft = left.style.paddingRight = new StyleLength(10f);
            left.style.paddingTop = left.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(left, 5f);
            NativeUiHelper.SetBorder(left, 1f, NativeUiHelper.BorderSubtle);

            _crushHeroBar = new VisualElement();
            _crushHeroBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _crushHeroBar.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _crushHeroBar.style.flexShrink = new StyleFloat(0f);
            _crushHeroBar.style.marginBottom = new StyleLength(6f);
            left.Add(_crushHeroBar);

            var searchRow = new VisualElement();
            searchRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            searchRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            searchRow.style.flexShrink = new StyleFloat(0f);
            searchRow.style.marginBottom = new StyleLength(6f);

            _crushSearchInput = new DofusTextField();
            _crushSearchInput.maxLength = 48;
            _crushSearchInput.placeholder = LocalizationService.T("dofus_qol.crusher.search_placeholder");
            _crushSearchInput.text = _crushSearchText;
            _crushSearchInput.style.flexGrow = new StyleFloat(1f);
            _crushSearchInput.style.marginRight = new StyleLength(8f);
            NativeUiHelper.StyleTextField(_crushSearchInput, 15f, 36f);
            _crushSearchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _crushSearchText = e.newValue ?? "";
                    RenderCrushItemsList();
                })));
            searchRow.Add(_crushSearchInput);

            _crushActionRow = new VisualElement();
            _crushActionRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _crushActionRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            _crushActionRow.style.flexShrink = new StyleFloat(0f);
            searchRow.Add(_crushActionRow);

            left.Add(searchRow);

            _crushItemsScroll = new ScrollView(ScrollViewMode.Vertical);
            _crushItemsScroll.style.flexGrow = new StyleFloat(1f);
            _crushItemsScroll.style.minHeight = new StyleLength(0f);
            _crushItemsScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _crushItemsScroll.style.paddingLeft = _crushItemsScroll.style.paddingRight = new StyleLength(6f);
            _crushItemsScroll.style.paddingTop = _crushItemsScroll.style.paddingBottom = new StyleLength(6f);
            NativeUiHelper.Round(_crushItemsScroll, 4f);
            NativeUiHelper.SetBorder(_crushItemsScroll, 1f, NativeUiHelper.BorderSubtle);
            left.Add(_crushItemsScroll);

            _crushShell.Add(left);

            var sep = new VisualElement();
            sep.style.width = new StyleLength(10f);
            sep.style.flexShrink = new StyleFloat(0f);
            _crushShell.Add(sep);

            // Right column: Guided 3-step Crusher flow
            var right = new VisualElement();
            right.style.flexGrow = new StyleFloat(0.95f);
            right.style.flexBasis = new StyleLength(0f);
            right.style.minHeight = new StyleLength(0f);
            right.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            right.style.paddingLeft = right.style.paddingRight = new StyleLength(10f);
            right.style.paddingTop = right.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(right, 5f);
            NativeUiHelper.SetBorder(right, 1f, NativeUiHelper.BorderSubtle);

            // Step 1: Focus (optional)
            var focusCard = new VisualElement();
            focusCard.style.flexShrink = new StyleFloat(0f);
            focusCard.style.paddingLeft = focusCard.style.paddingRight = new StyleLength(10f);
            focusCard.style.paddingTop = focusCard.style.paddingBottom = new StyleLength(8f);
            focusCard.style.marginBottom = new StyleLength(8f);
            focusCard.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(focusCard, 4f);
            NativeUiHelper.SetBorder(focusCard, 1f, NativeUiHelper.BorderSubtle);

            var focusHdrRow = new VisualElement();
            focusHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            focusHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            focusHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            focusHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.crusher.step1_focus"), NativeUiHelper.AccentGold, 14f));

            var focusInfoBadge = NativeUiHelper.MakeInfoBadge("(?)");
            focusInfoBadge.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                new Action<PointerEnterEvent>(_ => ShowInfoTooltip(
                    focusInfoBadge,
                    LocalizationService.T("dofus_qol.crusher.tooltip_focus_title"),
                    LocalizationService.T("dofus_qol.crusher.tooltip_focus_body")))), TrickleDown.NoTrickleDown);
            focusInfoBadge.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                new Action<PointerLeaveEvent>(_ => HideTooltip())), TrickleDown.NoTrickleDown);
            focusHdrRow.Add(focusInfoBadge);
            focusCard.Add(focusHdrRow);

            _focusStrip = new VisualElement();
            _focusStrip.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _focusStrip.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _focusStrip.style.marginTop = new StyleLength(6f);
            focusCard.Add(_focusStrip);
            right.Add(focusCard);

            // Step 2: Destination
            var destCard = new VisualElement();
            destCard.style.flexShrink = new StyleFloat(0f);
            destCard.style.paddingLeft = destCard.style.paddingRight = new StyleLength(10f);
            destCard.style.paddingTop = destCard.style.paddingBottom = new StyleLength(8f);
            destCard.style.marginBottom = new StyleLength(8f);
            destCard.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(destCard, 4f);
            NativeUiHelper.SetBorder(destCard, 1f, NativeUiHelper.BorderSubtle);

            destCard.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.crusher.step2_dest"), NativeUiHelper.AccentGold, 14f));
            _destRow = new VisualElement();
            _destRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _destRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _destRow.style.marginTop = new StyleLength(6f);
            destCard.Add(_destRow);

            _receiverStrip = new VisualElement();
            _receiverStrip.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _receiverStrip.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _receiverStrip.style.alignItems = new StyleEnum<Align>(Align.Center);
            _receiverStrip.style.marginTop = new StyleLength(5f);
            destCard.Add(_receiverStrip);
            right.Add(destCard);

            // Step 3: Live Preview & Results
            var previewCard = new VisualElement();
            previewCard.style.flexGrow = new StyleFloat(1f);
            previewCard.style.minHeight = new StyleLength(0f);
            previewCard.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            previewCard.style.paddingLeft = previewCard.style.paddingRight = new StyleLength(10f);
            previewCard.style.paddingTop = previewCard.style.paddingBottom = new StyleLength(8f);
            previewCard.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(previewCard, 4f);
            NativeUiHelper.SetBorder(previewCard, 1f, NativeUiHelper.BorderSubtle);

            var previewHdrRow = new VisualElement();
            previewHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            previewHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            previewHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            previewHdrRow.style.flexShrink = new StyleFloat(0f);
            previewHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.crusher.step3_preview"), NativeUiHelper.AccentEmerald, 14f));

            var coeffInfoBadge = NativeUiHelper.MakeInfoBadge(LocalizationService.T("dofus_qol.crusher.info_coeff_chip"));
            coeffInfoBadge.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                new Action<PointerEnterEvent>(_ => ShowInfoTooltip(
                    coeffInfoBadge,
                    LocalizationService.T("dofus_qol.crusher.tooltip_coeff_title"),
                    LocalizationService.T("dofus_qol.crusher.tooltip_coeff_body")))), TrickleDown.NoTrickleDown);
            coeffInfoBadge.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                new Action<PointerLeaveEvent>(_ => HideTooltip())), TrickleDown.NoTrickleDown);
            previewHdrRow.Add(coeffInfoBadge);
            previewCard.Add(previewHdrRow);

            _previewSummaryLabel = NativeUiHelper.MakeMultilineLabel("", 13f, true, NativeUiHelper.AccentEmerald);
            _previewSummaryLabel.style.marginTop = new StyleLength(5f);
            _previewSummaryLabel.style.marginBottom = new StyleLength(6f);
            _previewSummaryLabel.style.flexShrink = new StyleFloat(0f);
            previewCard.Add(_previewSummaryLabel);

            _previewRunesScroll = new ScrollView(ScrollViewMode.Vertical);
            _previewRunesScroll.style.flexGrow = new StyleFloat(1f);
            _previewRunesScroll.style.minHeight = new StyleLength(0f);
            _previewRunesScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _previewRunesScroll.style.paddingLeft = _previewRunesScroll.style.paddingRight = new StyleLength(8f);
            _previewRunesScroll.style.paddingTop = _previewRunesScroll.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(_previewRunesScroll, 4f);
            NativeUiHelper.SetBorder(_previewRunesScroll, 1f, NativeUiHelper.BorderSubtle);
            previewCard.Add(_previewRunesScroll);
            right.Add(previewCard);

            // Compact dismissible last crush banner
            _lastResultBox = new VisualElement();
            _lastResultBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _lastResultBox.style.alignItems = new StyleEnum<Align>(Align.Center);
            _lastResultBox.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _lastResultBox.style.flexShrink = new StyleFloat(0f);
            _lastResultBox.style.marginTop = new StyleLength(6f);
            _lastResultBox.style.paddingLeft = _lastResultBox.style.paddingRight = new StyleLength(10f);
            _lastResultBox.style.paddingTop = _lastResultBox.style.paddingBottom = new StyleLength(6f);
            _lastResultBox.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceBannerBg);
            NativeUiHelper.Round(_lastResultBox, 4f);
            NativeUiHelper.SetBorder(_lastResultBox, 1f, NativeUiHelper.AccentEmerald);
            _lastResultBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            right.Add(_lastResultBox);

            // Pinned bottom confirm bar
            _crushConfirmHost = new VisualElement();
            _crushConfirmHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _crushConfirmHost.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _crushConfirmHost.style.alignItems = new StyleEnum<Align>(Align.Center);
            _crushConfirmHost.style.flexShrink = new StyleFloat(0f);
            _crushConfirmHost.style.marginTop = new StyleLength(8f);
            _crushConfirmHost.style.paddingTop = new StyleLength(8f);
            _crushConfirmHost.style.borderTopWidth = new StyleFloat(1f);
            _crushConfirmHost.style.borderTopColor = new StyleColor(NativeUiHelper.DividerColor);
            right.Add(_crushConfirmHost);

            _crushShell.Add(right);
            _bodyHost.Add(_crushShell);
        }

        private List<CrushableItem> GetFilteredCrushItems()
        {
            string query = (_crushSearchText ?? "").Trim().ToLowerInvariant();
            return _crushItems
                .Where(it => (_crushHeroFilter == 0 || it.CharacterId == _crushHeroFilter)
                          && (query.Length == 0 || it.Name.ToLowerInvariant().IndexOf(query, StringComparison.Ordinal) >= 0))
                .ToList();
        }

        private void RenderCrushHeroBar()
        {
            if (_crushHeroBar == null) return;
            _crushHeroBar.Clear();

            void AddHeroBtn(long charId, string label)
            {
                bool active = _crushHeroFilter == charId;
                var btn = NativeUiHelper.MakeSegmentedOption(() =>
                {
                    _crushHeroFilter = charId;
                    RenderCrushHeroBar();
                    RenderCrushItemsList();
                }, label, active, true, 13f);
                btn.style.marginRight = new StyleLength(6f);
                btn.style.marginBottom = new StyleLength(4f);
                _crushHeroBar.Add(btn);
            }

            AddHeroBtn(0, LocalizationService.T("dofus_qol.crusher.filter_all", _crushItems.Count));
            foreach (var m in _members)
            {
                int cnt = _crushItems.Count(it => it.CharacterId == m.CharacterId);
                AddHeroBtn(m.CharacterId, $"{m.Name} ({cnt})");
            }
        }

        private void RenderCrushActionRow()
        {
            if (_crushActionRow == null) return;
            _crushActionRow.Clear();

            var selAllBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                foreach (var it in GetFilteredCrushItems())
                    _selectedCrush.Add((it.CharacterId, it.Uid));
                RenderCrushActionRow();
                RenderCrushItemsList();
                RequestCrushPreview();
            }, LocalizationService.T("dofus_qol.crusher.select_filtered_btn"), !_busy, 13f);
            selAllBtn.style.marginRight = new StyleLength(6f);
            _crushActionRow.Add(selAllBtn);

            var clearBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                _selectedCrush.Clear();
                _focusEffectId = 0;
                _previewData = null;
                RenderCrushActionRow();
                RenderCrushItemsList();
                RenderFocusAndDestination();
                RenderPreviewPane();
            }, LocalizationService.T("dofus_qol.crusher.clear_selection_btn", _selectedCrush.Count),
                !_busy && _selectedCrush.Count > 0, 13f);
            _crushActionRow.Add(clearBtn);
        }

        private void RenderCrushItemsList()
        {
            if (_crushItemsScroll == null) return;
            HideTooltip();
            _crushItemsScroll.contentContainer.Clear();
            _crushItemsScroll.Clear();

            var filtered = GetFilteredCrushItems();
            if (filtered.Count == 0)
            {
                _crushItemsScroll.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.crusher.no_items"), 14f, false, NativeUiHelper.MutedText));
                return;
            }

            foreach (var item in filtered)
            {
                var key = (item.CharacterId, item.Uid);
                bool selected = _selectedCrush.Contains(key);

                var row = new VisualElement();
                row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                row.style.alignItems = new StyleEnum<Align>(Align.Center);
                row.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                row.style.paddingLeft = row.style.paddingRight = new StyleLength(8f);
                row.style.paddingTop = row.style.paddingBottom = new StyleLength(6f);
                row.style.marginBottom = new StyleLength(5f);
                row.style.backgroundColor = new StyleColor(selected ? NativeUiHelper.RowSelectedBg : NativeUiHelper.CardBg);
                NativeUiHelper.Round(row, 4f);
                NativeUiHelper.SetBorder(row, selected ? 1.5f : 1f, selected ? NativeUiHelper.AccentEmerald : NativeUiHelper.BorderSubtle);
                row.style.borderLeftWidth = new StyleFloat(selected ? 4f : 3f);

                var leftPart = new VisualElement();
                leftPart.pickingMode = PickingMode.Ignore;
                leftPart.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                leftPart.style.alignItems = new StyleEnum<Align>(Align.Center);
                leftPart.style.flexGrow = new StyleFloat(1f);

                var tile = NativeUiHelper.IconTile(item.IconId, 40f);
                tile.style.marginRight = new StyleLength(10f);
                leftPart.Add(tile);

                var textCol = new VisualElement();
                textCol.pickingMode = PickingMode.Ignore;
                textCol.style.flexGrow = new StyleFloat(1f);

                string titleText = item.Quantity > 1
                    ? $"{item.Name} x{LocalizationService.FormatNumber(item.Quantity)}"
                    : item.Name;
                var titleLbl = NativeUiHelper.Label(titleText, 15f, true);
                titleLbl.pickingMode = PickingMode.Ignore;
                textCol.Add(titleLbl);

                string meta = LocalizationService.T("dofus_qol.crusher.item_meta",
                    item.CharacterName, item.Level, item.CoefficientPercent.ToString("0.#"));
                UnityEngine.Color coeffColor = item.CoefficientPercent >= 80.0
                    ? NativeUiHelper.AccentEmerald
                    : (item.CoefficientPercent >= 40.0 ? NativeUiHelper.AccentGold : NativeUiHelper.AccentAmber);
                var metaLbl = NativeUiHelper.Label(meta, 13f, false, coeffColor);
                metaLbl.pickingMode = PickingMode.Ignore;
                textCol.Add(metaLbl);

                leftPart.Add(textCol);
                row.Add(leftPart);

                if (selected)
                {
                    var selPill = new VisualElement();
                    selPill.pickingMode = PickingMode.Ignore;
                    selPill.style.paddingLeft = selPill.style.paddingRight = new StyleLength(8f);
                    selPill.style.paddingTop = selPill.style.paddingBottom = new StyleLength(3f);
                    selPill.style.backgroundColor = new StyleColor(NativeUiHelper.PrimaryEmeraldBg);
                    NativeUiHelper.Round(selPill, 4f);
                    NativeUiHelper.SetBorder(selPill, 1f, NativeUiHelper.AccentEmerald);
                    var selLbl = NativeUiHelper.Label(LocalizationService.T("dofus_qol.crusher.selected_tag"), 12f, true, UnityEngine.Color.white);
                    selLbl.pickingMode = PickingMode.Ignore;
                    selPill.Add(selLbl);
                    row.Add(selPill);
                }
                else
                {
                    var checkLbl = NativeUiHelper.Label("[ ]", 14f, true, NativeUiHelper.MutedText);
                    checkLbl.pickingMode = PickingMode.Ignore;
                    row.Add(checkLbl);
                }

                var captured = item;
                row.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(e =>
                    {
                        if (e.button != 0) return;
                        var k = (captured.CharacterId, captured.Uid);
                        if (_selectedCrush.Contains(k))
                            _selectedCrush.Remove(k);
                        else
                            _selectedCrush.Add(k);
                        RenderCrushActionRow();
                        RenderCrushItemsList();
                        RequestCrushPreview();
                    })), TrickleDown.NoTrickleDown);

                row.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ => ShowSimpleItemTooltip(row, captured.Gid, captured.Effects, captured.Quantity, captured.UnitWeight))),
                    TrickleDown.NoTrickleDown);
                row.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ => HideTooltip())),
                    TrickleDown.NoTrickleDown);

                _crushItemsScroll.Add(row);
            }
        }

        private void RenderFocusAndDestination()
        {
            if (_focusStrip != null)
            {
                _focusStrip.Clear();

                var focusChoices = new Dictionary<int, int>();
                foreach (var it in _crushItems)
                {
                    if (!_selectedCrush.Contains((it.CharacterId, it.Uid))) continue;
                    foreach (var fe in it.FocusEffects)
                    {
                        if (!focusChoices.ContainsKey(fe.EffectId))
                            focusChoices[fe.EffectId] = fe.BaseRuneGid;
                    }
                }

                if (_focusEffectId != 0 && !focusChoices.ContainsKey(_focusEffectId))
                    _focusEffectId = 0;

                void AddFocusBtn(int effectId, int iconRuneGid, string text)
                {
                    bool active = _focusEffectId == effectId;
                    var btn = NativeUiHelper.MakeSegmentedOption(() =>
                    {
                        _focusEffectId = effectId;
                        RenderFocusAndDestination();
                        if (_selectedCrush.Count > 0)
                            RequestCrushPreview();
                    }, text, active, true, 13f);
                    btn.style.marginRight = new StyleLength(6f);
                    btn.style.marginBottom = new StyleLength(4f);
                    _focusStrip.Add(btn);
                }

                AddFocusBtn(0, 0, LocalizationService.T("dofus_qol.crusher.focus_none"));
                foreach (var kv in focusChoices)
                {
                    string effName = NativeUiHelper.GetEffectDisplayName(kv.Key, kv.Value);
                    AddFocusBtn(kv.Key, kv.Value, effName);
                }
            }

            if (_destRow != null)
            {
                _destRow.Clear();
                bool vaultAllowed = _flags.RuneVault;
                if (!vaultAllowed) _crushToVault = false;

                var vaultBtn = NativeUiHelper.MakeSegmentedOption(() =>
                {
                    _crushToVault = true;
                    RenderFocusAndDestination();
                    RenderPreviewPane();
                }, LocalizationService.T("dofus_qol.crusher.dest_vault"),
                    _crushToVault && vaultAllowed, vaultAllowed, 13f);
                vaultBtn.style.marginRight = new StyleLength(8f);
                _destRow.Add(vaultBtn);

                var bagBtn = NativeUiHelper.MakeSegmentedOption(() =>
                {
                    _crushToVault = false;
                    RenderFocusAndDestination();
                    RenderPreviewPane();
                }, LocalizationService.T("dofus_qol.crusher.dest_bag"),
                    !_crushToVault, true, 13f, NativeUiHelper.AccentBlue);
                _destRow.Add(bagBtn);
            }

            if (_receiverStrip != null)
            {
                _receiverStrip.Clear();
                if (_crushToVault && _flags.RuneVault)
                {
                    _receiverStrip.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }
                else
                {
                    _receiverStrip.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                    var lbl = NativeUiHelper.Label(LocalizationService.T("dofus_qol.crusher.receiver_label"), 13f, true, NativeUiHelper.MutedText);
                    lbl.style.marginRight = new StyleLength(6f);
                    _receiverStrip.Add(lbl);

                    foreach (var m in _members)
                    {
                        bool active = _bagReceiverCharId == m.CharacterId;
                        long cid = m.CharacterId;
                        var btn = NativeUiHelper.MakeSegmentedOption(() =>
                        {
                            _bagReceiverCharId = cid;
                            RenderFocusAndDestination();
                            RenderPreviewPane();
                        }, m.Name, active, !m.InFight, 12f, NativeUiHelper.AccentBlue);
                        btn.style.marginRight = new StyleLength(5f);
                        btn.style.marginBottom = new StyleLength(3f);
                        _receiverStrip.Add(btn);
                    }
                }
            }
        }

        private void RenderPreviewPane()
        {
            if (_previewSummaryLabel == null || _previewRunesScroll == null || _crushConfirmHost == null) return;
            _previewRunesScroll.contentContainer.Clear();
            _previewRunesScroll.Clear();
            _crushConfirmHost.Clear();

            if (_selectedCrush.Count == 0)
            {
                _previewSummaryLabel.text = "";
                _previewRunesScroll.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.crusher.select_hint"), 14f, false, NativeUiHelper.MutedText));
            }
            else if (!(_previewData is JsonElement data))
            {
                _previewSummaryLabel.text = LocalizationService.T("dofus_qol.loading");
            }
            else
            {
                int validCount = Int(data, "validCount");
                int totalUnits = Int(data, "totalUnits");
                double avgCoeff = Double(data, "avgCoefficientPercent");
                long estKamas = Long(data, "totalEstimatedKamas");

                _previewSummaryLabel.text = LocalizationService.T("dofus_qol.crusher.preview_summary",
                    validCount,
                    LocalizationService.FormatNumber(totalUnits),
                    avgCoeff.ToString("0.#"),
                    LocalizationService.FormatNumber(estKamas));

                var runes = data.TryGetProperty("runes", out var rArr) && rArr.ValueKind == JsonValueKind.Array
                    ? rArr.EnumerateArray().ToList()
                    : new List<JsonElement>();

                if (runes.Count == 0)
                {
                    _previewRunesScroll.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.crusher.no_runes_preview"), 14f, false, NativeUiHelper.MutedText));
                }
                else
                {
                    foreach (var r in runes)
                    {
                        int gid = Int(r, "gid");
                        double exp = Double(r, "expected");
                        int minQ = Int(r, "minQty");
                        int maxQ = Int(r, "maxQty");
                        long rowKamas = Long(r, "estimatedKamas");
                        var (name, iconId) = NativeUiHelper.ItemOf(gid);
                        string runeName = string.IsNullOrEmpty(name) ? ("#" + gid) : name;

                        var row = new VisualElement();
                        row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                        row.style.alignItems = new StyleEnum<Align>(Align.Center);
                        row.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                        row.style.paddingLeft = row.style.paddingRight = new StyleLength(8f);
                        row.style.paddingTop = row.style.paddingBottom = new StyleLength(5f);
                        row.style.marginBottom = new StyleLength(4f);
                        row.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
                        NativeUiHelper.Round(row, 4f);
                        NativeUiHelper.SetBorder(row, 1f, NativeUiHelper.BorderSubtle);

                        var left = new VisualElement();
                        left.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                        left.style.alignItems = new StyleEnum<Align>(Align.Center);
                        var tile = NativeUiHelper.IconTile(iconId, 32f);
                        tile.style.marginRight = new StyleLength(8f);
                        left.Add(tile);
                        left.Add(NativeUiHelper.Label(runeName, 14f, true));
                        row.Add(left);

                        row.Add(NativeUiHelper.Label(
                            LocalizationService.T("dofus_qol.crusher.preview_row",
                                exp.ToString("0.##"),
                                minQ,
                                maxQ,
                                LocalizationService.FormatNumber(rowKamas)),
                            13f, true, NativeUiHelper.AccentGold));

                        _previewRunesScroll.Add(row);
                    }
                }
            }

            RenderLastResultBox();

            bool canCrush = !_busy && _selectedCrush.Count > 0;
            string hintText;
            if (_selectedCrush.Count == 0)
            {
                hintText = LocalizationService.T("dofus_qol.crusher.confirm_disabled_hint");
            }
            else if (_crushToVault && _flags.RuneVault)
            {
                hintText = LocalizationService.T("dofus_qol.crusher.dest_summary_vault");
            }
            else
            {
                string recName = _members.FirstOrDefault(m => m.CharacterId == _bagReceiverCharId)?.Name ?? "-";
                hintText = LocalizationService.T("dofus_qol.crusher.dest_summary_bag", recName);
            }

            var hintLbl = NativeUiHelper.MakeMultilineLabel(
                hintText,
                13f,
                _selectedCrush.Count > 0,
                _selectedCrush.Count > 0 ? NativeUiHelper.AccentEmerald : NativeUiHelper.MutedText);
            hintLbl.style.flexGrow = new StyleFloat(1f);
            hintLbl.style.marginRight = new StyleLength(10f);
            _crushConfirmHost.Add(hintLbl);

            var confirmBtn = NativeUiHelper.MakePrimaryButton(
                ExecuteCrush,
                LocalizationService.T("dofus_qol.crusher.confirm_btn", _selectedCrush.Count),
                canCrush,
                15f,
                goldAccent: false);
            _crushConfirmHost.Add(confirmBtn);
        }

        private void RenderLastResultBox()
        {
            if (_lastResultBox == null) return;
            _lastResultBox.Clear();
            if (!(_lastCrushResult is JsonElement res))
            {
                _lastResultBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return;
            }

            _lastResultBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            int brokenUnits = Int(res, "brokenUnits");
            int totalRunes = Int(res, "totalRunes");

            var textCol = new VisualElement();
            textCol.style.flexGrow = new StyleFloat(1f);
            textCol.style.marginRight = new StyleLength(8f);
            textCol.Add(NativeUiHelper.MakeMultilineLabel(
                LocalizationService.T("dofus_qol.crusher.last_result_header", brokenUnits, totalRunes),
                13f, true, NativeUiHelper.AccentEmerald));

            if (res.TryGetProperty("runesGained", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var parts = new List<string>();
                foreach (var r in arr.EnumerateArray().Take(5))
                {
                    int gid = Int(r, "gid");
                    int qty = Int(r, "quantity");
                    var (name, _) = NativeUiHelper.ItemOf(gid);
                    parts.Add($"{(string.IsNullOrEmpty(name) ? "#" + gid : name)} x{qty}");
                }
                if (parts.Count > 0)
                    textCol.Add(NativeUiHelper.MakeMultilineLabel(string.Join(" · ", parts), 12f, false, NativeUiHelper.MutedText));
            }
            _lastResultBox.Add(textCol);

            var closeBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                _lastCrushResult = null;
                RenderLastResultBox();
            }, "×", true, 14f);
            closeBtn.style.paddingLeft = closeBtn.style.paddingRight = new StyleLength(8f);
            closeBtn.style.paddingTop = closeBtn.style.paddingBottom = new StyleLength(3f);
            _lastResultBox.Add(closeBtn);
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SUB-TAB 2: SHARED RUNE VAULT
        // ─────────────────────────────────────────────────────────────────────────────

        private void EnsureVaultShell()
        {
            if (_bodyHost == null) return;
            if (_vaultShell != null && NativeUiHelper.IsChildOf(_vaultShell, _bodyHost)) return;
            if (_vaultShell != null)
            {
                try { _vaultShell.RemoveFromHierarchy(); } catch { }
                _vaultShell = null;
            }

            _vaultShell = new VisualElement();
            _vaultShell.style.flexGrow = new StyleFloat(1f);
            _vaultShell.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _vaultShell.style.minHeight = new StyleLength(0f);

            // Left column: Deposit all + Search + Filters + Stored Runes
            var left = new VisualElement();
            left.style.flexGrow = new StyleFloat(1f);
            left.style.flexBasis = new StyleLength(0f);
            left.style.minHeight = new StyleLength(0f);
            left.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            left.style.paddingLeft = left.style.paddingRight = new StyleLength(10f);
            left.style.paddingTop = left.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(left, 5f);
            NativeUiHelper.SetBorder(left, 1f, NativeUiHelper.BorderSubtle);

            _vaultTopActions = new VisualElement();
            _vaultTopActions.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _vaultTopActions.style.alignItems = new StyleEnum<Align>(Align.Center);
            _vaultTopActions.style.flexShrink = new StyleFloat(0f);
            _vaultTopActions.style.marginBottom = new StyleLength(6f);

            _vaultSearchInput = new DofusTextField();
            _vaultSearchInput.maxLength = 48;
            _vaultSearchInput.placeholder = LocalizationService.T("dofus_qol.vault.search_placeholder");
            _vaultSearchInput.text = _vaultSearchText;
            _vaultSearchInput.style.flexGrow = new StyleFloat(1f);
            _vaultSearchInput.style.marginRight = new StyleLength(8f);
            NativeUiHelper.StyleTextField(_vaultSearchInput, 15f, 36f);
            _vaultSearchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _vaultSearchText = e.newValue ?? "";
                    RenderVaultBatchFuseBar();
                    RenderVaultRunesList();
                })));
            _vaultTopActions.Add(_vaultSearchInput);

            _vaultDepositAllHost = new VisualElement();
            _vaultDepositAllHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _vaultDepositAllHost.style.flexShrink = new StyleFloat(0f);
            _vaultTopActions.Add(_vaultDepositAllHost);
            left.Add(_vaultTopActions);

            _vaultFilterRow = new VisualElement();
            _vaultFilterRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _vaultFilterRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _vaultFilterRow.style.flexShrink = new StyleFloat(0f);
            _vaultFilterRow.style.marginBottom = new StyleLength(6f);
            left.Add(_vaultFilterRow);

            _vaultBatchFuseBar = new VisualElement();
            _vaultBatchFuseBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _vaultBatchFuseBar.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _vaultBatchFuseBar.style.alignItems = new StyleEnum<Align>(Align.Center);
            _vaultBatchFuseBar.style.flexShrink = new StyleFloat(0f);
            _vaultBatchFuseBar.style.marginBottom = new StyleLength(6f);
            left.Add(_vaultBatchFuseBar);

            _vaultRunesScroll = new ScrollView(ScrollViewMode.Vertical);
            _vaultRunesScroll.style.flexGrow = new StyleFloat(1f);
            _vaultRunesScroll.style.minHeight = new StyleLength(0f);
            _vaultRunesScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _vaultRunesScroll.style.paddingLeft = _vaultRunesScroll.style.paddingRight = new StyleLength(6f);
            _vaultRunesScroll.style.paddingTop = _vaultRunesScroll.style.paddingBottom = new StyleLength(6f);
            NativeUiHelper.Round(_vaultRunesScroll, 4f);
            NativeUiHelper.SetBorder(_vaultRunesScroll, 1f, NativeUiHelper.BorderSubtle);
            left.Add(_vaultRunesScroll);

            _vaultShell.Add(left);

            var sep = new VisualElement();
            sep.style.width = new StyleLength(10f);
            sep.style.flexShrink = new StyleFloat(0f);
            _vaultShell.Add(sep);

            // Right column: Selected Rune Actions (Withdraw + Fusion + Market Sell) + Loose Bag Runes
            var right = new VisualElement();
            right.style.flexGrow = new StyleFloat(1f);
            right.style.flexBasis = new StyleLength(0f);
            right.style.minHeight = new StyleLength(0f);
            right.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceColumnBg);
            right.style.paddingLeft = right.style.paddingRight = new StyleLength(10f);
            right.style.paddingTop = right.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(right, 5f);
            NativeUiHelper.SetBorder(right, 1f, NativeUiHelper.BorderSubtle);

            _vaultSelectedHeader = new VisualElement();
            _vaultSelectedHeader.style.flexShrink = new StyleFloat(0f);
            _vaultSelectedHeader.style.paddingLeft = _vaultSelectedHeader.style.paddingRight = new StyleLength(10f);
            _vaultSelectedHeader.style.paddingTop = _vaultSelectedHeader.style.paddingBottom = new StyleLength(8f);
            _vaultSelectedHeader.style.marginBottom = new StyleLength(8f);
            _vaultSelectedHeader.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(_vaultSelectedHeader, 4f);
            NativeUiHelper.SetBorder(_vaultSelectedHeader, 1f, NativeUiHelper.BorderSubtle);
            right.Add(_vaultSelectedHeader);

            _vaultWithdrawBox = new VisualElement();
            _vaultWithdrawBox.style.flexShrink = new StyleFloat(0f);
            _vaultWithdrawBox.style.paddingLeft = _vaultWithdrawBox.style.paddingRight = new StyleLength(10f);
            _vaultWithdrawBox.style.paddingTop = _vaultWithdrawBox.style.paddingBottom = new StyleLength(8f);
            _vaultWithdrawBox.style.marginBottom = new StyleLength(8f);
            _vaultWithdrawBox.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(_vaultWithdrawBox, 4f);
            NativeUiHelper.SetBorder(_vaultWithdrawBox, 1f, NativeUiHelper.BorderSubtle);
            right.Add(_vaultWithdrawBox);

            _vaultFusionBox = new VisualElement();
            _vaultFusionBox.style.flexShrink = new StyleFloat(0f);
            _vaultFusionBox.style.paddingLeft = _vaultFusionBox.style.paddingRight = new StyleLength(10f);
            _vaultFusionBox.style.paddingTop = _vaultFusionBox.style.paddingBottom = new StyleLength(8f);
            _vaultFusionBox.style.marginBottom = new StyleLength(8f);
            _vaultFusionBox.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(_vaultFusionBox, 4f);
            NativeUiHelper.SetBorder(_vaultFusionBox, 1f, NativeUiHelper.BorderSubtle);
            right.Add(_vaultFusionBox);

            // Persistent Market Sell Box (with persistent DofusTextField)
            _vaultSellBox = new VisualElement();
            _vaultSellBox.style.flexShrink = new StyleFloat(0f);
            _vaultSellBox.style.paddingLeft = _vaultSellBox.style.paddingRight = new StyleLength(10f);
            _vaultSellBox.style.paddingTop = _vaultSellBox.style.paddingBottom = new StyleLength(8f);
            _vaultSellBox.style.marginBottom = new StyleLength(8f);
            _vaultSellBox.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            NativeUiHelper.Round(_vaultSellBox, 4f);
            NativeUiHelper.SetBorder(_vaultSellBox, 1f, NativeUiHelper.BorderSubtle);

            _vaultSellInfoBox = new VisualElement();
            _vaultSellInfoBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _vaultSellInfoBox.style.marginBottom = new StyleLength(6f);
            _vaultSellBox.Add(_vaultSellInfoBox);

            var priceRow = new VisualElement();
            priceRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            priceRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            priceRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);

            _sellPriceInput = new DofusTextField();
            _sellPriceInput.maxLength = 15;
            _sellPriceInput.placeholder = LocalizationService.T("dofus_qol.market.price_placeholder");
            _sellPriceInput.text = _sellPriceText;
            _sellPriceInput.style.width = new StyleLength(165f);
            _sellPriceInput.style.marginRight = new StyleLength(8f);
            NativeUiHelper.StyleTextField(_sellPriceInput, 15f, 36f);
            _sellPriceInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    _sellPriceText = e.newValue ?? "";
                    UpdateVaultSellTaxPreview();
                })));
            priceRow.Add(_sellPriceInput);

            var compBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                long sug = GetSuggestedVaultSellPrice();
                if (sug > 0)
                {
                    _sellPriceText = sug.ToString();
                    try { _sellPriceInput?.SetValueWithoutNotify(_sellPriceText); } catch { }
                    if (_sellPriceInput != null) _sellPriceInput.text = _sellPriceText;
                    UpdateVaultSellTaxPreview();
                }
            }, LocalizationService.T("dofus_qol.market.competitive_btn"), true, 13f);
            compBtn.style.marginRight = new StyleLength(8f);
            priceRow.Add(compBtn);

            var sellBtn = NativeUiHelper.MakePrimaryButton(
                ExecuteSellFromVault,
                LocalizationService.T("dofus_qol.vault.sell_btn"),
                true,
                13f,
                goldAccent: false);
            sellBtn.style.marginLeft = new StyleLength(StyleKeyword.Auto);
            priceRow.Add(sellBtn);
            _vaultSellBox.Add(priceRow);

            _sellTaxLabel = NativeUiHelper.MakeMultilineLabel("", 13f, false, NativeUiHelper.AccentGold);
            _sellTaxLabel.style.marginTop = new StyleLength(5f);
            _vaultSellBox.Add(_sellTaxLabel);
            right.Add(_vaultSellBox);

            // Loose Bag Runes section (hidden when count == 0, collapsible otherwise)
            _bagRunesSection = new VisualElement();
            _bagRunesSection.style.flexGrow = new StyleFloat(1f);
            _bagRunesSection.style.minHeight = new StyleLength(80f);
            _bagRunesSection.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            _bagRunesSection.style.paddingTop = new StyleLength(4f);
            _bagRunesSection.style.borderTopWidth = new StyleFloat(1f);
            _bagRunesSection.style.borderTopColor = new StyleColor(NativeUiHelper.DividerColor);

            _bagRunesHeaderRow = new VisualElement();
            _bagRunesHeaderRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _bagRunesHeaderRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            _bagRunesHeaderRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _bagRunesHeaderRow.style.flexShrink = new StyleFloat(0f);
            _bagRunesHeaderRow.style.marginBottom = new StyleLength(5f);
            _bagRunesSection.Add(_bagRunesHeaderRow);

            _bagRunesScroll = new ScrollView(ScrollViewMode.Vertical);
            _bagRunesScroll.style.flexGrow = new StyleFloat(1f);
            _bagRunesScroll.style.minHeight = new StyleLength(60f);
            _bagRunesScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
            _bagRunesScroll.style.paddingLeft = _bagRunesScroll.style.paddingRight = new StyleLength(6f);
            _bagRunesScroll.style.paddingTop = _bagRunesScroll.style.paddingBottom = new StyleLength(6f);
            NativeUiHelper.Round(_bagRunesScroll, 4f);
            NativeUiHelper.SetBorder(_bagRunesScroll, 1f, NativeUiHelper.BorderSubtle);
            _bagRunesSection.Add(_bagRunesScroll);
            right.Add(_bagRunesSection);

            _vaultShell.Add(right);
            _bodyHost.Add(_vaultShell);
        }

        private void RenderVaultTopActions()
        {
            if (_vaultDepositAllHost == null) return;
            _vaultDepositAllHost.Clear();

            long looseTotal = _bagRunes.Sum(b => (long)b.Quantity);
            var depositAllBtn = NativeUiHelper.MakePrimaryButton(
                ExecuteDepositAll,
                LocalizationService.T("dofus_qol.vault.deposit_all_btn_count", LocalizationService.FormatNumber(looseTotal)),
                !_busy && looseTotal > 0,
                13f,
                goldAccent: false);
            _vaultDepositAllHost.Add(depositAllBtn);
        }

        private void RenderVaultFilterRow()
        {
            if (_vaultFilterRow == null) return;
            _vaultFilterRow.Clear();

            void AddFilter(string id, string key)
            {
                bool active = _vaultFilter == id;
                var btn = NativeUiHelper.MakeSegmentedOption(() =>
                {
                    _vaultFilter = id;
                    RenderVaultFilterRow();
                    RenderVaultBatchFuseBar();
                    RenderVaultRunesList();
                }, LocalizationService.T(key), active, true, 13f);
                btn.style.marginRight = new StyleLength(6f);
                btn.style.marginBottom = new StyleLength(4f);
                _vaultFilterRow.Add(btn);
            }

            AddFilter("all", "dofus_qol.vault.filter_all");
            AddFilter("common", "dofus_qol.vault.filter_common");
            AddFilter("trans", "dofus_qol.vault.filter_trans");
            AddFilter("fusable", "dofus_qol.vault.filter_fusable");
        }

        private List<VaultRuneEntry> GetFilteredVaultRunes()
        {
            string query = (_vaultSearchText ?? "").Trim().ToLowerInvariant();
            return _vaultRunes
                .Where(r => (_vaultFilter == "all"
                             || (_vaultFilter == "common" && !r.IsTranscendence)
                             || (_vaultFilter == "trans" && r.IsTranscendence)
                             || (_vaultFilter == "fusable" && r.CanFuse && r.MaxFusions > 0))
                         && (query.Length == 0 || r.Name.ToLowerInvariant().IndexOf(query, StringComparison.Ordinal) >= 0))
                .ToList();
        }

        private void RenderVaultBatchFuseBar()
        {
            if (_vaultBatchFuseBar == null) return;
            _vaultBatchFuseBar.Clear();

            var fusableTotal = _vaultRunes.Count(r => r.CanFuse && r.MaxFusions > 0);
            var fusableVisible = GetFilteredVaultRunes().Where(r => r.CanFuse && r.MaxFusions > 0).ToList();

            var selBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                foreach (var r in fusableVisible)
                    _selectedFuseGids.Add(r.Gid);
                RenderVaultBatchFuseBar();
                RenderVaultRunesList();
            }, LocalizationService.T("dofus_qol.vault.select_fusable_btn"), !_busy && fusableVisible.Count > 0, 12f);
            selBtn.style.marginRight = new StyleLength(6f);
            selBtn.style.marginBottom = new StyleLength(4f);
            _vaultBatchFuseBar.Add(selBtn);

            var clearBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                _selectedFuseGids.Clear();
                RenderVaultBatchFuseBar();
                RenderVaultRunesList();
            }, LocalizationService.T("dofus_qol.vault.clear_fuse_selection_btn", _selectedFuseGids.Count),
                !_busy && _selectedFuseGids.Count > 0, 12f);
            clearBtn.style.marginRight = new StyleLength(6f);
            clearBtn.style.marginBottom = new StyleLength(4f);
            _vaultBatchFuseBar.Add(clearBtn);

            if (_selectedFuseGids.Count > 0)
            {
                var fuseSelBtn = NativeUiHelper.MakePrimaryButton(
                    () => ExecuteFuseBatch(_selectedFuseGids.ToList()),
                    LocalizationService.T("dofus_qol.vault.fuse_selected_btn", _selectedFuseGids.Count),
                    !_busy,
                    12f,
                    goldAccent: false);
                fuseSelBtn.style.paddingLeft = fuseSelBtn.style.paddingRight = new StyleLength(10f);
                fuseSelBtn.style.paddingTop = fuseSelBtn.style.paddingBottom = new StyleLength(5f);
                fuseSelBtn.style.marginRight = new StyleLength(6f);
                fuseSelBtn.style.marginBottom = new StyleLength(4f);
                _vaultBatchFuseBar.Add(fuseSelBtn);
            }

            var fuseAllBtn = NativeUiHelper.MakePrimaryButton(
                () => ExecuteFuseBatch(null),
                LocalizationService.T("dofus_qol.vault.fuse_all_runes_btn", fusableTotal),
                !_busy && fusableTotal > 0,
                12f,
                goldAccent: true);
            fuseAllBtn.style.paddingLeft = fuseAllBtn.style.paddingRight = new StyleLength(10f);
            fuseAllBtn.style.paddingTop = fuseAllBtn.style.paddingBottom = new StyleLength(5f);
            fuseAllBtn.style.marginLeft = new StyleLength(StyleKeyword.Auto);
            fuseAllBtn.style.marginBottom = new StyleLength(4f);
            _vaultBatchFuseBar.Add(fuseAllBtn);
        }

        private void RenderVaultRunesList()
        {
            if (_vaultRunesScroll == null) return;
            HideTooltip();
            _vaultRunesScroll.contentContainer.Clear();
            _vaultRunesScroll.Clear();

            var filtered = GetFilteredVaultRunes();

            if (filtered.Count == 0)
            {
                _vaultRunesScroll.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.vault.empty"), 14f, false, NativeUiHelper.MutedText));
                return;
            }

            foreach (var r in filtered)
            {
                bool selected = _selectedVaultRuneGid == r.Gid;
                bool fusable = r.CanFuse && r.MaxFusions > 0;
                bool fuseChecked = fusable && _selectedFuseGids.Contains(r.Gid);

                var rowBg = selected
                    ? NativeUiHelper.RowSelectedBg
                    : (fuseChecked ? NativeUiHelper.RowFuseCheckedBg : NativeUiHelper.CardBg);
                var rowBorder = selected
                    ? NativeUiHelper.AccentEmerald
                    : (fuseChecked ? NativeUiHelper.AccentGold : NativeUiHelper.BorderSubtle);

                var row = new VisualElement();
                row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                row.style.alignItems = new StyleEnum<Align>(Align.Center);
                row.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                row.style.paddingLeft = row.style.paddingRight = new StyleLength(8f);
                row.style.paddingTop = row.style.paddingBottom = new StyleLength(6f);
                row.style.marginBottom = new StyleLength(5f);
                row.style.backgroundColor = new StyleColor(rowBg);
                NativeUiHelper.Round(row, 4f);
                NativeUiHelper.SetBorder(row, (selected || fuseChecked) ? 1.5f : 1f, rowBorder);
                row.style.borderLeftWidth = new StyleFloat(selected ? 4f : (fuseChecked ? 3.5f : 3f));

                var left = new VisualElement();
                left.pickingMode = PickingMode.Ignore;
                left.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                left.style.alignItems = new StyleEnum<Align>(Align.Center);
                left.style.flexGrow = new StyleFloat(1f);

                var tile = NativeUiHelper.IconTile(r.IconId, 38f);
                tile.style.marginRight = new StyleLength(10f);
                left.Add(tile);

                var textCol = new VisualElement();
                textCol.pickingMode = PickingMode.Ignore;
                textCol.Add(NativeUiHelper.Label(r.Name, 15f, true));
                textCol.Add(NativeUiHelper.Label(
                    LocalizationService.T("dofus_qol.vault.rune_meta",
                        LocalizationService.FormatNumber(r.Quantity),
                        LocalizationService.FormatNumber(r.AvgPrice)),
                    13f, false, NativeUiHelper.AccentGold));
                left.Add(textCol);
                row.Add(left);

                if (fusable)
                {
                    var (targetName, _) = NativeUiHelper.ItemOf(r.FuseTargetGid);
                    var fLbl = NativeUiHelper.Label(
                        LocalizationService.T("dofus_qol.vault.fuse_badge", r.FuseRequiredQty, string.IsNullOrEmpty(targetName) ? ("#" + r.FuseTargetGid) : targetName),
                        12f, true, NativeUiHelper.AccentEmerald);
                    fLbl.pickingMode = PickingMode.Ignore;
                    fLbl.style.marginRight = new StyleLength(8f);
                    row.Add(fLbl);

                    int capturedGid = r.Gid;
                    var checkPill = new VisualElement();
                    checkPill.style.paddingLeft = checkPill.style.paddingRight = new StyleLength(8f);
                    checkPill.style.paddingTop = checkPill.style.paddingBottom = new StyleLength(4f);
                    checkPill.style.backgroundColor = new StyleColor(fuseChecked
                        ? NativeUiHelper.PrimaryGoldBg
                        : NativeUiHelper.SecondaryBtnBg);
                    NativeUiHelper.Round(checkPill, 4f);
                    NativeUiHelper.SetBorder(checkPill, 1f, fuseChecked ? NativeUiHelper.AccentGold : NativeUiHelper.BorderSubtle);
                    var chkLbl = NativeUiHelper.Label(fuseChecked ? "[x]" : "[ ]", 14f, true,
                        fuseChecked ? UnityEngine.Color.white : NativeUiHelper.MutedText);
                    chkLbl.pickingMode = PickingMode.Ignore;
                    checkPill.Add(chkLbl);
                    checkPill.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                        new Action<PointerDownEvent>(e =>
                        {
                            if (e.button != 0) return;
                            e.StopPropagation();
                            if (!_selectedFuseGids.Add(capturedGid))
                                _selectedFuseGids.Remove(capturedGid);
                            RenderVaultBatchFuseBar();
                            RenderVaultRunesList();
                        })), TrickleDown.NoTrickleDown);
                    row.Add(checkPill);
                }

                var captured = r;
                row.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(e =>
                    {
                        if (e.button != 0) return;
                        _selectedVaultRuneGid = captured.Gid;
                        _selectedSellLot = PickDefaultVaultLot(captured);
                        long sug = GetSuggestedVaultSellPrice();
                        if (sug > 0)
                        {
                            _sellPriceText = sug.ToString();
                            try { _sellPriceInput?.SetValueWithoutNotify(_sellPriceText); } catch { }
                            if (_sellPriceInput != null) _sellPriceInput.text = _sellPriceText;
                        }
                        RenderVaultRunesList();
                        RenderVaultActionPane();
                    })), TrickleDown.NoTrickleDown);

                row.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ => ShowSimpleItemTooltip(row, captured.Gid, null, (int)Math.Min(int.MaxValue, captured.Quantity), captured.UnitWeight))),
                    TrickleDown.NoTrickleDown);
                row.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ => HideTooltip())),
                    TrickleDown.NoTrickleDown);

                _vaultRunesScroll.Add(row);
            }
        }

        private void RenderVaultActionPane()
        {
            if (_vaultSelectedHeader == null || _vaultWithdrawBox == null || _vaultFusionBox == null || _vaultSellBox == null)
                return;

            _vaultSelectedHeader.Clear();
            _vaultWithdrawBox.Clear();
            _vaultFusionBox.Clear();
            _vaultSellInfoBox.Clear();

            var selected = _vaultRunes.FirstOrDefault(r => r.Gid == _selectedVaultRuneGid);
            if (selected == null)
            {
                _vaultSelectedHeader.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
                NativeUiHelper.SetBorder(_vaultSelectedHeader, 1f, NativeUiHelper.BorderSubtle);
                _vaultSelectedHeader.Add(NativeUiHelper.MakeMultilineLabel(LocalizationService.T("dofus_qol.vault.select_rune_hint"), 14f, false, NativeUiHelper.MutedText));
                _vaultWithdrawBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _vaultFusionBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _vaultSellBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return;
            }

            // Header
            _vaultSelectedHeader.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceBannerBg);
            NativeUiHelper.SetBorder(_vaultSelectedHeader, 1.5f, NativeUiHelper.AccentEmerald);

            var hRow = new VisualElement();
            hRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            hRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            var hTile = NativeUiHelper.IconTile(selected.IconId, 42f);
            hTile.style.marginRight = new StyleLength(10f);
            hRow.Add(hTile);
            var hInfo = new VisualElement();
            hInfo.style.flexGrow = new StyleFloat(1f);
            hInfo.Add(NativeUiHelper.Label($"{selected.Name} · x{LocalizationService.FormatNumber(selected.Quantity)}", 16f, true, UnityEngine.Color.white));
            hInfo.Add(NativeUiHelper.Label(
                LocalizationService.T("dofus_qol.vault.rune_meta",
                    LocalizationService.FormatNumber(selected.Quantity),
                    LocalizationService.FormatNumber(selected.AvgPrice)),
                13f, false, NativeUiHelper.AccentGold));
            hRow.Add(hInfo);
            _vaultSelectedHeader.Add(hRow);

            // Section 1: Withdraw Box
            _vaultWithdrawBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            _vaultWithdrawBox.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.vault.withdraw_title"), NativeUiHelper.AccentEmerald, 14f));

            var targetRow = new VisualElement();
            targetRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            targetRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            targetRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            targetRow.style.marginTop = new StyleLength(6f);

            var tLbl = NativeUiHelper.Label(LocalizationService.T("dofus_qol.vault.withdraw_target"), 13f, true, NativeUiHelper.MutedText);
            tLbl.style.marginRight = new StyleLength(6f);
            targetRow.Add(tLbl);

            foreach (var m in _members)
            {
                bool active = _withdrawCharId == m.CharacterId;
                long cid = m.CharacterId;
                var btn = NativeUiHelper.MakeSegmentedOption(() =>
                {
                    _withdrawCharId = cid;
                    RenderVaultActionPane();
                }, $"{m.Name} ({LocalizationService.FormatNumber(m.PodsCarried)}/{LocalizationService.FormatNumber(m.PodsCapacity)})",
                    active, !m.InFight, 12f, NativeUiHelper.AccentBlue);
                btn.style.marginRight = new StyleLength(5f);
                btn.style.marginBottom = new StyleLength(4f);
                targetRow.Add(btn);
            }
            _vaultWithdrawBox.Add(targetRow);

            long effectiveWithdrawQty = (_selectedWithdrawQty > 0 && selected.Quantity >= _selectedWithdrawQty)
                ? _selectedWithdrawQty
                : 0;

            var qtyRow = new VisualElement();
            qtyRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            qtyRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            qtyRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            qtyRow.style.marginTop = new StyleLength(6f);

            void AddWithdrawChip(long qty, string label)
            {
                bool enabled = !_busy && selected.Quantity > 0 && (qty <= 0 || selected.Quantity >= qty);
                bool active = effectiveWithdrawQty == qty;
                var b = NativeUiHelper.MakeSegmentedOption(() =>
                {
                    _selectedWithdrawQty = qty;
                    RenderVaultActionPane();
                }, label, active, enabled, 12f, NativeUiHelper.AccentEmerald);
                b.style.marginRight = new StyleLength(5f);
                b.style.marginBottom = new StyleLength(3f);
                qtyRow.Add(b);
            }

            AddWithdrawChip(1, "x1");
            AddWithdrawChip(10, "x10");
            AddWithdrawChip(100, "x100");
            AddWithdrawChip(1000, "x1000");
            AddWithdrawChip(0, LocalizationService.T("dofus_qol.vault.withdraw_all_btn"));

            string withdrawQtyLabel = effectiveWithdrawQty > 0
                ? $"x{LocalizationService.FormatNumber(effectiveWithdrawQty)}"
                : LocalizationService.T("dofus_qol.vault.withdraw_all_btn");
            var withdrawCta = NativeUiHelper.MakePrimaryButton(
                () => ExecuteWithdraw(selected.Gid, effectiveWithdrawQty),
                LocalizationService.T("dofus_qol.vault.withdraw_action_btn", withdrawQtyLabel),
                !_busy && selected.Quantity > 0 && _withdrawCharId > 0,
                13f,
                goldAccent: false);
            withdrawCta.style.marginLeft = new StyleLength(StyleKeyword.Auto);
            withdrawCta.style.marginBottom = new StyleLength(3f);
            qtyRow.Add(withdrawCta);
            _vaultWithdrawBox.Add(qtyRow);

            // Section 2: Fusion Box
            if (selected.CanFuse)
            {
                _vaultFusionBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                _vaultFusionBox.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.vault.fusion_title"), NativeUiHelper.AccentGold, 14f));

                var (targetName, targetIcon) = NativeUiHelper.ItemOf(selected.FuseTargetGid);
                string tName = string.IsNullOrEmpty(targetName) ? ("#" + selected.FuseTargetGid) : targetName;

                var infoRow = new VisualElement();
                infoRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                infoRow.style.alignItems = new StyleEnum<Align>(Align.Center);
                infoRow.style.marginTop = new StyleLength(6f);
                var fTile = NativeUiHelper.IconTile(targetIcon, 28f);
                fTile.style.marginRight = new StyleLength(8f);
                infoRow.Add(fTile);
                infoRow.Add(NativeUiHelper.MakeMultilineLabel(
                    LocalizationService.T("dofus_qol.vault.fusion_info",
                        selected.FuseRequiredQty, selected.Name, tName, LocalizationService.FormatNumber(selected.MaxFusions)),
                    13f, false, selected.MaxFusions > 0 ? NativeUiHelper.AccentEmerald : NativeUiHelper.MutedText));
                _vaultFusionBox.Add(infoRow);

                var fBtns = new VisualElement();
                fBtns.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                fBtns.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                fBtns.style.alignItems = new StyleEnum<Align>(Align.Center);
                fBtns.style.marginTop = new StyleLength(6f);

                if (selected.MaxFusions <= 0)
                {
                    var notEnough = NativeUiHelper.MakeMultilineLabel(
                        LocalizationService.T("dofus_qol.vault.fuse_not_enough_hint", selected.FuseRequiredQty),
                        12f, false, NativeUiHelper.AccentAmber);
                    notEnough.style.flexGrow = new StyleFloat(1f);
                    notEnough.style.marginRight = new StyleLength(8f);
                    fBtns.Add(notEnough);

                    var disabledFuse = NativeUiHelper.MakePrimaryButton(
                        () => { },
                        LocalizationService.T("dofus_qol.vault.fuse_action_btn", "0"),
                        false,
                        13f,
                        goldAccent: true);
                    disabledFuse.style.marginLeft = new StyleLength(StyleKeyword.Auto);
                    fBtns.Add(disabledFuse);
                }
                else
                {
                    long effectiveFuseCount = (_selectedFuseCount > 0 && selected.MaxFusions >= _selectedFuseCount)
                        ? _selectedFuseCount
                        : 0;

                    void AddFuseChip(long count, string label)
                    {
                        bool ok = !_busy && (count <= 0 || selected.MaxFusions >= count);
                        bool active = effectiveFuseCount == count;
                        var b = NativeUiHelper.MakeSegmentedOption(() =>
                        {
                            _selectedFuseCount = count;
                            RenderVaultActionPane();
                        }, label, active, ok, 12f, NativeUiHelper.AccentGold);
                        b.style.marginRight = new StyleLength(5f);
                        fBtns.Add(b);
                    }

                    AddFuseChip(1, "x1");
                    AddFuseChip(10, "x10");
                    AddFuseChip(0, LocalizationService.T("dofus_qol.vault.withdraw_all_btn"));

                    string fuseCountLabel = effectiveFuseCount > 0
                        ? $"x{LocalizationService.FormatNumber(effectiveFuseCount)}"
                        : LocalizationService.T("dofus_qol.vault.withdraw_all_btn");
                    var fuseCta = NativeUiHelper.MakePrimaryButton(
                        () => ExecuteFuse(selected.Gid, effectiveFuseCount),
                        LocalizationService.T("dofus_qol.vault.fuse_action_btn", fuseCountLabel),
                        !_busy,
                        13f,
                        goldAccent: true);
                    fuseCta.style.marginLeft = new StyleLength(StyleKeyword.Auto);
                    fBtns.Add(fuseCta);
                }
                _vaultFusionBox.Add(fBtns);
            }
            else
            {
                _vaultFusionBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            }

            // Section 3: Direct Market Sell Box (HDV 1264)
            if (_vaultMarketEnabled && _flags.UnifiedMarket)
            {
                _vaultSellBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);

                var sellHdrRow = new VisualElement();
                sellHdrRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                sellHdrRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                sellHdrRow.style.alignItems = new StyleEnum<Align>(Align.Center);
                sellHdrRow.Add(NativeUiHelper.MakeSectionHeader(LocalizationService.T("dofus_qol.vault.sell_title"), NativeUiHelper.AccentGold, 14f));
                sellHdrRow.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.vault.sell_slots", _runeHouseMyListings, _runeHouseMaxListings), 12f, true, NativeUiHelper.MutedText));
                _vaultSellInfoBox.Add(sellHdrRow);

                var lotRow = new VisualElement();
                lotRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                lotRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                lotRow.style.marginTop = new StyleLength(6f);

                for (int i = 0; i < _runeHouseLots.Count; i++)
                {
                    int lotQty = _runeHouseLots[i];
                    bool enabled = selected.Quantity >= lotQty;
                    bool active = _selectedSellLot == lotQty;
                    long low = i < selected.LowestPrices.Count ? selected.LowestPrices[i] : 0;
                    string txt = low > 0 ? $"x{lotQty} ({LocalizationService.FormatNumber(low)} k)" : $"x{lotQty}";
                    int capturedLot = lotQty;

                    var lotBtn = NativeUiHelper.MakeSegmentedOption(() =>
                    {
                        _selectedSellLot = capturedLot;
                        long sug = GetSuggestedVaultSellPrice();
                        if (sug > 0)
                        {
                            _sellPriceText = sug.ToString();
                            try { _sellPriceInput?.SetValueWithoutNotify(_sellPriceText); } catch { }
                            if (_sellPriceInput != null) _sellPriceInput.text = _sellPriceText;
                        }
                        RenderVaultActionPane();
                    }, txt, active, enabled, 12f, NativeUiHelper.AccentEmerald);
                    lotBtn.style.marginRight = new StyleLength(6f);
                    lotBtn.style.marginBottom = new StyleLength(3f);
                    lotRow.Add(lotBtn);
                }
                _vaultSellInfoBox.Add(lotRow);
                UpdateVaultSellTaxPreview();
            }
            else
            {
                _vaultSellBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            }
        }

        private void UpdateVaultSellTaxPreview()
        {
            if (_sellTaxLabel == null) return;
            string raw = !string.IsNullOrWhiteSpace(_sellPriceInput?.text) ? _sellPriceInput.text : _sellPriceText;
            if (!MultiHeroInventoryView.TryParseKamasAmount(raw, out long price) || price <= 0)
            {
                _sellTaxLabel.text = LocalizationService.T("dofus_qol.market.tax_label", 0);
                return;
            }
            long tax = _runeHouseTax <= 0f ? 0 : (long)Math.Max(Math.Round((double)((float)price * _runeHouseTax / 100f), MidpointRounding.ToEven), 1.0);
            _sellTaxLabel.text = $"{LocalizationService.T("dofus_qol.market.tax_label", LocalizationService.FormatNumber(tax))} · {LocalizationService.T("dofus_qol.inv.kamas", LocalizationService.FormatNumber(_leaderKamas))}";
        }

        private void RenderBagRunesList()
        {
            if (_bagRunesSection == null || _bagRunesHeaderRow == null || _bagRunesScroll == null) return;
            _bagRunesHeaderRow.Clear();
            _bagRunesScroll.contentContainer.Clear();
            _bagRunesScroll.Clear();

            if (_bagRunes.Count == 0)
            {
                _bagRunesSection.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return;
            }

            _bagRunesSection.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            _bagRunesHeaderRow.Add(NativeUiHelper.MakeSectionHeader(
                LocalizationService.T("dofus_qol.vault.bag_runes_title", _bagRunes.Count),
                NativeUiHelper.AccentGold,
                13f));

            var toggleBtn = NativeUiHelper.MakeSecondaryButton(() =>
            {
                _bagRunesExpanded = !_bagRunesExpanded;
                RenderBagRunesList();
            }, LocalizationService.T(_bagRunesExpanded ? "dofus_qol.vault.bag_toggle_hide" : "dofus_qol.vault.bag_toggle_show", _bagRunes.Count), true, 12f);
            toggleBtn.style.paddingLeft = toggleBtn.style.paddingRight = new StyleLength(8f);
            toggleBtn.style.paddingTop = toggleBtn.style.paddingBottom = new StyleLength(3f);
            _bagRunesHeaderRow.Add(toggleBtn);

            _bagRunesScroll.style.display = new StyleEnum<DisplayStyle>(_bagRunesExpanded ? DisplayStyle.Flex : DisplayStyle.None);
            if (!_bagRunesExpanded) return;

            foreach (var b in _bagRunes)
            {
                var row = new VisualElement();
                row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                row.style.alignItems = new StyleEnum<Align>(Align.Center);
                row.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                row.style.paddingLeft = row.style.paddingRight = new StyleLength(8f);
                row.style.paddingTop = row.style.paddingBottom = new StyleLength(5f);
                row.style.marginBottom = new StyleLength(4f);
                row.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
                NativeUiHelper.Round(row, 4f);
                NativeUiHelper.SetBorder(row, 1f, NativeUiHelper.BorderSubtle);

                var left = new VisualElement();
                left.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                left.style.alignItems = new StyleEnum<Align>(Align.Center);
                left.style.flexGrow = new StyleFloat(1f);

                var tile = NativeUiHelper.IconTile(b.IconId, 30f);
                tile.style.marginRight = new StyleLength(8f);
                left.Add(tile);

                var lbl = NativeUiHelper.Label($"{b.CharacterName} · {b.Name} x{LocalizationService.FormatNumber(b.Quantity)}", 13f, false);
                left.Add(lbl);
                row.Add(left);

                long charId = b.CharacterId;
                long uid = b.Uid;
                int qty = b.Quantity;
                var depBtn = NativeUiHelper.MakeSecondaryButton(
                    () => ExecuteDepositSingle(charId, uid, qty),
                    LocalizationService.T("dofus_qol.vault.deposit_btn"),
                    !_busy,
                    12f);
                depBtn.style.paddingTop = depBtn.style.paddingBottom = new StyleLength(4f);
                row.Add(depBtn);

                _bagRunesScroll.Add(row);
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // SERVER REQUESTS
        // ─────────────────────────────────────────────────────────────────────────────

        private void LoadCrusherState()
        {
            if (_busy || !_flags.ItemCrusher) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("crusher/state");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    _lastHttpCode = code;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        ApplyCrusherState(b);
                        RenderCrushHeroBar();
                        RenderCrushActionRow();
                        RenderCrushItemsList();
                        RenderFocusAndDestination();
                        if (_selectedCrush.Count > 0)
                            RequestCrushPreview();
                        else
                            RenderPreviewPane();
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }
                    RefreshHeaderStatus();
                });
            });
        }

        private void ApplyCrusherState(JsonElement b)
        {
            if (b.TryGetProperty("flags", out var fEl))
                _flags.UpdateFromJson(fEl);

            ReadMembers(b);

            _crushItems.Clear();
            var liveKeys = new HashSet<(long, long)>();
            if (b.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var it in arr.EnumerateArray())
                {
                    long charId = Long(it, "characterId");
                    long uid = Long(it, "uid");
                    int gid = Int(it, "gid");
                    var (name, iconId) = NativeUiHelper.ItemOf(gid);
                    var entry = new CrushableItem
                    {
                        CharacterId = charId,
                        CharacterName = Str(it, "characterName"),
                        Uid = uid,
                        Gid = gid,
                        Name = string.IsNullOrEmpty(name) ? ("#" + gid) : name,
                        IconId = iconId,
                        Quantity = Int(it, "quantity"),
                        Level = Int(it, "level"),
                        UnitWeight = Int(it, "unitWeight"),
                        CoefficientPercent = Double(it, "coefficientPercent"),
                        Effects = it.TryGetProperty("effects", out var effEl) ? effEl.Clone() : (JsonElement?)null
                    };
                    if (it.TryGetProperty("focusEffects", out var fArr) && fArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var fe in fArr.EnumerateArray())
                        {
                            int eid = Int(fe, "effectId");
                            int rgid = Int(fe, "baseRuneGid");
                            if (eid > 0 && rgid > 0)
                                entry.FocusEffects.Add((eid, rgid));
                        }
                    }
                    _crushItems.Add(entry);
                    liveKeys.Add((charId, uid));
                }
            }

            _selectedCrush.IntersectWith(liveKeys);
            if (_selectedCrush.Count == 0)
                _previewData = null;
        }

        private void RequestCrushPreview()
        {
            if (_selectedCrush.Count == 0 || !_flags.ItemCrusher)
            {
                _previewData = null;
                RenderFocusAndDestination();
                RenderPreviewPane();
                return;
            }

            var payloadItems = _selectedCrush
                .Select(k => new Dictionary<string, object> { ["characterId"] = k.CharId, ["uid"] = k.Uid })
                .ToList();
            int focus = _focusEffectId;

            RenderFocusAndDestination();
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("crusher/preview", new Dictionary<string, object>
                {
                    ["items"] = payloadItems,
                    ["focusEffectId"] = focus
                });
                _api.EnqueueUnity(() =>
                {
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _previewData = b.Clone();
                        RenderPreviewPane();
                    }
                });
            });
        }

        private void ExecuteCrush()
        {
            if (_busy || _selectedCrush.Count == 0 || !_flags.ItemCrusher) return;
            _busy = true;
            RenderPreviewPane();

            var payloadItems = _selectedCrush
                .Select(k => new Dictionary<string, object> { ["characterId"] = k.CharId, ["uid"] = k.Uid })
                .ToList();
            int focus = _focusEffectId;
            bool toVault = _crushToVault && _flags.RuneVault;
            long receiver = _bagReceiverCharId;

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("crusher/execute", new Dictionary<string, object>
                {
                    ["items"] = payloadItems,
                    ["focusEffectId"] = focus,
                    ["toVault"] = toVault,
                    ["bagReceiverCharacterId"] = receiver
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        _lastCrushResult = b.Clone();
                        _selectedCrush.Clear();
                        _focusEffectId = 0;
                        _previewData = null;
                        if (b.TryGetProperty("messageKey", out _))
                            SetFeedback(LocalizationService.FormatServerMessage(b), false);
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }
                    else
                    {
                        SetFeedback(LocalizationService.T("dofus_qol.server_error", code), true);
                    }
                    LoadCrusherState();
                });
            });
        }

        private void LoadVaultState()
        {
            if (_busy || !_flags.RuneVault) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("vault/state");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    _lastHttpCode = code;
                    if (_root == null) return;
                    if (code == 200 && body is JsonElement b)
                    {
                        ApplyVaultState(b);
                        RenderVaultTopActions();
                        RenderVaultFilterRow();
                        RenderVaultBatchFuseBar();
                        RenderVaultRunesList();
                        RenderVaultActionPane();
                        RenderBagRunesList();
                    }
                    else if (body is JsonElement err && err.TryGetProperty("messageKey", out _))
                    {
                        SetFeedback(LocalizationService.FormatServerMessage(err), true);
                    }
                    RefreshHeaderStatus();
                });
            });
        }

        private void ApplyVaultState(JsonElement b)
        {
            if (b.TryGetProperty("flags", out var fEl))
                _flags.UpdateFromJson(fEl);

            ReadMembers(b);
            _vaultMarketEnabled = Bool(b, "marketEnabled");
            _leaderKamas = Long(b, "leaderKamas");
            _bankKamas = Long(b, "bankKamas");

            if (b.TryGetProperty("house", out var hEl) && hEl.ValueKind == JsonValueKind.Object)
            {
                _runeHouseTax = hEl.TryGetProperty("taxPercentage", out var tp) && tp.TryGetDouble(out double td) ? (float)td : 2f;
                _runeHouseMyListings = Int(hEl, "myListingCount");
                _runeHouseMaxListings = Int(hEl, "maxListings");
                if (hEl.TryGetProperty("lots", out var lArr) && lArr.ValueKind == JsonValueKind.Array)
                    _runeHouseLots = lArr.EnumerateArray().Select(x => x.GetInt32()).ToList();
            }

            _vaultRunes.Clear();
            if (b.TryGetProperty("runes", out var rArr) && rArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in rArr.EnumerateArray())
                {
                    int gid = Int(r, "gid");
                    var (name, iconId) = NativeUiHelper.ItemOf(gid);
                    var entry = new VaultRuneEntry
                    {
                        Gid = gid,
                        Name = string.IsNullOrEmpty(name) ? ("#" + gid) : name,
                        IconId = iconId,
                        Quantity = Long(r, "quantity"),
                        IsTranscendence = Bool(r, "isTranscendence"),
                        UnitWeight = Int(r, "unitWeight"),
                        AvgPrice = Long(r, "avgPrice"),
                        CanFuse = Bool(r, "canFuse"),
                        FuseTargetGid = Int(r, "fuseTargetGid"),
                        FuseRequiredQty = Int(r, "fuseRequiredQty"),
                        MaxFusions = Long(r, "maxFusions")
                    };
                    if (r.TryGetProperty("lowestPrices", out var lp) && lp.ValueKind == JsonValueKind.Array)
                        entry.LowestPrices.AddRange(lp.EnumerateArray().Select(x => x.GetInt64()));
                    if (r.TryGetProperty("suggestedPrices", out var sp) && sp.ValueKind == JsonValueKind.Array)
                        entry.SuggestedPrices.AddRange(sp.EnumerateArray().Select(x => x.GetInt64()));
                    _vaultRunes.Add(entry);
                }
            }

            if (_selectedVaultRuneGid != 0 && !_vaultRunes.Any(r => r.Gid == _selectedVaultRuneGid))
                _selectedVaultRuneGid = 0;

            var validFusable = new HashSet<int>(_vaultRunes.Where(r => r.CanFuse && r.MaxFusions > 0).Select(r => r.Gid));
            _selectedFuseGids.IntersectWith(validFusable);

            _bagRunes.Clear();
            if (b.TryGetProperty("bagRunes", out var bArr) && bArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var br in bArr.EnumerateArray())
                {
                    int gid = Int(br, "gid");
                    var (name, iconId) = NativeUiHelper.ItemOf(gid);
                    _bagRunes.Add(new BagRuneEntry
                    {
                        CharacterId = Long(br, "characterId"),
                        CharacterName = Str(br, "characterName"),
                        Uid = Long(br, "uid"),
                        Gid = gid,
                        Name = string.IsNullOrEmpty(name) ? ("#" + gid) : name,
                        IconId = iconId,
                        Quantity = Int(br, "quantity"),
                        IsTranscendence = Bool(br, "isTranscendence"),
                        UnitWeight = Int(br, "unitWeight")
                    });
                }
            }
        }

        private void ExecuteDepositSingle(long charId, long uid, int quantity)
        {
            if (_busy || !_flags.RuneVault) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("vault/deposit", new Dictionary<string, object>
                {
                    ["characterId"] = charId,
                    ["objectUid"] = uid,
                    ["quantity"] = quantity
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadVaultState();
                });
            });
        }

        private void ExecuteDepositAll()
        {
            if (_busy || !_flags.RuneVault) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("vault/deposit-all");
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadVaultState();
                });
            });
        }

        private void ExecuteWithdraw(int runeGid, long quantity)
        {
            if (_busy || !_flags.RuneVault || _withdrawCharId <= 0) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("vault/withdraw", new Dictionary<string, object>
                {
                    ["targetCharacterId"] = _withdrawCharId,
                    ["runeGid"] = runeGid,
                    ["quantity"] = quantity
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadVaultState();
                });
            });
        }

        private void ExecuteFuse(int sourceGid, long count)
        {
            if (_busy || !_flags.RuneVault) return;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("vault/fuse", new Dictionary<string, object>
                {
                    ["sourceGid"] = sourceGid,
                    ["count"] = count
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadVaultState();
                });
            });
        }

        private void ExecuteFuseBatch(List<int> sourceGids)
        {
            if (_busy || !_flags.RuneVault) return;
            _busy = true;
            RenderVaultBatchFuseBar();
            Dictionary<string, object> payload = sourceGids != null && sourceGids.Count > 0
                ? new Dictionary<string, object> { ["sourceGids"] = sourceGids }
                : null;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("vault/fuse-all", payload);
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (code == 200)
                        _selectedFuseGids.Clear();
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadVaultState();
                });
            });
        }

        private void ExecuteSellFromVault()
        {
            if (_busy || !_flags.RuneVault || !_flags.UnifiedMarket || _selectedVaultRuneGid <= 0) return;

            string raw = !string.IsNullOrWhiteSpace(_sellPriceInput?.text) ? _sellPriceInput.text : _sellPriceText;
            if (!MultiHeroInventoryView.TryParseKamasAmount(raw, out long price) || price <= 0)
            {
                SetFeedback(LocalizationService.T("dofus_qol.error.invalid_request"), true);
                return;
            }

            int lot = _selectedSellLot > 0 ? _selectedSellLot : 1;
            int gid = _selectedVaultRuneGid;
            _busy = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("vault/sell", new Dictionary<string, object>
                {
                    ["runeGid"] = gid,
                    ["lot"] = lot,
                    ["price"] = price
                });
                _api.EnqueueUnity(() =>
                {
                    _busy = false;
                    if (_root == null) return;
                    if (body is JsonElement b && b.TryGetProperty("messageKey", out _))
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    LoadVaultState();
                });
            });
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // HELPERS & TOOLTIP
        // ─────────────────────────────────────────────────────────────────────────────

        private void ReadMembers(JsonElement b)
        {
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
                        PodsCarried = Long(m, "podsCarried"),
                        PodsCapacity = Long(m, "podsCapacity")
                    });
                }
            }

            if (_members.Count > 0)
            {
                if (!_members.Any(m => m.CharacterId == _bagReceiverCharId))
                    _bagReceiverCharId = _members[0].CharacterId;
                if (!_members.Any(m => m.CharacterId == _withdrawCharId))
                    _withdrawCharId = _members[0].CharacterId;
            }
        }

        private int PickDefaultVaultLot(VaultRuneEntry entry)
        {
            int first = _runeHouseLots.Count > 0 ? _runeHouseLots[0] : 1;
            foreach (int l in _runeHouseLots)
            {
                if (entry.Quantity >= l)
                    return l;
            }
            return first;
        }

        private long GetSuggestedVaultSellPrice()
        {
            var entry = _vaultRunes.FirstOrDefault(r => r.Gid == _selectedVaultRuneGid);
            if (entry == null) return 0;
            int idx = _runeHouseLots.IndexOf(_selectedSellLot);
            return idx >= 0 && idx < entry.SuggestedPrices.Count ? entry.SuggestedPrices[idx] : 0;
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

            return root;
        }

        private void ShowInfoTooltip(VisualElement anchor, string title, string body)
        {
            try
            {
                var root = EnsureTooltipBoxCreated();
                if (root == null) return;

                _tooltipTitle.text = title ?? "";
                _tooltipSubtitle.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _tooltipEffectsBox.Clear();
                _tooltipEffectsBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _tooltipDesc.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                _tooltipDesc.text = body ?? "";
                _tooltipFooterBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);

                _tooltipAnchorRect = anchor.worldBound;
                _tooltipBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                NativeUiHelper.ClampOverlayToViewport(_tooltipBox, _tooltipAnchorRect, root, 12f);
                _tooltipBox.BringToFront();
            }
            catch { }
        }

        private void ShowSimpleItemTooltip(VisualElement anchor, int gid, JsonElement? effects, int quantity, int unitWeight)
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

        private static double Double(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double val) ? val : 0.0;

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
    }
}
