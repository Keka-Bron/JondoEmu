using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DofusQoL.Client.Core;
using Il2CppCore.UILogic.Components;
using Il2CppCore.UILogic.Components.Figma;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Modules.UniversalWorkbench
{
    internal sealed class WorkbenchStationEntry
    {
        public int SkillId { get; init; }
        public int JobId { get; init; }
        public string Category { get; init; } = "craft";
        public string JobKey { get; init; } = "";
        public string ActionKey { get; init; } = "";
        public int JobLevel { get; init; }
        public int RecipeCount { get; init; }
        public bool IsForgemagus { get; init; }
        public bool IsBreaker { get; init; }
        public int IconId { get; init; }
    }

    /// <summary>
    /// Native WindowFigma modal selector opened when interacting with the Haven Bag lottery machine.
    /// Operates 100% on the Unity main thread with strict Element/Object liveness guards and zero
    /// static VisualElement caching across map changes.
    /// </summary>
    internal sealed class UniversalWorkbenchModal
    {
        private readonly QoLApiClient _api;
        private readonly InputAndEscapeGuard _inputGuard;
        private readonly List<WorkbenchStationEntry> _stations = new List<WorkbenchStationEntry>();

        private WindowFigma _window;
        private VisualElement _rootLayer;
        private VisualElement _categoryBar;
        private DofusTextField _searchInput;
        private ScrollView _listScroll;
        private EventCallback<MouseUpEvent> _rootMouseUpCb;
        private EventCallback<PointerUpEvent> _rootPointerUpCb;
        private bool _wasWindowDragging;
        private bool _openingStation;

        private string _activeCategory = "all";
        private string _searchText = "";

        public bool IsOpen => NativeUiHelper.IsElementAlive(_window);
        public VisualElement WindowElement => IsOpen ? _window : null;

        public UniversalWorkbenchModal(QoLApiClient api, InputAndEscapeGuard inputGuard)
        {
            _api = api;
            _inputGuard = inputGuard;
        }

        public static List<WorkbenchStationEntry> ParseStations(JsonElement root)
        {
            var list = new List<WorkbenchStationEntry>();
            if (root.ValueKind != JsonValueKind.Object) return list;
            if (!root.TryGetProperty("stations", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                int skillId = ReadInt(el, "skillId");
                if (skillId <= 0) continue;

                list.Add(new WorkbenchStationEntry
                {
                    SkillId = skillId,
                    JobId = ReadInt(el, "jobId"),
                    Category = ReadStr(el, "category", "craft"),
                    JobKey = ReadStr(el, "jobKey", ""),
                    ActionKey = ReadStr(el, "actionKey", ""),
                    JobLevel = ReadInt(el, "jobLevel"),
                    RecipeCount = ReadInt(el, "recipeCount"),
                    IsForgemagus = ReadBool(el, "isForgemagus"),
                    IsBreaker = ReadBool(el, "isBreaker"),
                    IconId = ReadInt(el, "iconId")
                });
            }
            return list;
        }

        public void Open(List<WorkbenchStationEntry> stations)
        {
            _stations.Clear();
            if (stations != null)
                _stations.AddRange(stations);

            if (IsOpen)
            {
                try { _window.BringToFront(); } catch { }
                RenderCategories();
                RenderStationCards();
                return;
            }

            Close();

            try
            {
                var layer = NativeUiHelper.FindRootLayer();
                if (!NativeUiHelper.IsElementAlive(layer)) return;

                _inputGuard.InstallPointerGuard();

                float w = layer.resolvedStyle.width;
                float h = layer.resolvedStyle.height;
                float width = float.IsNaN(w) || w <= 0 ? 860f : Math.Min(w - 32f, 880f);
                float height = float.IsNaN(h) || h <= 0 ? 640f : Math.Min(h - 32f, 680f);

                var window = new WindowFigma(true, LocalizationService.T("dofus_qol.workbench.modal_title"), "", true);
                window.showCloseButton = true;
                window.name = "JondoDofusQoLWorkbenchModal";
                window.style.position = new StyleEnum<Position>(Position.Absolute);
                window.style.width = new StyleLength(width);
                window.style.height = new StyleLength(height);
                window.style.left = new StyleLength(float.IsNaN(w) || w <= 0 ? 200f : Math.Max(0f, (w - width) / 2f));
                window.style.top = new StyleLength(float.IsNaN(h) || h <= 0 ? 120f : Math.Max(0f, (h - height) / 2f));

                var accent = new VisualElement();
                accent.style.height = new StyleLength(3f);
                accent.style.backgroundColor = new StyleColor(NativeUiHelper.AccentGold);
                window.Add(accent);

                var shell = new VisualElement();
                shell.style.flexGrow = new StyleFloat(1f);
                shell.style.minHeight = new StyleLength(0f);
                shell.style.backgroundColor = new StyleColor(NativeUiHelper.PanelBg);
                shell.style.paddingLeft = shell.style.paddingRight = new StyleLength(14f);
                shell.style.paddingTop = new StyleLength(10f);
                shell.style.paddingBottom = new StyleLength(12f);

                var subtitle = NativeUiHelper.MakeMultilineLabel(
                    LocalizationService.T("dofus_qol.workbench.modal_subtitle"),
                    13f,
                    false,
                    NativeUiHelper.MutedText);
                subtitle.style.marginBottom = new StyleLength(8f);
                subtitle.style.flexShrink = new StyleFloat(0f);
                shell.Add(subtitle);

                var filterRow = new VisualElement();
                filterRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                filterRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                filterRow.style.alignItems = new StyleEnum<Align>(Align.Center);
                filterRow.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                filterRow.style.marginBottom = new StyleLength(8f);
                filterRow.style.flexShrink = new StyleFloat(0f);

                _categoryBar = new VisualElement();
                _categoryBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                _categoryBar.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                _categoryBar.style.alignItems = new StyleEnum<Align>(Align.Center);
                filterRow.Add(_categoryBar);

                _searchInput = new DofusTextField();
                _searchInput.maxLength = 48;
                _searchInput.placeholder = LocalizationService.T("dofus_qol.workbench.search_placeholder");
                _searchInput.SetValueWithoutNotify(_searchText);
                _searchInput.text = _searchText;
                _searchInput.style.width = new StyleLength(230f);
                _searchInput.style.flexShrink = new StyleFloat(0f);
                NativeUiHelper.StyleTextField(_searchInput, 14f, 34f);
                _searchInput.RegisterValueChangedCallback(DelegateSupport.ConvertDelegate<EventCallback<ChangeEvent<string>>>(
                    new Action<ChangeEvent<string>>(e =>
                    {
                        _searchText = e.newValue ?? "";
                        RenderStationCards();
                    })));
                filterRow.Add(_searchInput);
                shell.Add(filterRow);

                _listScroll = new ScrollView(ScrollViewMode.Vertical);
                _listScroll.style.flexGrow = new StyleFloat(1f);
                _listScroll.style.minHeight = new StyleLength(0f);
                _listScroll.style.backgroundColor = new StyleColor(NativeUiHelper.SurfaceWellBg);
                _listScroll.style.paddingLeft = _listScroll.style.paddingRight = new StyleLength(8f);
                _listScroll.style.paddingTop = _listScroll.style.paddingBottom = new StyleLength(8f);
                NativeUiHelper.Round(_listScroll, 5f);
                NativeUiHelper.SetBorder(_listScroll, 1f, NativeUiHelper.BorderSubtle);
                shell.Add(_listScroll);

                window.Add(shell);
                layer.Add(window);
                window.BringToFront();
                NativeUiHelper.KeepPointerEventsInside(shell);

                var closeBtn = window.header?.rightButton;
                if (NativeUiHelper.IsElementAlive(closeBtn))
                    closeBtn.add_Clicked(NativeUiHelper.ToIl2CppAction(Close));

                _window = window;
                _rootLayer = layer;
                _wasWindowDragging = false;
                _openingStation = false;

                _rootMouseUpCb = DelegateSupport.ConvertDelegate<EventCallback<MouseUpEvent>>(
                    new Action<MouseUpEvent>(_ =>
                    {
                        if (IsOpen && !IsWindowDragging())
                            ResetWindowDragCursor();
                    }));
                _rootPointerUpCb = DelegateSupport.ConvertDelegate<EventCallback<PointerUpEvent>>(
                    new Action<PointerUpEvent>(_ =>
                    {
                        if (IsOpen && !IsWindowDragging())
                            ResetWindowDragCursor();
                    }));

                try { _rootLayer.RegisterCallback(_rootMouseUpCb, TrickleDown.NoTrickleDown); } catch { }
                try { _rootLayer.RegisterCallback(_rootPointerUpCb, TrickleDown.NoTrickleDown); } catch { }

                if (NativeUiHelper.IsElementAlive(window.header))
                {
                    try
                    {
                        window.header.RegisterCallback<MouseLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<MouseLeaveEvent>>(
                            new Action<MouseLeaveEvent>(_ =>
                            {
                                if (!IsWindowDragging())
                                    ResetWindowDragCursor();
                            })), TrickleDown.NoTrickleDown);
                    }
                    catch { }
                    try
                    {
                        window.header.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                            new Action<PointerLeaveEvent>(_ =>
                            {
                                if (!IsWindowDragging())
                                    ResetWindowDragCursor();
                            })), TrickleDown.NoTrickleDown);
                    }
                    catch { }
                }

                RenderCategories();
                RenderStationCards();
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[DofusQoL] Could not open workbench modal: {ex.Message}");
                Close();
            }
        }

        public void Close()
        {
            if (NativeUiHelper.IsElementAlive(_rootLayer))
            {
                try { if (_rootMouseUpCb != null) _rootLayer.UnregisterCallback(_rootMouseUpCb, TrickleDown.NoTrickleDown); } catch { }
                try { if (_rootPointerUpCb != null) _rootLayer.UnregisterCallback(_rootPointerUpCb, TrickleDown.NoTrickleDown); } catch { }
            }
            _rootLayer = null;
            _rootMouseUpCb = null;
            _rootPointerUpCb = null;

            ResetWindowDragCursor();

            if (NativeUiHelper.IsAlive(_window))
            {
                try { _window.RemoveFromHierarchy(); } catch { }
            }

            _window = null;
            _categoryBar = null;
            _searchInput = null;
            _listScroll = null;
            _wasWindowDragging = false;
            _openingStation = false;
        }

        public void Tick()
        {
            if (_window != null && !NativeUiHelper.IsElementAlive(_window))
            {
                Close();
                return;
            }
            if (!IsOpen) return;

            bool draggingNow = IsWindowDragging();
            if (draggingNow)
            {
                _wasWindowDragging = true;
            }
            else if (_wasWindowDragging)
            {
                _wasWindowDragging = false;
                ResetWindowDragCursor();
            }
        }

        private void RenderCategories()
        {
            if (!NativeUiHelper.IsElementAlive(_categoryBar)) return;
            _categoryBar.Clear();

            var cats = new (string Id, string Key, UnityEngine.Color Accent)[]
            {
                ("all", "dofus_qol.workbench.cat.all", NativeUiHelper.AccentEmerald),
                ("craft", "dofus_qol.workbench.cat.craft", NativeUiHelper.AccentEmerald),
                ("smithmagic", "dofus_qol.workbench.cat.smithmagic", NativeUiHelper.AccentGold),
                ("crusher", "dofus_qol.workbench.cat.crusher", NativeUiHelper.AccentAmber)
            };

            foreach (var (id, key, accent) in cats)
            {
                string captured = id;
                bool active = _activeCategory == id;
                var chip = NativeUiHelper.MakeSegmentedOption(
                    () =>
                    {
                        _activeCategory = captured;
                        RenderCategories();
                        RenderStationCards();
                    },
                    LocalizationService.T(key),
                    active,
                    true,
                    13f,
                    accent);
                chip.style.marginRight = new StyleLength(6f);
                chip.style.marginBottom = new StyleLength(4f);
                _categoryBar.Add(chip);
            }
        }

        private void RenderStationCards()
        {
            if (!NativeUiHelper.IsElementAlive(_listScroll)) return;
            _listScroll.Clear();

            string query = (_searchText ?? "").Trim();
            var filtered = _stations.Where(s =>
            {
                if (_activeCategory != "all" && !string.Equals(s.Category, _activeCategory, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (string.IsNullOrEmpty(query))
                    return true;
                string jobName = LocalizationService.T(s.JobKey);
                string actionName = LocalizationService.T(s.ActionKey);
                return jobName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                       || actionName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            }).ToList();

            if (filtered.Count == 0)
            {
                var empty = NativeUiHelper.MakeMultilineLabel(
                    LocalizationService.T("dofus_qol.workbench.empty_filter"),
                    14f,
                    false,
                    NativeUiHelper.MutedText);
                empty.style.marginTop = new StyleLength(18f);
                empty.style.marginLeft = new StyleLength(10f);
                _listScroll.Add(empty);
                return;
            }

            var groups = new (string Category, string HeaderKey, UnityEngine.Color Accent)[]
            {
                ("craft", "dofus_qol.workbench.cat.craft", NativeUiHelper.AccentEmerald),
                ("smithmagic", "dofus_qol.workbench.cat.smithmagic", NativeUiHelper.AccentGold),
                ("crusher", "dofus_qol.workbench.cat.crusher", NativeUiHelper.AccentAmber)
            };

            foreach (var (cat, hdrKey, accent) in groups)
            {
                var groupItems = filtered.Where(s => string.Equals(s.Category, cat, StringComparison.OrdinalIgnoreCase)).ToList();
                if (groupItems.Count == 0) continue;

                var hdr = NativeUiHelper.MakeSectionHeader(LocalizationService.T(hdrKey), accent, 14f);
                hdr.style.marginTop = new StyleLength(6f);
                hdr.style.marginBottom = new StyleLength(6f);
                _listScroll.Add(hdr);

                for (int i = 0; i < groupItems.Count; i += 2)
                {
                    var row = new VisualElement();
                    row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                    row.style.flexShrink = new StyleFloat(0f);
                    row.style.marginBottom = new StyleLength(6f);

                    row.Add(BuildStationCard(groupItems[i], accent));

                    var spacer = new VisualElement();
                    spacer.style.width = new StyleLength(8f);
                    spacer.style.flexShrink = new StyleFloat(0f);
                    row.Add(spacer);

                    if (i + 1 < groupItems.Count)
                    {
                        row.Add(BuildStationCard(groupItems[i + 1], accent));
                    }
                    else
                    {
                        var filler = new VisualElement();
                        filler.style.flexGrow = new StyleFloat(1f);
                        filler.style.flexBasis = new StyleLength(0f);
                        row.Add(filler);
                    }

                    _listScroll.Add(row);
                }
            }
        }

        private VisualElement BuildStationCard(WorkbenchStationEntry station, UnityEngine.Color accent)
        {
            var card = new VisualElement();
            card.style.flexGrow = new StyleFloat(1f);
            card.style.flexBasis = new StyleLength(0f);
            card.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            card.style.alignItems = new StyleEnum<Align>(Align.Center);
            card.style.backgroundColor = new StyleColor(NativeUiHelper.CardBg);
            card.style.paddingLeft = card.style.paddingRight = new StyleLength(10f);
            card.style.paddingTop = card.style.paddingBottom = new StyleLength(8f);
            NativeUiHelper.Round(card, 5f);
            NativeUiHelper.SetBorder(card, 1f, NativeUiHelper.BorderSubtle);

            var stripe = new VisualElement();
            stripe.pickingMode = PickingMode.Ignore;
            stripe.style.width = new StyleLength(4f);
            stripe.style.height = new StyleLength(34f);
            stripe.style.marginRight = new StyleLength(10f);
            stripe.style.backgroundColor = new StyleColor(accent);
            stripe.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.Round(stripe, 2f);
            card.Add(stripe);

            var info = new VisualElement();
            info.pickingMode = PickingMode.Ignore;
            info.style.flexGrow = new StyleFloat(1f);
            info.style.flexShrink = new StyleFloat(1f);
            info.style.marginRight = new StyleLength(8f);

            var titleLine = new VisualElement();
            titleLine.pickingMode = PickingMode.Ignore;
            titleLine.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            titleLine.style.alignItems = new StyleEnum<Align>(Align.Center);
            titleLine.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);

            var jobLbl = NativeUiHelper.Label(LocalizationService.T(station.JobKey), 14f, true, UnityEngine.Color.white);
            jobLbl.pickingMode = PickingMode.Ignore;
            jobLbl.style.marginRight = new StyleLength(6f);
            titleLine.Add(jobLbl);

            if (station.JobId != 1 && station.JobLevel > 0)
            {
                var lvlPill = MakePill(LocalizationService.T("dofus_qol.workbench.level_badge", station.JobLevel), NativeUiHelper.AccentGold);
                titleLine.Add(lvlPill);
            }

            info.Add(titleLine);

            var actionLbl = NativeUiHelper.Label(LocalizationService.T(station.ActionKey), 12f, false, NativeUiHelper.MutedText);
            actionLbl.pickingMode = PickingMode.Ignore;
            info.Add(actionLbl);
            card.Add(info);

            string badgeText = station.IsBreaker
                ? LocalizationService.T("dofus_qol.workbench.breaker_badge")
                : station.IsForgemagus
                    ? LocalizationService.T("dofus_qol.workbench.magus_badge")
                    : LocalizationService.T("dofus_qol.workbench.recipes_badge", LocalizationService.FormatNumber(station.RecipeCount));

            var badge = MakePill(badgeText, accent);
            card.Add(badge);

            int capturedSkillId = station.SkillId;
            card.AddManipulator(new Clickable(NativeUiHelper.ToIl2CppAction(() => SelectStation(capturedSkillId))).Cast<IManipulator>());
            NativeUiHelper.MakeLively(card);
            return card;
        }

        private static VisualElement MakePill(string text, UnityEngine.Color color)
        {
            var pill = new VisualElement();
            pill.pickingMode = PickingMode.Ignore;
            pill.style.paddingLeft = pill.style.paddingRight = new StyleLength(7f);
            pill.style.paddingTop = pill.style.paddingBottom = new StyleLength(2f);
            pill.style.backgroundColor = new StyleColor(NativeUiHelper.SecondaryBtnBg);
            pill.style.flexShrink = new StyleFloat(0f);
            NativeUiHelper.Round(pill, 4f);
            NativeUiHelper.SetBorder(pill, 1f, new UnityEngine.Color(color.r, color.g, color.b, 0.7f));

            var lbl = NativeUiHelper.Label(text, 11f, true, color);
            lbl.pickingMode = PickingMode.Ignore;
            lbl.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            pill.Add(lbl);
            return pill;
        }

        private void SelectStation(int skillId)
        {
            if (_openingStation || skillId <= 0) return;
            _openingStation = true;
            Close();

            Task.Run(async () =>
            {
                var (code, body) = await _api.PostAsync("workbench/open", new Dictionary<string, object>
                {
                    ["skillId"] = skillId
                });
                _api.EnqueueUnity(() =>
                {
                    if (code != 200)
                    {
                        string msg = body is JsonElement err && err.TryGetProperty("messageKey", out _)
                            ? LocalizationService.FormatServerMessage(err)
                            : LocalizationService.T("dofus_qol.workbench.error.open_failed");
                        MelonLogger.Warning($"[DofusQoL] Failed opening workbench skill {skillId} (HTTP {code}): {msg}");
                    }
                });
            });
        }

        private bool IsWindowDragging()
        {
            try
            {
                if (!NativeUiHelper.IsElementAlive(_window)) return false;
                var dragger = _window.m_movableManipulator?.TryCast<Il2CppCore.UILogic.Components.Manipulators.ElementDragger>();
                return dragger != null && dragger.m_active;
            }
            catch { return false; }
        }

        private void ResetWindowDragCursor()
        {
            try
            {
                Il2CppCore.UILogic.DofusCursor.SetLockState(false);
                if (!NativeUiHelper.IsAlive(_window)) return;

                ClearCursorKey(_window);

                var header = _window.header;
                if (NativeUiHelper.IsAlive(header))
                {
                    ClearCursorKey(header);
                    try
                    {
                        int count = header.childCount;
                        for (int i = 0; i < count; i++)
                            ClearCursorKey(header.ElementAt(i));
                    }
                    catch { }
                }

                try
                {
                    var dragger = _window.m_movableManipulator?.TryCast<Il2CppCore.UILogic.Components.Manipulators.ElementDragger>();
                    if (dragger != null)
                    {
                        ClearCursorKey(dragger.target);
                        ClearCursorKey(dragger.m_draggedObject);
                    }
                }
                catch { }
            }
            catch { }
        }

        private static void ClearCursorKey(VisualElement el)
        {
            if (!NativeUiHelper.IsAlive(el)) return;
            try { Il2CppCore.UILogic.DofusCursor.RemoveCursor(Il2CppCore.UILogic.CursorLayerEnum.UI, el); }
            catch { }
        }

        private static int ReadInt(JsonElement obj, string key)
            => obj.TryGetProperty(key, out var el) && el.TryGetInt32(out int v) ? v : 0;

        private static bool ReadBool(JsonElement obj, string key)
            => obj.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.True;

        private static string ReadStr(JsonElement obj, string key, string fallback)
            => obj.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? fallback) : fallback;
    }
}
