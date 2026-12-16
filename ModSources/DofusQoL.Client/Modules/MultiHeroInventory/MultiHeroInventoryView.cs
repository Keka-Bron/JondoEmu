using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DofusQoL.Client.Core;
using Il2CppCore.UILogic.Components;
using Il2CppInterop.Runtime;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Modules.MultiHeroInventory
{
    internal sealed class MultiHeroInventoryView : IQoLModuleView
    {
        private sealed class PaneState
        {
            public bool IsLeft { get; init; }
            public long CharacterId { get; set; }
            public long SendTargetCharId { get; set; }
            public string Category { get; set; } = "all";
            public string SearchText { get; set; } = "";
            public string KamasAmountText { get; set; } = "";
            public int SelectedQuantity { get; set; } // 0 = All
            public bool LockModeActive { get; set; }
            public bool SelectModeActive { get; set; }
            public long LastAnchorUid { get; set; }
            public long FocusedItemUid { get; set; }
            public VisualElement FocusedSlotElement { get; set; }
            public UnityEngine.Color FocusedSlotRestBorder { get; set; }
            public float FocusedSlotRestWidth { get; set; }
            public long LastClickUid { get; set; }
            public float LastClickTime { get; set; }
            public HashSet<long> SelectedUids { get; } = new HashSet<long>();
            public List<long> OrderedSelectableBagUids { get; } = new List<long>();
            public InventoryActionBar ActionBar { get; } = new InventoryActionBar();

            // Persistent UI elements (kept alive across polls so TextFields never lose focus)
            public VisualElement Container { get; set; }
            public DofusLabel SideTagLabel { get; set; }
            public DofusLabel TitleLabel { get; set; }
            public DofusLabel PodsLabel { get; set; }
            public VisualElement PodsFill { get; set; }
            public VisualElement KamasRow { get; set; }
            public DofusTextField KamasInput { get; set; }
            public VisualElement KamasSendBtn { get; set; }
            public DofusLabel KamasSendLabel { get; set; }
            public VisualElement CategoryBarHost { get; set; }
            public DofusTextField SearchInput { get; set; }
            public VisualElement ActionBarHost { get; set; }
            public ScrollView ItemsScroll { get; set; }
            public long KamasTargetCharId { get; set; }
            public UnityEngine.Color BaseBorder { get; set; }
            public bool IsFocusedBorder { get; set; }
        }

        private static readonly UnityEngine.Color SelectionCyan = new UnityEngine.Color(0.30f, 0.80f, 0.95f, 1f);
        private static readonly UnityEngine.Color SelectionBg = new UnityEngine.Color(0.11f, 0.24f, 0.34f, 0.98f);
        private static readonly UnityEngine.Color PaneBg = new UnityEngine.Color(0.065f, 0.085f, 0.12f, 0.96f);

        private readonly QoLApiClient _api;
        private readonly FeatureFlagsState _flags;
        private readonly ItemDragController _drag;

        private readonly PaneState _leftPane = new PaneState { IsLeft = true };
        private readonly PaneState _rightPane = new PaneState { IsLeft = false };
        private bool _focusedLeft = true;

        private VisualElement _root;
        private ScrollView _teamStrip;
        private VisualElement _panesHost;
        private DofusLabel _messageLabel;
        private DofusLabel _statusLabel;

        private bool? _builtTwoPanesMode;

        private VisualElement _tooltipBox;
        private DofusLabel _tooltipTitle;
        private DofusLabel _tooltipSubtitle;
        private VisualElement _tooltipEffectsBox;
        private DofusLabel _tooltipDesc;
        private VisualElement _tooltipFooterBox;
        private DofusLabel _tooltipFooter;
        private UnityEngine.Rect _tooltipAnchorRect;

        private JsonElement? _state;
        private string _lastStateRaw;
        private int _lastHttpCode = -1;
        private bool _polling;
        private float _nextPoll;
        private string _feedbackText = "";
        private bool _feedbackIsError;

        public string Id => "multi_hero_inventory";
        public string TitleKey => "dofus_qol.tab.inventory";
        public bool IsDragActive => _drag.IsDragging;

        public MultiHeroInventoryView(QoLApiClient api, FeatureFlagsState flags)
        {
            _api = api;
            _flags = flags;
            _drag = new ItemDragController(
                isDragAllowed: () => _flags.MultiHeroInventory,
                getQuantityToMove: () => GetActivePane().SelectedQuantity,
                resolveDraggedUids: ResolveDraggedUids,
                onDropItems: (fromCharId, toCharId, uids, qty) =>
                {
                    if (uids.Count <= 1)
                        MoveItem(fromCharId, toCharId, uids[0], qty);
                    else
                        MoveItemsBatch(fromCharId, toCharId, uids, qty);
                });
        }

        public bool IsEnabled(FeatureFlagsState flags) => flags.Enabled && flags.MultiHeroInventory;

        public VisualElement BuildContent()
        {
            _builtTwoPanesMode = null;

            _root = new VisualElement();
            _root.style.flexGrow = new StyleFloat(1f);
            _root.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);

            // Top bar: Active Team Strip + Refresh
            var teamBar = new VisualElement();
            teamBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            teamBar.style.alignItems = new StyleEnum<Align>(Align.Center);
            teamBar.style.marginBottom = new StyleLength(8f);
            teamBar.style.flexShrink = new StyleFloat(0f);

            _teamStrip = new ScrollView(ScrollViewMode.Horizontal);
            _teamStrip.style.flexGrow = new StyleFloat(1f);
            teamBar.Add(_teamStrip);

            var refreshBtn = NativeUiHelper.MakeButton(
                () =>
                {
                    _lastStateRaw = null;
                    _nextPoll = 0f;
                    PollState();
                },
                LocalizationService.T("dofus_qol.inv.refresh_btn"),
                NativeUiHelper.CardBg,
                true,
                15f);
            refreshBtn.style.marginLeft = new StyleLength(10f);
            refreshBtn.style.paddingTop = refreshBtn.style.paddingBottom = new StyleLength(12f);
            teamBar.Add(refreshBtn);

            _root.Add(teamBar);

            // Middle: Side-by-side persistent panes host
            _panesHost = new VisualElement();
            _panesHost.style.flexGrow = new StyleFloat(1f);
            _panesHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _root.Add(_panesHost);

            _messageLabel = NativeUiHelper.Label("", 16f, true, NativeUiHelper.MutedText);
            _messageLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _panesHost.Add(_messageLabel);

            // Footer: Live status / localized feedback
            var footer = new VisualElement();
            footer.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            footer.style.alignItems = new StyleEnum<Align>(Align.Center);
            footer.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            footer.style.marginTop = new StyleLength(8f);
            footer.style.minHeight = new StyleLength(30f);
            footer.style.flexShrink = new StyleFloat(0f);

            _statusLabel = NativeUiHelper.Label(LocalizationService.T("dofus_qol.inv.drag_hint"), 15f, true, NativeUiHelper.MutedText);
            footer.Add(_statusLabel);
            _root.Add(footer);

            _nextPoll = 0f;
            Render(forceFull: true);
            PollState();
            return _root;
        }

        public void OnFlagsChanged(FeatureFlagsState flags)
        {
            if (!flags.ItemLock)
            {
                _leftPane.LockModeActive = false;
                _rightPane.LockModeActive = false;
            }
            Render(forceFull: true);
        }

        public void Tick(float unscaledTime)
        {
            if (_root == null || _polling) return;
            if (unscaledTime >= _nextPoll)
            {
                _nextPoll = unscaledTime + 2.5f;
                PollState();
            }
        }

        public void OnWindowClosed()
        {
            _drag.CancelDrag();
            _leftPane.ActionBar.CloseDropdown();
            _rightPane.ActionBar.CloseDropdown();
            HideTooltip();
            _root = null;
            _teamStrip = null;
            _panesHost = null;
            _messageLabel = null;
            _statusLabel = null;
            _builtTwoPanesMode = null;
            ClearPaneUiRefs(_leftPane);
            ClearPaneUiRefs(_rightPane);
        }

        private static void ClearPaneUiRefs(PaneState pane)
        {
            pane.Container = null;
            pane.SideTagLabel = null;
            pane.TitleLabel = null;
            pane.PodsLabel = null;
            pane.PodsFill = null;
            pane.KamasRow = null;
            pane.KamasInput = null;
            pane.KamasSendBtn = null;
            pane.KamasSendLabel = null;
            pane.CategoryBarHost = null;
            pane.SearchInput = null;
            pane.ActionBarHost = null;
            pane.ItemsScroll = null;
            pane.FocusedSlotElement = null;
        }

        private PaneState GetActivePane() => _focusedLeft ? _leftPane : _rightPane;

        private List<long> ResolveDraggedUids(long sourceCharId, long clickedUid)
        {
            var pane = _leftPane.CharacterId == sourceCharId ? _leftPane
                       : (_rightPane.CharacterId == sourceCharId ? _rightPane : null);
            if (pane != null && pane.SelectedUids.Contains(clickedUid) && pane.SelectedUids.Count > 1)
                return pane.SelectedUids.ToList();
            return new List<long> { clickedUid };
        }

        private void PollState()
        {
            if (_polling) return;
            _polling = true;
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("inventory/state");
                _api.EnqueueUnity(() =>
                {
                    _polling = false;
                    _lastHttpCode = code;

                    if (code == 200 && body is JsonElement b)
                    {
                        if (b.TryGetProperty("flags", out var fEl))
                            _flags.UpdateFromJson(fEl);

                        string raw = b.GetRawText();
                        bool sameSnapshot = string.Equals(raw, _lastStateRaw, StringComparison.Ordinal);
                        _lastStateRaw = raw;
                        _state = b;

                        if (sameSnapshot && _builtTwoPanesMode.HasValue)
                            return;
                    }
                    else if (body is JsonElement errBody && errBody.TryGetProperty("messageKey", out _))
                    {
                        _lastStateRaw = null;
                        SetFeedback(LocalizationService.FormatServerMessage(errBody), true);
                    }
                    else
                    {
                        _lastStateRaw = null;
                    }

                    Render(forceFull: false);
                });
            });
        }

        private void Render(bool forceFull)
        {
            if (_root == null) return;
            HideTooltip();

            if (!_flags.Enabled || !_flags.MultiHeroInventory)
            {
                ShowMessageState(LocalizationService.T("dofus_qol.disabled"));
                return;
            }

            if (_lastHttpCode == 0)
            {
                ShowMessageState(LocalizationService.T("dofus_qol.unreachable"));
                return;
            }

            if (!(_state is JsonElement state) || !state.TryGetProperty("members", out var membersEl))
            {
                ShowMessageState(LocalizationService.T("dofus_qol.loading"));
                return;
            }

            var members = membersEl.EnumerateArray().ToList();
            if (members.Count == 0)
            {
                ShowMessageState(LocalizationService.T("dofus_qol.error.not_in_world"));
                return;
            }

            HideMessageState();
            AssignPaneCharacters(members);

            bool twoPanes = members.Count >= 2 && _rightPane.CharacterId > 0;
            EnsurePanesLayout(twoPanes, forceFull);

            var dropTargets = new List<ItemDragController.DropTarget>();
            RenderTeamStrip(members, dropTargets);

            var leftMember = members.First(m => Long(m, "characterId") == _leftPane.CharacterId);
            UpdatePaneInPlace(_leftPane, leftMember, members, twoPanes ? _rightPane.CharacterId : 0, dropTargets);

            if (twoPanes)
            {
                var rightMember = members.First(m => Long(m, "characterId") == _rightPane.CharacterId);
                UpdatePaneInPlace(_rightPane, rightMember, members, _leftPane.CharacterId, dropTargets);
            }

            _drag.SetDropTargets(dropTargets);
            RenderStatusFooter();
        }

        private void AssignPaneCharacters(List<JsonElement> members)
        {
            var ids = members.Select(m => Long(m, "characterId")).ToList();

            if (_leftPane.CharacterId == 0 || !ids.Contains(_leftPane.CharacterId))
            {
                _leftPane.CharacterId = ids[0];
                _leftPane.SelectedUids.Clear();
                _leftPane.LastAnchorUid = 0;
                _leftPane.FocusedItemUid = 0;
                _leftPane.LastClickUid = 0;
            }

            if (ids.Count >= 2)
            {
                if (_rightPane.CharacterId == 0 || !ids.Contains(_rightPane.CharacterId) || _rightPane.CharacterId == _leftPane.CharacterId)
                {
                    _rightPane.CharacterId = ids.First(id => id != _leftPane.CharacterId);
                    _rightPane.SelectedUids.Clear();
                    _rightPane.LastAnchorUid = 0;
                    _rightPane.FocusedItemUid = 0;
                    _rightPane.LastClickUid = 0;
                }
            }
            else
            {
                _rightPane.CharacterId = 0;
                _rightPane.SelectedUids.Clear();
                _rightPane.LastAnchorUid = 0;
                _rightPane.FocusedItemUid = 0;
                _rightPane.LastClickUid = 0;
                _focusedLeft = true;
            }

            PrunePaneSelection(_leftPane, members);
            PrunePaneSelection(_rightPane, members);
        }

        private static void PrunePaneSelection(PaneState pane, List<JsonElement> members)
        {
            if (pane.SelectedUids.Count == 0 && pane.LastAnchorUid == 0 && pane.FocusedItemUid == 0) return;
            var member = members.FirstOrDefault(m => Long(m, "characterId") == pane.CharacterId);
            if (member.ValueKind != JsonValueKind.Object || !member.TryGetProperty("items", out var itemsEl))
            {
                pane.SelectedUids.Clear();
                pane.LastAnchorUid = 0;
                pane.FocusedItemUid = 0;
                return;
            }

            var eligible = new HashSet<long>();
            var allUids = new HashSet<long>();
            foreach (var it in itemsEl.EnumerateArray())
            {
                long uid = Long(it, "uid");
                allUids.Add(uid);
                if (!Bool(it, "isEquipped") && !Bool(it, "locked") && !Bool(it, "characterBound"))
                    eligible.Add(uid);
            }
            pane.SelectedUids.IntersectWith(eligible);
            if (pane.LastAnchorUid != 0 && !eligible.Contains(pane.LastAnchorUid))
                pane.LastAnchorUid = 0;
            if (pane.FocusedItemUid != 0 && !allUids.Contains(pane.FocusedItemUid))
                pane.FocusedItemUid = 0;
        }

        private void ShowMessageState(string text)
        {
            _teamStrip?.Clear();
            if (_panesHost != null)
            {
                if (_leftPane.Container != null) _leftPane.Container.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                if (_rightPane.Container != null) _rightPane.Container.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                if (_messageLabel != null)
                {
                    _messageLabel.text = text;
                    _messageLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                }
            }
            RenderStatusFooter();
        }

        private void HideMessageState()
        {
            if (_messageLabel != null)
                _messageLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        private void EnsurePanesLayout(bool twoPanes, bool forceRebuild)
        {
            if (!forceRebuild && _builtTwoPanesMode == twoPanes && _leftPane.Container != null
                && (!twoPanes || _rightPane.Container != null))
            {
                _leftPane.Container.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                if (_rightPane.Container != null)
                    _rightPane.Container.style.display = new StyleEnum<DisplayStyle>(twoPanes ? DisplayStyle.Flex : DisplayStyle.None);
                return;
            }

            _builtTwoPanesMode = twoPanes;
            _panesHost.Clear();
            ClearPaneUiRefs(_leftPane);
            ClearPaneUiRefs(_rightPane);

            _messageLabel = NativeUiHelper.Label("", 16f, true, NativeUiHelper.MutedText);
            _messageLabel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _panesHost.Add(_messageLabel);

            _panesHost.Add(BuildPersistentPane(_leftPane));

            if (twoPanes)
            {
                var sep = new VisualElement();
                sep.style.width = new StyleLength(2f);
                sep.style.marginLeft = sep.style.marginRight = new StyleLength(10f);
                sep.style.backgroundColor = new StyleColor(NativeUiHelper.BorderSubtle);
                _panesHost.Add(sep);

                _panesHost.Add(BuildPersistentPane(_rightPane));
            }
        }

        private VisualElement BuildPersistentPane(PaneState pane)
        {
            var paneBox = new VisualElement();
            paneBox.style.flexGrow = new StyleFloat(1f);
            paneBox.style.flexBasis = new StyleLength(0f);
            paneBox.style.backgroundColor = new StyleColor(PaneBg);
            paneBox.style.paddingLeft = paneBox.style.paddingRight = new StyleLength(10f);
            paneBox.style.paddingTop = paneBox.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(paneBox, 5f);
            NativeUiHelper.SetBorder(paneBox, 1f, NativeUiHelper.BorderSubtle);

            paneBox.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                new Action<PointerDownEvent>(_ =>
                {
                    if (_focusedLeft != pane.IsLeft)
                    {
                        _focusedLeft = pane.IsLeft;
                        UpdatePaneFocusBorder(_leftPane);
                        UpdatePaneFocusBorder(_rightPane);
                    }
                })), TrickleDown.TrickleDown);

            pane.Container = paneBox;

            // 1. Persistent Header (Labels + KamasInput never destroyed during polling!)
            var header = new VisualElement();
            header.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            header.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            header.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            header.style.alignItems = new StyleEnum<Align>(Align.Center);
            header.style.paddingLeft = header.style.paddingRight = new StyleLength(12f);
            header.style.paddingTop = header.style.paddingBottom = new StyleLength(8f);
            header.style.marginBottom = new StyleLength(6f);
            header.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            header.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.Round(header, 4f);
            NativeUiHelper.SetBorder(header, 1f, NativeUiHelper.BorderSubtle);

            var infoCol = new VisualElement();
            infoCol.style.flexGrow = new StyleFloat(1f);
            infoCol.style.marginRight = new StyleLength(10f);

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            titleRow.style.alignItems = new StyleEnum<Align>(Align.Center);

            var paneAccent = pane.IsLeft ? NativeUiHelper.AccentEmerald : NativeUiHelper.AccentBlue;
            pane.SideTagLabel = NativeUiHelper.Label("", 13f, true, paneAccent);
            pane.SideTagLabel.style.marginRight = new StyleLength(7f);
            titleRow.Add(pane.SideTagLabel);

            pane.TitleLabel = NativeUiHelper.Label("", 17f, true);
            titleRow.Add(pane.TitleLabel);
            infoCol.Add(titleRow);

            pane.PodsLabel = NativeUiHelper.Label("", 14f, false, NativeUiHelper.MutedText);
            pane.PodsLabel.style.marginTop = new StyleLength(3f);
            infoCol.Add(pane.PodsLabel);

            var (podsBar, podsFill) = BuildPodsBarWithFill(9f);
            pane.PodsFill = podsFill;
            infoCol.Add(podsBar);
            header.Add(infoCol);

            pane.KamasRow = new VisualElement();
            pane.KamasRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            pane.KamasRow.style.alignItems = new StyleEnum<Align>(Align.Center);

            pane.KamasInput = new DofusTextField();
            pane.KamasInput.maxLength = 12;
            pane.KamasInput.placeholder = LocalizationService.T("dofus_qol.inv.kamas_amount_placeholder");
            pane.KamasInput.text = pane.KamasAmountText;
            pane.KamasInput.style.width = new StyleLength(125f);
            pane.KamasInput.style.marginRight = new StyleLength(6f);
            NativeUiHelper.StyleTextField(pane.KamasInput, 15f, 36f);
            pane.KamasInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e => pane.KamasAmountText = e.newValue ?? "")));
            pane.KamasRow.Add(pane.KamasInput);

            pane.KamasSendBtn = NativeUiHelper.MakeButton(() =>
            {
                string rawAmount = !string.IsNullOrWhiteSpace(pane.KamasInput?.text)
                    ? pane.KamasInput.text
                    : (pane.KamasAmountText ?? "");
                if (TryParseKamasAmount(rawAmount, out long amt) && amt > 0
                    && pane.KamasTargetCharId > 0 && pane.CharacterId > 0 && pane.CharacterId != pane.KamasTargetCharId)
                {
                    pane.KamasAmountText = "";
                    try { pane.KamasInput?.SetValueWithoutNotify(""); } catch { }
                    if (pane.KamasInput != null) pane.KamasInput.text = "";
                    MoveKamas(pane.CharacterId, pane.KamasTargetCharId, amt);
                }
                else
                {
                    SetFeedback(LocalizationService.T("dofus_qol.error.invalid_request"), true);
                }
            }, LocalizationService.T("dofus_qol.inv.kamas_send_btn"),
                new UnityEngine.Color(0.38f, 0.30f, 0.08f, 1f), true, 14f);
            pane.KamasSendLabel = pane.KamasSendBtn.Q<DofusLabel>();
            pane.KamasRow.Add(pane.KamasSendBtn);
            header.Add(pane.KamasRow);

            paneBox.Add(header);

            // 2. Category bar + Persistent SearchInput
            var catRow = new VisualElement();
            catRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            catRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            catRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            catRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            catRow.style.marginBottom = new StyleLength(6f);
            catRow.style.flexShrink = new StyleFloat(0f);

            pane.CategoryBarHost = new VisualElement();
            pane.CategoryBarHost.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            pane.CategoryBarHost.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            catRow.Add(pane.CategoryBarHost);

            pane.SearchInput = new DofusTextField();
            pane.SearchInput.maxLength = 40;
            pane.SearchInput.placeholder = LocalizationService.T("dofus_qol.inv.search_placeholder");
            pane.SearchInput.text = pane.SearchText;
            pane.SearchInput.style.width = new StyleLength(200f);
            NativeUiHelper.StyleTextField(pane.SearchInput, 15f, 36f);
            pane.SearchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                new Action<ChangeEvent<string>>(e =>
                {
                    pane.SearchText = e.newValue ?? "";
                    RefreshSinglePaneItemsOnly(pane);
                })));
            catRow.Add(pane.SearchInput);
            paneBox.Add(catRow);

            // 3. Action bar host
            pane.ActionBarHost = new VisualElement();
            pane.ActionBarHost.style.flexShrink = new StyleFloat(0f);
            pane.ActionBarHost.style.overflow = new StyleEnum<Overflow>(Overflow.Visible);
            paneBox.Add(pane.ActionBarHost);

            // 4. Items scroll area
            pane.ItemsScroll = new ScrollView(ScrollViewMode.Vertical);
            pane.ItemsScroll.style.flexGrow = new StyleFloat(1f);
            pane.ItemsScroll.style.minHeight = new StyleLength(0f);
            pane.ItemsScroll.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.05f, 0.07f, 0.10f, 0.94f));
            pane.ItemsScroll.style.paddingLeft = pane.ItemsScroll.style.paddingRight = new StyleLength(8f);
            pane.ItemsScroll.style.paddingTop = pane.ItemsScroll.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(pane.ItemsScroll, 4f);
            NativeUiHelper.SetBorder(pane.ItemsScroll, 1f, NativeUiHelper.BorderSubtle);
            paneBox.Add(pane.ItemsScroll);

            return paneBox;
        }

        private void UpdatePaneFocusBorder(PaneState pane)
        {
            if (pane?.Container == null) return;
            bool isFocused = (_focusedLeft && pane.IsLeft) || (!_focusedLeft && !pane.IsLeft);
            pane.IsFocusedBorder = isFocused;
            var border = isFocused ? (pane.IsLeft ? NativeUiHelper.AccentEmerald : NativeUiHelper.AccentBlue) : NativeUiHelper.BorderSubtle;
            pane.BaseBorder = border;
            NativeUiHelper.SetBorder(pane.Container, isFocused ? 1.5f : 1f, border);
        }

        private void UpdatePaneInPlace(
            PaneState pane,
            JsonElement member,
            List<JsonElement> members,
            long oppositeCharId,
            List<ItemDragController.DropTarget> dropTargets)
        {
            long charId = Long(member, "characterId");
            string name = Str(member, "name");
            int level = Int(member, "level");
            bool inFight = Bool(member, "inFight");
            long kamas = Long(member, "kamas");
            long carried = Long(member, "podsCarried");
            long capacity = Long(member, "podsCapacity");
            float pct = capacity > 0 ? Math.Clamp((float)carried / capacity, 0f, 1f) : 0f;

            var otherChoices = members
                .Where(m => Long(m, "characterId") != charId)
                .Select(m => new TeamMemberChoice
                {
                    CharacterId = Long(m, "characterId"),
                    Name = Str(m, "name"),
                    IsMaster = Bool(m, "isMaster")
                })
                .ToList();

            if (otherChoices.Count == 0)
                pane.SendTargetCharId = 0;
            else if (!otherChoices.Any(c => c.CharacterId == pane.SendTargetCharId))
                pane.SendTargetCharId = (oppositeCharId > 0 && otherChoices.Any(c => c.CharacterId == oppositeCharId))
                    ? oppositeCharId
                    : otherChoices[0].CharacterId;

            UpdatePaneFocusBorder(pane);

            // Update header labels in-place (KamasInput is untouched!)
            if (pane.SideTagLabel != null)
            {
                pane.SideTagLabel.style.display = new StyleEnum<DisplayStyle>(members.Count >= 2 ? DisplayStyle.Flex : DisplayStyle.None);
                pane.SideTagLabel.text = LocalizationService.T(pane.IsLeft ? "dofus_qol.inv.panel_left_badge" : "dofus_qol.inv.panel_right_badge");
            }

            if (pane.TitleLabel != null)
                pane.TitleLabel.text = $"{name} ({level})  ·  {LocalizationService.T("dofus_qol.inv.kamas", LocalizationService.FormatNumber(kamas))}";

            if (pane.PodsLabel != null)
                pane.PodsLabel.text = LocalizationService.T("dofus_qol.inv.pods_label", LocalizationService.FormatNumber(carried), LocalizationService.FormatNumber(capacity));

            if (pane.PodsFill != null)
            {
                pane.PodsFill.style.width = new StyleLength(new Length(Math.Clamp(pct, 0f, 1f) * 100f, LengthUnit.Percent));
                pane.PodsFill.style.backgroundColor = new StyleColor(pct >= 0.95f
                    ? NativeUiHelper.AccentCrimson
                    : (pct >= 0.75f ? NativeUiHelper.AccentAmber : NativeUiHelper.AccentEmerald));
            }

            if (pane.KamasRow != null)
            {
                if (otherChoices.Count > 0)
                {
                    pane.KamasRow.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                    long kamasTargetId = oppositeCharId > 0 && otherChoices.Any(c => c.CharacterId == oppositeCharId)
                        ? oppositeCharId
                        : otherChoices[0].CharacterId;
                    pane.KamasTargetCharId = kamasTargetId;
                    string kamasTargetName = otherChoices.First(c => c.CharacterId == kamasTargetId).Name;
                    if (pane.KamasSendLabel != null)
                        pane.KamasSendLabel.text = $"{LocalizationService.T("dofus_qol.inv.kamas_send_btn")} ({kamasTargetName})";
                }
                else
                {
                    pane.KamasTargetCharId = 0;
                    pane.KamasRow.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }
            }

            RenderPaneCategories(pane, member, oppositeCharId);
            RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
            RenderPaneItems(pane, member, oppositeCharId, otherChoices);

            dropTargets.Add(new ItemDragController.DropTarget
            {
                CharacterId = charId,
                Element = pane.Container,
                InFight = inFight,
                OnHighlight = highlighted =>
                {
                    pane.Container.style.backgroundColor = new StyleColor(highlighted
                        ? new UnityEngine.Color(0.09f, 0.18f, 0.16f, 0.98f)
                        : PaneBg);
                    NativeUiHelper.SetBorder(pane.Container,
                        highlighted ? 2f : (pane.IsFocusedBorder ? 1.5f : 1f),
                        highlighted ? NativeUiHelper.AccentEmerald : pane.BaseBorder);
                }
            });
        }

        private void RenderPaneCategories(PaneState pane, JsonElement member, long oppositeCharId)
        {
            if (pane.CategoryBarHost == null) return;
            pane.CategoryBarHost.Clear();

            var paneAccent = pane.IsLeft ? NativeUiHelper.AccentEmerald : NativeUiHelper.AccentBlue;
            foreach (string cat in new[] { "all", "equipped", "equipment", "consumables", "resources", "cosmetics", "quest" })
            {
                bool active = pane.Category == cat;
                string captured = cat;
                var btn = NativeUiHelper.MakeButton(
                    () =>
                    {
                        pane.Category = captured;
                        RenderPaneCategories(pane, member, oppositeCharId);
                        RefreshSinglePaneItemsOnly(pane);
                    },
                    LocalizationService.T("dofus_qol.inv.cat." + cat),
                    active ? NativeUiHelper.CardSelectedBg : NativeUiHelper.CardBg,
                    true,
                    14f);
                btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(10f);
                btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(5f);
                btn.style.marginRight = new StyleLength(5f);
                btn.style.marginBottom = new StyleLength(4f);
                NativeUiHelper.SetBorder(btn, 1f, active ? paneAccent : NativeUiHelper.BorderSubtle);
                pane.CategoryBarHost.Add(btn);
            }
        }

        private void RenderPaneActionBar(
            PaneState pane,
            JsonElement member,
            List<TeamMemberChoice> otherChoices,
            long oppositeCharId)
        {
            if (pane.ActionBarHost == null) return;
            pane.ActionBarHost.Clear();

            long charId = Long(member, "characterId");
            var (showEquipBtn, focusedIsEquipped, focusedUid) = FindFocusedEquipInfo(pane, member);
            var built = pane.ActionBar.Build(
                _flags,
                pane.SelectedQuantity,
                pane.LockModeActive,
                pane.SelectModeActive,
                pane.SelectedUids.Count,
                oppositeCharId > 0 && oppositeCharId != charId,
                showEquipBtn,
                focusedIsEquipped,
                otherChoices,
                pane.SendTargetCharId,
                onQuantityChanged: qty =>
                {
                    pane.SelectedQuantity = qty;
                    RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                },
                onToggleEquip: () =>
                {
                    if (focusedUid > 0)
                        ToggleEquip(charId, focusedUid);
                },
                onToggleLockMode: () =>
                {
                    pane.LockModeActive = !pane.LockModeActive;
                    if (pane.LockModeActive) pane.SelectModeActive = false;
                    pane.FocusedItemUid = 0;
                    pane.LastClickUid = 0;
                    RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                    RenderPaneItems(pane, member, oppositeCharId, otherChoices);
                    RenderStatusFooter();
                },
                onToggleSelectMode: () =>
                {
                    pane.SelectModeActive = !pane.SelectModeActive;
                    if (pane.SelectModeActive) pane.LockModeActive = false;
                    pane.FocusedItemUid = 0;
                    pane.LastClickUid = 0;
                    RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                    RenderPaneItems(pane, member, oppositeCharId, otherChoices);
                },
                onClearSelection: () =>
                {
                    pane.SelectedUids.Clear();
                    pane.LastAnchorUid = 0;
                    RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                    RenderPaneItems(pane, member, oppositeCharId, otherChoices);
                },
                onMoveSelected: () =>
                {
                    if (oppositeCharId > 0 && oppositeCharId != charId && pane.SelectedUids.Count > 0)
                    {
                        var uids = pane.SelectedUids.ToList();
                        pane.SelectedUids.Clear();
                        pane.LastAnchorUid = 0;
                        MoveItemsBatch(charId, oppositeCharId, uids, pane.SelectedQuantity);
                    }
                },
                onGatherItems: () => GatherItems(charId, pane.Category),
                onSelectSendTarget: targetId =>
                {
                    pane.SendTargetCharId = targetId;
                    RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                },
                onSendCategory: targetId => SendToHero(charId, targetId, pane.Category));

            pane.ActionBarHost.Add(built);
        }

        private void RefreshSinglePaneItemsOnly(PaneState pane)
        {
            if (!(_state is JsonElement state) || !state.TryGetProperty("members", out var membersEl))
                return;

            var members = membersEl.EnumerateArray().ToList();
            var member = members.FirstOrDefault(m => Long(m, "characterId") == pane.CharacterId);
            if (member.ValueKind != JsonValueKind.Object) return;

            long oppositeId = pane.IsLeft ? _rightPane.CharacterId : _leftPane.CharacterId;
            var otherChoices = members
                .Where(m => Long(m, "characterId") != pane.CharacterId)
                .Select(m => new TeamMemberChoice
                {
                    CharacterId = Long(m, "characterId"),
                    Name = Str(m, "name"),
                    IsMaster = Bool(m, "isMaster")
                })
                .ToList();

            RenderPaneItems(pane, member, oppositeId, otherChoices);
        }

        private void RenderTeamStrip(List<JsonElement> members, List<ItemDragController.DropTarget> dropTargets)
        {
            _teamStrip.Clear();

            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            row.style.alignItems = new StyleEnum<Align>(Align.Center);

            var header = NativeUiHelper.Label(
                LocalizationService.T("dofus_qol.inv.team_header", members.Count),
                14f, true, NativeUiHelper.AccentGold);
            header.style.marginRight = new StyleLength(12f);
            header.style.flexShrink = new StyleFloat(0f);
            row.Add(header);

            foreach (var m in members)
            {
                long charId = Long(m, "characterId");
                string name = Str(m, "name");
                int level = Int(m, "level");
                bool isMaster = Bool(m, "isMaster");
                bool inFight = Bool(m, "inFight");
                long kamas = Long(m, "kamas");
                long carried = Long(m, "podsCarried");
                long capacity = Long(m, "podsCapacity");

                bool inLeft = charId == _leftPane.CharacterId;
                bool inRight = members.Count >= 2 && charId == _rightPane.CharacterId;

                var card = new VisualElement();
                card.style.minWidth = new StyleLength(270f);
                card.style.paddingLeft = card.style.paddingRight = new StyleLength(12f);
                card.style.paddingTop = card.style.paddingBottom = new StyleLength(8f);
                card.style.marginRight = new StyleLength(8f);
                card.style.flexShrink = new StyleFloat(0f);

                var restBg = inLeft
                    ? NativeUiHelper.CardSelectedBg
                    : (inRight ? new UnityEngine.Color(0.12f, 0.20f, 0.30f, 0.98f) : NativeUiHelper.CardBg);
                var restBorder = inLeft
                    ? NativeUiHelper.AccentEmerald
                    : (inRight ? NativeUiHelper.AccentBlue : (isMaster ? NativeUiHelper.AccentGold : NativeUiHelper.BorderSubtle));

                card.style.backgroundColor = new StyleColor(restBg);
                NativeUiHelper.Round(card, 4f);
                NativeUiHelper.SetBorder(card, (inLeft || inRight) ? 1.5f : 1f, restBorder);

                var topRow = new VisualElement();
                topRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                topRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                topRow.style.alignItems = new StyleEnum<Align>(Align.Center);

                var nameLbl = NativeUiHelper.Label($"{name} ({level})", 16f, true);
                nameLbl.pickingMode = PickingMode.Ignore;
                nameLbl.style.marginRight = new StyleLength(10f);
                topRow.Add(nameLbl);

                var badgesRow = new VisualElement();
                badgesRow.pickingMode = PickingMode.Ignore;
                badgesRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                badgesRow.style.alignItems = new StyleEnum<Align>(Align.Center);

                if (inLeft)
                {
                    var bLeft = NativeUiHelper.Label(LocalizationService.T("dofus_qol.inv.panel_left_badge"), 12f, true, NativeUiHelper.AccentEmerald);
                    bLeft.pickingMode = PickingMode.Ignore;
                    bLeft.style.marginRight = new StyleLength(6f);
                    badgesRow.Add(bLeft);
                }
                if (inRight)
                {
                    var bRight = NativeUiHelper.Label(LocalizationService.T("dofus_qol.inv.panel_right_badge"), 12f, true, NativeUiHelper.AccentBlue);
                    bRight.pickingMode = PickingMode.Ignore;
                    bRight.style.marginRight = new StyleLength(6f);
                    badgesRow.Add(bRight);
                }

                string roleText = inFight
                    ? LocalizationService.T("dofus_qol.inv.in_fight")
                    : LocalizationService.T(isMaster ? "dofus_qol.inv.leader_badge" : "dofus_qol.inv.hero_badge");
                var roleColor = inFight
                    ? NativeUiHelper.AccentCrimson
                    : (isMaster ? NativeUiHelper.AccentGold : NativeUiHelper.MutedText);
                var roleLbl = NativeUiHelper.Label(roleText, 12f, true, roleColor);
                roleLbl.pickingMode = PickingMode.Ignore;
                badgesRow.Add(roleLbl);
                topRow.Add(badgesRow);
                card.Add(topRow);

                float pct = capacity > 0 ? Math.Clamp((float)carried / capacity, 0f, 1f) : 0f;
                var infoLbl = NativeUiHelper.Label(
                    $"{LocalizationService.T("dofus_qol.inv.kamas", LocalizationService.FormatNumber(kamas))}  ·  {LocalizationService.FormatNumber(carried)}/{LocalizationService.FormatNumber(capacity)}",
                    14f, false, NativeUiHelper.MutedText);
                infoLbl.pickingMode = PickingMode.Ignore;
                infoLbl.style.marginTop = new StyleLength(3f);
                card.Add(infoLbl);

                var (podsBar, podsFill) = BuildPodsBarWithFill(7f);
                podsFill.style.width = new StyleLength(new Length(Math.Clamp(pct, 0f, 1f) * 100f, LengthUnit.Percent));
                podsFill.style.backgroundColor = new StyleColor(pct >= 0.95f
                    ? NativeUiHelper.AccentCrimson
                    : (pct >= 0.75f ? NativeUiHelper.AccentAmber : NativeUiHelper.AccentEmerald));
                card.Add(podsBar);

                long capturedId = charId;
                card.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(e =>
                    {
                        bool assignRight = e.button == 1 || (members.Count >= 2 && !_focusedLeft);
                        AssignCharacterToPane(capturedId, assignRight);
                    })), TrickleDown.NoTrickleDown);

                row.Add(card);
                dropTargets.Add(new ItemDragController.DropTarget
                {
                    CharacterId = charId,
                    Element = card,
                    InFight = inFight,
                    OnHighlight = highlighted =>
                    {
                        card.style.backgroundColor = new StyleColor(highlighted ? NativeUiHelper.CardDropTargetBg : restBg);
                        NativeUiHelper.SetBorder(card, highlighted ? 2f : ((inLeft || inRight) ? 1.5f : 1f),
                            highlighted ? NativeUiHelper.AccentEmerald : restBorder);
                    }
                });
            }

            _teamStrip.Add(row);
        }

        private void AssignCharacterToPane(long charId, bool toRight)
        {
            if (toRight && _rightPane.CharacterId > 0)
            {
                if (_rightPane.CharacterId == charId) return;
                if (_leftPane.CharacterId == charId)
                {
                    _leftPane.CharacterId = _rightPane.CharacterId;
                    _leftPane.SelectedUids.Clear();
                    _leftPane.LastAnchorUid = 0;
                    _leftPane.FocusedItemUid = 0;
                    _leftPane.LastClickUid = 0;
                }
                _rightPane.CharacterId = charId;
                _rightPane.SelectedUids.Clear();
                _rightPane.LastAnchorUid = 0;
                _rightPane.FocusedItemUid = 0;
                _rightPane.LastClickUid = 0;
            }
            else
            {
                if (_leftPane.CharacterId == charId) return;
                if (_rightPane.CharacterId == charId)
                {
                    _rightPane.CharacterId = _leftPane.CharacterId;
                    _rightPane.SelectedUids.Clear();
                    _rightPane.LastAnchorUid = 0;
                    _rightPane.FocusedItemUid = 0;
                    _rightPane.LastClickUid = 0;
                }
                _leftPane.CharacterId = charId;
                _leftPane.SelectedUids.Clear();
                _leftPane.LastAnchorUid = 0;
                _leftPane.FocusedItemUid = 0;
                _leftPane.LastClickUid = 0;
            }
            Render(forceFull: false);
        }

        private static (bool Show, bool IsEquipped, long Uid) FindFocusedEquipInfo(PaneState pane, JsonElement member)
        {
            if (pane.LockModeActive || pane.SelectModeActive || pane.SelectedUids.Count > 1 || pane.FocusedItemUid <= 0)
                return (false, false, 0);

            if (!member.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array)
                return (false, false, 0);

            foreach (var it in itemsEl.EnumerateArray())
            {
                if (Long(it, "uid") != pane.FocusedItemUid) continue;
                if (!Bool(it, "canEquip")) return (false, false, 0);
                return (true, Bool(it, "isEquipped"), pane.FocusedItemUid);
            }

            return (false, false, 0);
        }

        private void RenderPaneItems(
            PaneState pane,
            JsonElement member,
            long oppositeCharId,
            List<TeamMemberChoice> otherChoices)
        {
            if (pane.ItemsScroll == null) return;

            var savedOffset = pane.ItemsScroll.scrollOffset;
            pane.ItemsScroll.contentContainer.Clear();
            pane.ItemsScroll.Clear();
            pane.OrderedSelectableBagUids.Clear();
            pane.FocusedSlotElement = null;

            long charId = Long(member, "characterId");
            var items = member.TryGetProperty("items", out var arr)
                ? arr.EnumerateArray().ToList()
                : new List<JsonElement>();

            string filterLower = (pane.SearchText ?? "").Trim().ToLowerInvariant();
            var filtered = new List<(JsonElement Json, NativeUiHelper.ItemTooltipInfo Details)>();
            var seenUids = new HashSet<long>();

            foreach (var item in items)
            {
                long uid = Long(item, "uid");
                if (uid <= 0 || !seenUids.Add(uid)) continue;

                string cat = Str(item, "category");
                if (pane.Category == "equipped")
                {
                    if (!Bool(item, "isEquipped")) continue;
                }
                else if (pane.Category != "all" && !string.Equals(cat, pane.Category, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int gid = Int(item, "gid");
                JsonElement? effEl = item.TryGetProperty("effects", out var eArr) ? eArr : (JsonElement?)null;
                var details = NativeUiHelper.GetItemDetails(gid, effEl);

                if (filterLower.Length > 0 && details.Name.ToLowerInvariant().IndexOf(filterLower, StringComparison.Ordinal) < 0)
                    continue;

                filtered.Add((item, details));
            }

            var equipped = filtered.Where(x => Bool(x.Json, "isEquipped"))
                                   .OrderBy(x => Int(x.Json, "position"))
                                   .ThenBy(x => Long(x.Json, "uid"))
                                   .ToList();
            var bagged = filtered.Where(x => !Bool(x.Json, "isEquipped"))
                                 .OrderBy(x => Long(x.Json, "uid"))
                                 .ToList();

            if (equipped.Count == 0 && bagged.Count == 0)
            {
                pane.ItemsScroll.Add(NativeUiHelper.Label(LocalizationService.T("dofus_qol.inv.empty_bag"), 15f, false, NativeUiHelper.MutedText));
                return;
            }

            if (equipped.Count > 0)
            {
                var eqHeader = NativeUiHelper.Label(
                    LocalizationService.T("dofus_qol.inv.equipped_section", equipped.Count),
                    15f, true, NativeUiHelper.AccentGold);
                eqHeader.style.marginBottom = new StyleLength(6f);
                pane.ItemsScroll.Add(eqHeader);
                pane.ItemsScroll.Add(BuildSlotGrid(pane, member, charId, oppositeCharId, otherChoices, equipped, isBag: false));
            }

            if (bagged.Count > 0)
            {
                var bagHeader = NativeUiHelper.Label(
                    LocalizationService.T("dofus_qol.inv.bag_section", bagged.Count),
                    15f, true, NativeUiHelper.AccentEmerald);
                bagHeader.style.marginTop = new StyleLength(equipped.Count > 0 ? 12f : 0f);
                bagHeader.style.marginBottom = new StyleLength(6f);
                pane.ItemsScroll.Add(bagHeader);
                pane.ItemsScroll.Add(BuildSlotGrid(pane, member, charId, oppositeCharId, otherChoices, bagged, isBag: true));
            }

            pane.ItemsScroll.scrollOffset = savedOffset;
        }

        private VisualElement BuildSlotGrid(
            PaneState pane,
            JsonElement member,
            long charId,
            long oppositeCharId,
            List<TeamMemberChoice> otherChoices,
            List<(JsonElement Json, NativeUiHelper.ItemTooltipInfo Details)> entries,
            bool isBag)
        {
            var grid = new VisualElement();
            grid.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            grid.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);

            foreach (var (item, details) in entries)
            {
                long uid = Long(item, "uid");
                int quantity = Int(item, "quantity");
                int unitWeight = Int(item, "unitWeight");
                bool locked = Bool(item, "locked");
                bool characterBound = Bool(item, "characterBound");
                bool canEquip = Bool(item, "canEquip");
                bool eligible = isBag && !locked && !characterBound;
                bool isSelected = eligible && pane.SelectedUids.Contains(uid);
                bool isFocusedItem = !isSelected && pane.FocusedItemUid == uid && canEquip;

                if (eligible)
                    pane.OrderedSelectableBagUids.Add(uid);

                var slot = new VisualElement();
                slot.style.width = slot.style.height = new StyleLength(70f);
                slot.style.marginRight = slot.style.marginBottom = new StyleLength(6f);

                var slotBg = isSelected
                    ? SelectionBg
                    : (locked
                        ? new UnityEngine.Color(0.24f, 0.17f, 0.12f, 0.98f)
                        : (isBag ? NativeUiHelper.CardBg : new UnityEngine.Color(0.14f, 0.14f, 0.22f, 0.96f)));
                var slotBorder = isSelected
                    ? SelectionCyan
                    : (locked
                        ? NativeUiHelper.AccentGold
                        : (isBag ? NativeUiHelper.BorderSubtle : new UnityEngine.Color(0.40f, 0.42f, 0.62f, 0.9f)));
                float restWidth = (locked || isSelected) ? 2f : 1f;

                slot.style.backgroundColor = new StyleColor(slotBg);
                slot.style.alignItems = new StyleEnum<Align>(Align.Center);
                slot.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                NativeUiHelper.Round(slot, 4f);
                if (isFocusedItem)
                {
                    NativeUiHelper.SetBorder(slot, 2f, NativeUiHelper.AccentGold);
                    pane.FocusedSlotElement = slot;
                    pane.FocusedSlotRestBorder = slotBorder;
                    pane.FocusedSlotRestWidth = restWidth;
                }
                else
                {
                    NativeUiHelper.SetBorder(slot, restWidth, slotBorder);
                }

                var tile = NativeUiHelper.IconTile(details.IconId, 54f);
                slot.Add(tile);

                if (quantity > 1)
                {
                    var qtyLbl = NativeUiHelper.Label(LocalizationService.FormatNumber(quantity), 15f, true);
                    qtyLbl.pickingMode = PickingMode.Ignore;
                    qtyLbl.style.position = new StyleEnum<Position>(Position.Absolute);
                    qtyLbl.style.left = new StyleLength(3f);
                    qtyLbl.style.top = new StyleLength(2f);
                    qtyLbl.style.backgroundColor = new StyleColor(new UnityEngine.Color(0f, 0f, 0f, 0.72f));
                    qtyLbl.style.paddingLeft = qtyLbl.style.paddingRight = new StyleLength(4f);
                    NativeUiHelper.Round(qtyLbl, 3f);
                    slot.Add(qtyLbl);
                }

                if (locked && _flags.ItemLock)
                    slot.Add(BuildPadlockIcon());

                if (isSelected)
                {
                    var selMark = NativeUiHelper.Label("✓", 16f, true, SelectionCyan);
                    selMark.pickingMode = PickingMode.Ignore;
                    selMark.style.position = new StyleEnum<Position>(Position.Absolute);
                    selMark.style.right = new StyleLength(4f);
                    selMark.style.top = new StyleLength(2f);
                    selMark.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.03f, 0.08f, 0.14f, 0.88f));
                    selMark.style.paddingLeft = selMark.style.paddingRight = new StyleLength(4f);
                    NativeUiHelper.Round(selMark, 3f);
                    slot.Add(selMark);
                }

                if (characterBound)
                {
                    var boundDot = new VisualElement();
                    boundDot.pickingMode = PickingMode.Ignore;
                    boundDot.style.position = new StyleEnum<Position>(Position.Absolute);
                    boundDot.style.right = new StyleLength(4f);
                    boundDot.style.bottom = new StyleLength(4f);
                    boundDot.style.width = boundDot.style.height = new StyleLength(9f);
                    boundDot.style.backgroundColor = new StyleColor(NativeUiHelper.AccentCrimson);
                    NativeUiHelper.Round(boundDot, 4.5f);
                    slot.Add(boundDot);
                }

                // Tooltip (full equipment effects + description)
                var capturedDetails = details;
                slot.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ => ShowItemTooltip(slot, capturedDetails, quantity, unitWeight, isBag, canEquip, locked, characterBound))),
                    TrickleDown.NoTrickleDown);
                slot.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ => HideTooltip())),
                    TrickleDown.NoTrickleDown);

                // Interactions: Lock Mode, Shift+Click range, Ctrl+Click / Multi-Select, Double-Click Equip/Unequip, focus for contextual button, Right-click Send To
                long capturedUid = uid;
                int capturedQty = quantity;
                slot.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(e =>
                    {
                        if (e.button == 0 && _flags.ItemLock && pane.LockModeActive)
                        {
                            ToggleLock(charId, capturedUid);
                            return;
                        }

                        if (e.button == 0 && eligible && e.shiftKey)
                        {
                            SelectRange(pane, capturedUid, keepExisting: e.ctrlKey || pane.SelectModeActive);
                            pane.FocusedItemUid = 0;
                            RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                            RenderPaneItems(pane, member, oppositeCharId, otherChoices);
                            return;
                        }

                        if (e.button == 0 && eligible && (pane.SelectModeActive || e.ctrlKey))
                        {
                            if (!pane.SelectedUids.Add(capturedUid))
                                pane.SelectedUids.Remove(capturedUid);
                            pane.LastAnchorUid = capturedUid;
                            pane.FocusedItemUid = 0;
                            RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                            RenderPaneItems(pane, member, oppositeCharId, otherChoices);
                            return;
                        }

                        if (e.button == 0 && !pane.LockModeActive && !pane.SelectModeActive && !e.ctrlKey && !e.shiftKey)
                        {
                            if (eligible)
                                pane.LastAnchorUid = capturedUid;

                            float now = UnityEngine.Time.unscaledTime;
                            bool isDoubleClick = (e.clickCount >= 2)
                                || (pane.LastClickUid == capturedUid && (now - pane.LastClickTime) <= 0.35f);

                            if (isDoubleClick && canEquip)
                            {
                                pane.LastClickUid = 0;
                                pane.LastClickTime = 0f;
                                pane.FocusedItemUid = 0;
                                ToggleEquip(charId, capturedUid);
                                return;
                            }

                            pane.LastClickUid = capturedUid;
                            pane.LastClickTime = now;
                            pane.FocusedItemUid = canEquip ? capturedUid : 0;

                            if (pane.FocusedSlotElement != null && !ReferenceEquals(pane.FocusedSlotElement, slot))
                                NativeUiHelper.SetBorder(pane.FocusedSlotElement, pane.FocusedSlotRestWidth, pane.FocusedSlotRestBorder);

                            if (canEquip)
                            {
                                pane.FocusedSlotElement = slot;
                                pane.FocusedSlotRestBorder = slotBorder;
                                pane.FocusedSlotRestWidth = restWidth;
                                NativeUiHelper.SetBorder(slot, 2f, NativeUiHelper.AccentGold);
                            }
                            else
                            {
                                pane.FocusedSlotElement = null;
                            }

                            RenderPaneActionBar(pane, member, otherChoices, oppositeCharId);
                            return;
                        }

                        if (e.button == 1 && isBag && _flags.SendToHero)
                        {
                            long target = pane.SendTargetCharId > 0 && pane.SendTargetCharId != charId
                                ? pane.SendTargetCharId
                                : oppositeCharId;
                            if (target > 0 && target != charId)
                            {
                                if (pane.SelectedUids.Contains(capturedUid) && pane.SelectedUids.Count > 1)
                                {
                                    var uids = pane.SelectedUids.ToList();
                                    pane.SelectedUids.Clear();
                                    pane.LastAnchorUid = 0;
                                    MoveItemsBatch(charId, target, uids, pane.SelectedQuantity);
                                }
                                else
                                {
                                    int qty = pane.SelectedQuantity <= 0 ? capturedQty : Math.Min(pane.SelectedQuantity, capturedQty);
                                    MoveItem(charId, target, capturedUid, qty);
                                }
                            }
                        }
                    })), TrickleDown.NoTrickleDown);

                bool canDrag = eligible && !pane.LockModeActive;
                _drag.AttachSlot(slot, charId, uid, details.IconId, quantity, canDrag);

                grid.Add(slot);
            }

            return grid;
        }

        private static void SelectRange(PaneState pane, long clickedUid, bool keepExisting)
        {
            int clickedIdx = pane.OrderedSelectableBagUids.IndexOf(clickedUid);
            if (clickedIdx < 0) return;

            int anchorIdx = pane.LastAnchorUid > 0
                ? pane.OrderedSelectableBagUids.IndexOf(pane.LastAnchorUid)
                : -1;

            if (!keepExisting)
                pane.SelectedUids.Clear();

            if (anchorIdx < 0)
            {
                pane.SelectedUids.Add(clickedUid);
                pane.LastAnchorUid = clickedUid;
                return;
            }

            int start = Math.Min(anchorIdx, clickedIdx);
            int end = Math.Max(anchorIdx, clickedIdx);
            for (int i = start; i <= end; i++)
                pane.SelectedUids.Add(pane.OrderedSelectableBagUids[i]);
        }

        private static VisualElement BuildPadlockIcon()
        {
            var badge = new VisualElement();
            badge.pickingMode = PickingMode.Ignore;
            badge.style.position = new StyleEnum<Position>(Position.Absolute);
            badge.style.right = new StyleLength(3f);
            badge.style.top = new StyleLength(3f);
            badge.style.width = new StyleLength(18f);
            badge.style.height = new StyleLength(20f);
            badge.style.alignItems = new StyleEnum<Align>(Align.Center);

            var shackle = new VisualElement();
            shackle.pickingMode = PickingMode.Ignore;
            shackle.style.width = new StyleLength(11f);
            shackle.style.height = new StyleLength(8f);
            shackle.style.borderTopWidth = shackle.style.borderLeftWidth = shackle.style.borderRightWidth = new StyleFloat(2.5f);
            shackle.style.borderTopColor = shackle.style.borderLeftColor = shackle.style.borderRightColor = new StyleColor(NativeUiHelper.AccentGold);
            shackle.style.borderTopLeftRadius = shackle.style.borderTopRightRadius = new StyleLength(5.5f);

            var body = new VisualElement();
            body.pickingMode = PickingMode.Ignore;
            body.style.width = new StyleLength(15f);
            body.style.height = new StyleLength(10f);
            body.style.backgroundColor = new StyleColor(NativeUiHelper.AccentGold);
            NativeUiHelper.Round(body, 2.5f);

            badge.Add(shackle);
            badge.Add(body);
            return badge;
        }

        private void ShowItemTooltip(
            VisualElement slot,
            NativeUiHelper.ItemTooltipInfo details,
            int quantity,
            int unitWeight,
            bool isBag,
            bool canEquip,
            bool locked,
            bool characterBound)
        {
            try
            {
                var root = NativeUiHelper.FindRootLayer();
                if (root == null) return;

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

                var footerParts = new List<string>
                {
                    LocalizationService.T("dofus_qol.inv.tooltip_weight", unitWeight, LocalizationService.FormatNumber((long)unitWeight * quantity))
                };
                if (!isBag) footerParts.Add(LocalizationService.T("dofus_qol.inv.equipped_badge"));
                if (locked) footerParts.Add(LocalizationService.T("dofus_qol.inv.locked_badge"));
                if (characterBound) footerParts.Add(LocalizationService.T("dofus_qol.inv.bound_badge"));
                if (canEquip)
                    footerParts.Add(LocalizationService.T(isBag
                        ? "dofus_qol.inv.tooltip_dblclick_equip"
                        : "dofus_qol.inv.tooltip_dblclick_unequip"));
                _tooltipFooter.text = string.Join(" · ", footerParts);

                _tooltipAnchorRect = slot.worldBound;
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

        private void RenderStatusFooter()
        {
            if (_statusLabel == null) return;
            if (string.IsNullOrEmpty(_feedbackText))
            {
                bool anyLock = _leftPane.LockModeActive || _rightPane.LockModeActive;
                _statusLabel.text = anyLock
                    ? LocalizationService.T("dofus_qol.inv.lock_tooltip")
                    : LocalizationService.T("dofus_qol.inv.drag_hint");
                _statusLabel.style.color = new StyleColor(NativeUiHelper.MutedText);
            }
            else
            {
                _statusLabel.text = _feedbackText;
                _statusLabel.style.color = new StyleColor(_feedbackIsError
                    ? NativeUiHelper.AccentCrimson
                    : NativeUiHelper.AccentEmerald);
            }
        }

        private void SetFeedback(string text, bool isError)
        {
            _feedbackText = text ?? "";
            _feedbackIsError = isError;
            RenderStatusFooter();
        }

        private void ToggleLock(long characterId, long objectUid)
        {
            SendMutation("inventory/lock", new Dictionary<string, object>
            {
                ["characterId"] = characterId,
                ["objectUid"] = objectUid
            });
        }

        private void ToggleEquip(long characterId, long objectUid)
        {
            _drag.CancelDrag();
            SendMutation("inventory/equip", new Dictionary<string, object>
            {
                ["characterId"] = characterId,
                ["objectUid"] = objectUid
            });
        }

        private void MoveItem(long fromCharId, long toCharId, long objectUid, int quantity)
        {
            SendMutation("inventory/move", new Dictionary<string, object>
            {
                ["fromCharacterId"] = fromCharId,
                ["toCharacterId"] = toCharId,
                ["objectUid"] = objectUid,
                ["quantity"] = quantity
            });
        }

        private void MoveItemsBatch(long fromCharId, long toCharId, List<long> objectUids, int quantity)
        {
            SendMutation("inventory/move-batch", new Dictionary<string, object>
            {
                ["fromCharacterId"] = fromCharId,
                ["toCharacterId"] = toCharId,
                ["objectUids"] = objectUids,
                ["quantity"] = quantity
            });
        }

        private void MoveKamas(long fromCharId, long toCharId, long amount)
        {
            SendMutation("inventory/kamas", new Dictionary<string, object>
            {
                ["fromCharacterId"] = fromCharId,
                ["toCharacterId"] = toCharId,
                ["amount"] = amount
            });
        }

        private void GatherItems(long targetCharId, string category)
        {
            SendMutation("inventory/gather", new Dictionary<string, object>
            {
                ["targetCharacterId"] = targetCharId,
                ["category"] = category ?? "all"
            });
        }

        private void SendToHero(long fromCharId, long toCharId, string category)
        {
            SendMutation("inventory/send", new Dictionary<string, object>
            {
                ["fromCharacterId"] = fromCharId,
                ["toCharacterId"] = toCharId,
                ["category"] = category ?? "all"
            });
        }

        private void SendMutation(string route, Dictionary<string, object> payload)
        {
            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync(route, payload);
                _api.EnqueueUnity(() =>
                {
                    if (code == 0)
                    {
                        SetFeedback(LocalizationService.T("dofus_qol.unreachable"), true);
                        return;
                    }

                    if (body is JsonElement b)
                        SetFeedback(LocalizationService.FormatServerMessage(b), code != 200);
                    else
                        SetFeedback(LocalizationService.T("dofus_qol.server_error", code), true);

                    _lastStateRaw = null;
                    _nextPoll = 0f;
                    PollState();
                });
            });
        }

        private static (VisualElement Bar, VisualElement Fill) BuildPodsBarWithFill(float height)
        {
            var bar = new VisualElement();
            bar.pickingMode = PickingMode.Ignore;
            bar.style.height = new StyleLength(height);
            bar.style.marginTop = new StyleLength(3f);
            bar.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.05f, 0.06f, 0.09f, 1f));
            NativeUiHelper.Round(bar, 2f);

            var fill = new VisualElement();
            fill.pickingMode = PickingMode.Ignore;
            fill.style.width = new StyleLength(new Length(0f, LengthUnit.Percent));
            fill.style.height = new StyleLength(new Length(100f, LengthUnit.Percent));
            fill.style.backgroundColor = new StyleColor(NativeUiHelper.AccentEmerald);
            NativeUiHelper.Round(fill, 2f);

            bar.Add(fill);
            return (bar, fill);
        }

        internal static bool TryParseKamasAmount(string raw, out long amount)
        {
            amount = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string clean = Regex.Replace(raw, @"[\s\u00A0\u202F]+", "");
            if (clean.Length == 0) return false;

            char last = clean[clean.Length - 1];
            if (last == 'k' || last == 'K' || last == 'm' || last == 'M')
            {
                decimal mult = (last == 'm' || last == 'M') ? 1_000_000m : 1_000m;
                string prefix = clean.Substring(0, clean.Length - 1).Replace(',', '.');
                if (!Regex.IsMatch(prefix, @"^\d+(\.\d+)?$")) return false;
                if (!decimal.TryParse(prefix, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal d) || d <= 0m)
                    return false;
                decimal scaled = d * mult;
                if (scaled < 1m || scaled > long.MaxValue || decimal.Truncate(scaled) != scaled)
                    return false;
                amount = (long)scaled;
                return true;
            }

            var trailingZeros = Regex.Match(clean, @"^(.+)[.,]0{1,2}$");
            if (trailingZeros.Success)
                clean = trailingZeros.Groups[1].Value;

            if (clean.IndexOf('.') >= 0 || clean.IndexOf(',') >= 0)
            {
                if (!Regex.IsMatch(clean, @"^\d{1,3}([.,]\d{3})+$"))
                    return false;
                clean = clean.Replace(".", "").Replace(",", "");
            }

            if (!Regex.IsMatch(clean, @"^\d+$")) return false;
            return long.TryParse(clean, NumberStyles.None, CultureInfo.InvariantCulture, out amount) && amount > 0;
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
