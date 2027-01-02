using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Il2CppCore.UILogic.Components;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Core
{
    internal static class NativeUiHelper
    {
        public static readonly UnityEngine.Color PanelBg = new UnityEngine.Color(0.08f, 0.10f, 0.14f, 0.98f);
        public static readonly UnityEngine.Color CardBg = new UnityEngine.Color(0.12f, 0.14f, 0.20f, 0.96f);
        public static readonly UnityEngine.Color CardSelectedBg = new UnityEngine.Color(0.14f, 0.25f, 0.24f, 0.98f);
        public static readonly UnityEngine.Color CardDropTargetBg = new UnityEngine.Color(0.18f, 0.34f, 0.27f, 0.99f);
        public static readonly UnityEngine.Color AccentEmerald = new UnityEngine.Color(0.18f, 0.75f, 0.52f, 1f);
        public static readonly UnityEngine.Color AccentGold = new UnityEngine.Color(0.95f, 0.78f, 0.30f, 1f);
        public static readonly UnityEngine.Color AccentAmber = new UnityEngine.Color(0.94f, 0.62f, 0.20f, 1f);
        public static readonly UnityEngine.Color AccentCrimson = new UnityEngine.Color(0.82f, 0.24f, 0.26f, 1f);
        public static readonly UnityEngine.Color AccentBlue = new UnityEngine.Color(0.24f, 0.45f, 0.76f, 1f);
        public static readonly UnityEngine.Color MutedText = new UnityEngine.Color(0.68f, 0.73f, 0.80f, 1f);
        public static readonly UnityEngine.Color BorderSubtle = new UnityEngine.Color(0.24f, 0.28f, 0.38f, 0.95f);

        // Unified polish palette tokens
        public static readonly UnityEngine.Color SurfaceColumnBg = new UnityEngine.Color(0.065f, 0.085f, 0.12f, 0.96f);
        public static readonly UnityEngine.Color SurfaceWellBg = new UnityEngine.Color(0.048f, 0.066f, 0.096f, 0.96f);
        public static readonly UnityEngine.Color SurfaceBannerBg = new UnityEngine.Color(0.10f, 0.17f, 0.21f, 0.98f);
        public static readonly UnityEngine.Color RowSelectedBg = new UnityEngine.Color(0.14f, 0.29f, 0.25f, 0.99f);
        public static readonly UnityEngine.Color RowFuseCheckedBg = new UnityEngine.Color(0.22f, 0.19f, 0.34f, 0.99f);
        public static readonly UnityEngine.Color PrimaryEmeraldBg = new UnityEngine.Color(0.11f, 0.48f, 0.34f, 1f);
        public static readonly UnityEngine.Color PrimaryGoldBg = new UnityEngine.Color(0.46f, 0.34f, 0.11f, 1f);
        public static readonly UnityEngine.Color SecondaryBtnBg = new UnityEngine.Color(0.11f, 0.135f, 0.195f, 0.96f);
        public static readonly UnityEngine.Color ChipActiveBg = new UnityEngine.Color(0.13f, 0.26f, 0.24f, 0.98f);
        public static readonly UnityEngine.Color DangerBtnBg = new UnityEngine.Color(0.38f, 0.16f, 0.18f, 1f);
        public static readonly UnityEngine.Color DividerColor = new UnityEngine.Color(0.22f, 0.27f, 0.36f, 0.85f);

        private static readonly Dictionary<Il2CppCore.UILogic.Admin.AdminSelectItemUI.ResourceType, Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntryType> IconTypes =
            new Dictionary<Il2CppCore.UILogic.Admin.AdminSelectItemUI.ResourceType, Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntryType>();
        private static readonly Dictionary<int, string> ItemTypeNameCache = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> SubAreaNameCache = new Dictionary<int, string>();
        private static bool _subAreaInitDone;
        private static object _subAreaRoot;
        private static MethodInfo _subAreaByIdMethod;
        private static bool _noIcons;

        public static bool IsAlive(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase obj)
            => obj != null && obj.Pointer != IntPtr.Zero && !obj.WasCollected;

        public static bool IsElementAlive(VisualElement el)
        {
            if (!IsAlive(el)) return false;
            try { return el.panel != null; }
            catch { return false; }
        }

        public static bool IsUnityObjectAlive(UnityEngine.Object obj)
        {
            if (!IsAlive(obj)) return false;
            try { return obj != null; }
            catch { return false; }
        }

        public static bool IsSameElement(VisualElement a, VisualElement b)
        {
            if (ReferenceEquals(a, b)) return a == null || IsAlive(a);
            if (!IsAlive(a) || !IsAlive(b)) return false;
            return a.Pointer == b.Pointer;
        }

        public static bool IsChildOf(VisualElement child, VisualElement parent)
        {
            if (!IsAlive(child) || !IsAlive(parent)) return false;
            try { return IsSameElement(child.parent, parent); }
            catch { return false; }
        }

        public static VisualElement FindRootLayer()
        {
            VisualElement high = null, topRoot = null;
            float topOrder = float.MinValue;
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length; i++)
            {
                if (!IsUnityObjectAlive(documents[i])) continue;
                var doc = documents[i].TryCast<UIDocument>();
                if (!IsUnityObjectAlive(doc)) continue;
                var root = doc.rootVisualElement;
                if (!IsAlive(root)) continue;
                if (high == null)
                {
                    var named = UQueryExtensions.Q(root, "RootHigh", (string)null);
                    if (IsElementAlive(named))
                        high = named;
                }
                float width = root.resolvedStyle.width;
                if (!float.IsNaN(width) && width > 0 && doc.sortingOrder >= topOrder)
                {
                    topOrder = doc.sortingOrder;
                    topRoot = root;
                }
            }
            return IsElementAlive(high) ? high : (IsAlive(topRoot) ? topRoot : null);
        }

        public static DofusLabel Label(string text, float size = 15f, bool bold = false, UnityEngine.Color? color = null)
        {
            var label = new DofusLabel();
            label.text = text ?? "";
            label.AddToClassList("textShort_largeRegular");
            label.AddToClassList("textColor_white_white100");
            label.style.fontSize = new StyleLength(size);
            if (bold)
                label.style.unityFontStyleAndWeight = new StyleEnum<UnityEngine.FontStyle>(UnityEngine.FontStyle.Bold);
            if (color.HasValue)
                label.style.color = new StyleColor(color.Value);
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            label.style.marginBottom = new StyleLength(0f);
            return label;
        }

        public static VisualElement MakeButton(Action onClick, string text, UnityEngine.Color bg, bool enabled = true, float fontSize = 15f)
        {
            var btn = new VisualElement();
            btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(12f);
            btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(7f);
            btn.style.backgroundColor = new StyleColor(bg);
            btn.style.flexShrink = new StyleFloat(0f);
            btn.style.alignItems = new StyleEnum<Align>(Align.Center);
            btn.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Round(btn, 4f);
            SetBorder(btn, 1f, new UnityEngine.Color(1f, 1f, 1f, 0.14f));

            var label = Label(text, fontSize, true);
            label.pickingMode = PickingMode.Ignore;
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            btn.Add(label);

            if (enabled)
            {
                btn.AddManipulator(new Clickable(ToIl2CppAction(onClick)).Cast<IManipulator>());
                MakeLively(btn);
            }
            else
            {
                btn.style.opacity = new StyleFloat(0.42f);
            }
            return btn;
        }

        public static VisualElement MakePrimaryButton(Action onClick, string text, bool enabled = true, float fontSize = 14f, bool goldAccent = false)
        {
            var bg = enabled ? (goldAccent ? PrimaryGoldBg : PrimaryEmeraldBg) : SecondaryBtnBg;
            var btn = MakeButton(onClick, text, bg, enabled, fontSize);
            btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(14f);
            btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(8f);
            SetBorder(btn, 1.5f, enabled ? (goldAccent ? AccentGold : AccentEmerald) : BorderSubtle);
            return btn;
        }

        public static VisualElement MakeSecondaryButton(Action onClick, string text, bool enabled = true, float fontSize = 13f)
        {
            var btn = MakeButton(onClick, text, SecondaryBtnBg, enabled, fontSize);
            btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(10f);
            btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(6f);
            SetBorder(btn, 1f, BorderSubtle);
            return btn;
        }

        public static VisualElement MakeSegmentedOption(Action onClick, string text, bool active, bool enabled = true, float fontSize = 13f, UnityEngine.Color? activeBorder = null)
        {
            var btn = MakeButton(onClick, text, active ? ChipActiveBg : SecondaryBtnBg, enabled, fontSize);
            btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(10f);
            btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(5f);
            SetBorder(btn, active ? 1.5f : 1f, active ? (activeBorder ?? AccentEmerald) : BorderSubtle);
            return btn;
        }

        public static VisualElement MakeDangerButton(Action onClick, string text, bool enabled = true, float fontSize = 13f)
        {
            var btn = MakeButton(onClick, text, DangerBtnBg, enabled, fontSize);
            btn.style.paddingLeft = btn.style.paddingRight = new StyleLength(10f);
            btn.style.paddingTop = btn.style.paddingBottom = new StyleLength(6f);
            SetBorder(btn, 1f, AccentCrimson);
            return btn;
        }

        public static DofusLabel MakeMultilineLabel(string text, float size = 13f, bool bold = false, UnityEngine.Color? color = null)
        {
            var label = Label(text, size, bold, color);
            ApplyMultilineStyle(label);
            label.RegisterCallback<CustomStyleResolvedEvent>(DelegateSupport.ConvertDelegate<EventCallback<CustomStyleResolvedEvent>>(
                new Action<CustomStyleResolvedEvent>(_ => ApplyMultilineStyle(label))), TrickleDown.NoTrickleDown);
            return label;
        }

        private static void ApplyMultilineStyle(DofusLabel label)
        {
            if (label == null) return;
            try { label.isSingleLine = false; } catch { }
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            label.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Clip);
            label.style.overflow = new StyleEnum<Overflow>(Overflow.Visible);
            label.style.height = new StyleLength(StyleKeyword.Auto);
        }

        public static VisualElement MakeSectionHeader(string title, UnityEngine.Color accentColor, float fontSize = 15f)
        {
            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            row.style.alignItems = new StyleEnum<Align>(Align.Center);
            row.style.flexShrink = new StyleFloat(0f);

            var bar = new VisualElement();
            bar.style.width = new StyleLength(3f);
            bar.style.height = new StyleLength(16f);
            bar.style.marginRight = new StyleLength(8f);
            bar.style.backgroundColor = new StyleColor(accentColor);
            Round(bar, 2f);
            row.Add(bar);

            row.Add(Label(title, fontSize, true, UnityEngine.Color.white));
            return row;
        }

        public static VisualElement MakeInfoBadge(string text)
        {
            var pill = new VisualElement();
            pill.style.paddingLeft = pill.style.paddingRight = new StyleLength(8f);
            pill.style.paddingTop = pill.style.paddingBottom = new StyleLength(3f);
            pill.style.backgroundColor = new StyleColor(SecondaryBtnBg);
            pill.style.flexShrink = new StyleFloat(0f);
            pill.style.alignItems = new StyleEnum<Align>(Align.Center);
            pill.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Round(pill, 4f);
            SetBorder(pill, 1f, new UnityEngine.Color(AccentGold.r, AccentGold.g, AccentGold.b, 0.55f));

            var lbl = Label(text, 12f, true, AccentGold);
            lbl.pickingMode = PickingMode.Ignore;
            lbl.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            pill.Add(lbl);
            return pill;
        }

        public static void MakeLively(VisualElement button)
        {
            UnityEngine.Color rest = default;
            bool over = false;
            void Paint(float towardsWhite, float towardsBlack)
            {
                var c = UnityEngine.Color.Lerp(UnityEngine.Color.Lerp(rest, UnityEngine.Color.white, towardsWhite), UnityEngine.Color.black, towardsBlack);
                c.a = rest.a;
                button.style.backgroundColor = new StyleColor(c);
            }

            try
            {
                button.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                    new Action<PointerEnterEvent>(_ =>
                    {
                        if (!over) rest = button.resolvedStyle.backgroundColor;
                        over = true;
                        Paint(0.16f, 0f);
                    })), TrickleDown.NoTrickleDown);
                button.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                    new Action<PointerLeaveEvent>(_ =>
                    {
                        if (over) button.style.backgroundColor = new StyleColor(rest);
                        over = false;
                    })), TrickleDown.NoTrickleDown);
                button.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    new Action<PointerDownEvent>(_ => { if (over) Paint(0f, 0.14f); })), TrickleDown.TrickleDown);
                button.RegisterCallback<PointerUpEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerUpEvent>>(
                    new Action<PointerUpEvent>(_ => { if (over) Paint(0.16f, 0f); })), TrickleDown.TrickleDown);
            }
            catch { }
        }

        public static void Round(VisualElement el, float radius)
        {
            el.style.borderTopLeftRadius = el.style.borderTopRightRadius =
                el.style.borderBottomLeftRadius = el.style.borderBottomRightRadius = new StyleLength(radius);
        }

        public static void SetBorder(VisualElement el, float width, UnityEngine.Color color)
        {
            el.style.borderTopWidth = el.style.borderBottomWidth =
                el.style.borderLeftWidth = el.style.borderRightWidth = new StyleFloat(width);
            el.style.borderTopColor = el.style.borderBottomColor =
                el.style.borderLeftColor = el.style.borderRightColor = new StyleColor(color);
        }

        public sealed class ItemEffectLine
        {
            public string Text { get; set; }
            public bool IsNegative { get; set; }
        }

        public sealed class ItemTooltipInfo
        {
            public string Name { get; set; }
            public int IconId { get; set; }
            public int Level { get; set; }
            public string TypeName { get; set; }
            public string Description { get; set; }
            public List<ItemEffectLine> Effects { get; } = new List<ItemEffectLine>();
        }

        public static (string Name, int Icon) ItemOf(int gid)
        {
            try
            {
                var data = Il2CppCore.DataCenter.DataCenterModule.itemsDataRoot?.GetItemById(gid);
                return data == null ? (null, 0) : (data.name, data.iconId);
            }
            catch
            {
                return (null, 0);
            }
        }

        public static string GetItemTypeName(int typeId, int fallbackGid = 0)
        {
            if (typeId > 0 && ItemTypeNameCache.TryGetValue(typeId, out var cached) && !string.IsNullOrEmpty(cached))
                return cached;

            string resolved = "";
            if (typeId > 0)
            {
                try
                {
                    resolved = Il2CppCore.DataCenter.Metadata.Item.ItemTypeData.GetItemTypeById((uint)typeId)?.name ?? "";
                }
                catch { resolved = ""; }

                if (string.IsNullOrEmpty(resolved))
                {
                    try
                    {
                        resolved = Il2CppCore.DataCenter.DataCenterModule.itemTypesDataRoot?.GetItemTypeById((uint)typeId)?.name ?? "";
                    }
                    catch { resolved = ""; }
                }
            }

            if (string.IsNullOrEmpty(resolved) && fallbackGid > 0)
            {
                try
                {
                    var itemData = Il2CppCore.DataCenter.Metadata.Item.ItemData.GetItemById(fallbackGid)
                                   ?? Il2CppCore.DataCenter.DataCenterModule.itemsDataRoot?.GetItemById(fallbackGid);
                    resolved = itemData?.GetItemType()?.name ?? "";
                }
                catch { resolved = ""; }
            }

            if (typeId > 0 && !string.IsNullOrEmpty(resolved))
                ItemTypeNameCache[typeId] = resolved;

            return resolved;
        }

        public static string GetSubAreaName(int subAreaId, string fallback = "")
        {
            if (subAreaId <= 0)
                return string.IsNullOrEmpty(fallback) ? "" : fallback;

            if (SubAreaNameCache.TryGetValue(subAreaId, out string cached))
                return string.IsNullOrEmpty(cached) ? fallback : cached;

            EnsureSubAreaLookup();

            if (SubAreaNameCache.TryGetValue(subAreaId, out cached))
                return string.IsNullOrEmpty(cached) ? fallback : cached;

            string resolved = "";
            if (_subAreaRoot != null && _subAreaByIdMethod != null)
            {
                try
                {
                    object subArea = _subAreaByIdMethod.Invoke(_subAreaRoot, new object[] { subAreaId });
                    if (subArea != null)
                    {
                        var p = subArea.GetType().GetProperty("name", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase);
                        if (p != null && p.GetIndexParameters().Length == 0)
                            resolved = p.GetValue(subArea)?.ToString() ?? "";
                    }
                }
                catch { resolved = ""; }
            }

            SubAreaNameCache[subAreaId] = resolved ?? "";
            return !string.IsNullOrWhiteSpace(resolved) ? resolved : fallback;
        }

        private static void EnsureSubAreaLookup()
        {
            if (_subAreaInitDone) return;
            _subAreaInitDone = true;

            try
            {
                const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                const BindingFlags InstFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

                var moduleType = typeof(Il2CppCore.DataCenter.DataCenterModule);
                PropertyInfo rootProp = moduleType.GetProperties(StaticFlags)
                    .FirstOrDefault(p => p.Name.IndexOf("subarea", StringComparison.OrdinalIgnoreCase) >= 0
                                         && p.Name.IndexOf("root", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? moduleType.GetProperties(StaticFlags)
                        .FirstOrDefault(p => p.Name.IndexOf("subarea", StringComparison.OrdinalIgnoreCase) >= 0);

                if (rootProp == null) return;
                _subAreaRoot = rootProp.GetValue(null);
                if (_subAreaRoot == null) return;

                var rootType = _subAreaRoot.GetType();
                var intMethods = rootType.GetMethods(InstFlags)
                    .Where(m => m.ReturnType != typeof(void)
                                && m.GetParameters().Length == 1
                                && m.GetParameters()[0].ParameterType == typeof(int))
                    .ToList();

                _subAreaByIdMethod = intMethods.FirstOrDefault(m => string.Equals(m.Name, "GetSubAreaById", StringComparison.OrdinalIgnoreCase))
                    ?? intMethods.FirstOrDefault(m => string.Equals(m.Name, "GetObjectById", StringComparison.OrdinalIgnoreCase))
                    ?? intMethods.FirstOrDefault(m => string.Equals(m.Name, "GetById", StringComparison.OrdinalIgnoreCase))
                    ?? intMethods.FirstOrDefault(m => string.Equals(m.Name, "GetObject", StringComparison.OrdinalIgnoreCase))
                    ?? intMethods.FirstOrDefault(m => m.Name.StartsWith("Get", StringComparison.OrdinalIgnoreCase));

                if (_subAreaByIdMethod == null)
                {
                    var getAll = rootType.GetMethod("GetObjects", InstFlags, null, Type.EmptyTypes, null);
                    if (getAll?.Invoke(_subAreaRoot, null) is IEnumerable list)
                    {
                        foreach (object entry in list)
                        {
                            if (entry == null) continue;
                            var idProp = entry.GetType().GetProperty("id", InstFlags | BindingFlags.IgnoreCase);
                            var nameProp = entry.GetType().GetProperty("name", InstFlags | BindingFlags.IgnoreCase);
                            if (idProp != null && nameProp != null && int.TryParse(idProp.GetValue(entry)?.ToString(), out int id))
                            {
                                string name = nameProp.GetValue(entry)?.ToString() ?? "";
                                if (id > 0 && !string.IsNullOrWhiteSpace(name))
                                    SubAreaNameCache[id] = name;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        public static ItemTooltipInfo GetItemDetails(int gid, JsonElement? instanceEffects)
        {
            var info = new ItemTooltipInfo { Name = "#" + gid, TypeName = "", Description = "" };
            Il2CppCore.DataCenter.Metadata.Item.ItemData data = null;
            try
            {
                data = Il2CppCore.DataCenter.Metadata.Item.ItemData.GetItemById(gid)
                       ?? Il2CppCore.DataCenter.DataCenterModule.itemsDataRoot?.GetItemById(gid);
                if (data != null)
                {
                    if (!string.IsNullOrEmpty(data.name)) info.Name = data.name;
                    info.IconId = data.iconId;
                    info.Level = data.level;
                    try { info.TypeName = data.GetItemType()?.name ?? ""; } catch { }
                    try { info.Description = CleanRichText(data.description); } catch { }
                }
            }
            catch { }

            // 1. Format actual rolled instance effects from server when present
            if (instanceEffects is JsonElement arr && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var ef in arr.EnumerateArray())
                {
                    int id = ef.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out int eId) ? eId : 0;
                    if (id <= 0) continue;
                    long val = ef.TryGetProperty("value", out var vEl) && vEl.TryGetInt64(out long eVal) ? eVal : 0;
                    int diceNum = ef.TryGetProperty("diceNum", out var dnEl) && dnEl.TryGetInt32(out int dn) ? dn : 0;
                    int diceSide = ef.TryGetProperty("diceSide", out var dsEl) && dsEl.TryGetInt32(out int ds) ? ds : 0;
                    string text = ef.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String ? (tEl.GetString() ?? "") : "";

                    string formatted = FormatEffectLine(id, val, diceNum, diceSide, text);
                    if (!string.IsNullOrEmpty(formatted))
                    {
                        info.Effects.Add(new ItemEffectLine
                        {
                            Text = formatted,
                            IsNegative = formatted.StartsWith("-") || (diceNum == 0 && diceSide == 0 && val < 0)
                        });
                    }
                }
            }

            // 2. Fallback to template possibleEffects if no instance lines were produced
            if (info.Effects.Count == 0 && data != null)
            {
                try
                {
                    var possible = data.possibleEffects;
                    if (possible != null)
                    {
                        for (int i = 0; i < possible.Count; i++)
                        {
                            var eff = possible[i];
                            if (eff == null) continue;
                            string line = "";
                            try { line = CleanRichText(eff.description); } catch { }
                            if (!string.IsNullOrEmpty(line))
                            {
                                info.Effects.Add(new ItemEffectLine
                                {
                                    Text = line,
                                    IsNegative = line.StartsWith("-")
                                });
                            }
                        }
                    }
                }
                catch { }
            }

            return info;
        }

        public static string GetEffectDisplayName(int effectId, int fallbackRuneGid = 0)
        {
            string line = FormatEffectLine(effectId, 1, 0, 0, "");
            if (!string.IsNullOrWhiteSpace(line))
            {
                string trimmed = Regex.Replace(line.Trim(), @"^[+\-]?\d+\s*", "");
                if (!string.IsNullOrWhiteSpace(trimmed))
                    return trimmed;
                return line.Trim();
            }

            if (fallbackRuneGid > 0)
            {
                var (name, _) = ItemOf(fallbackRuneGid);
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
            return "#" + effectId;
        }

        private static string FormatEffectLine(int effectId, long value, int diceNum, int diceSide, string text)
        {
            try
            {
                var action = (Il2CppCore.DataCenter.Metadata.Effect.ActionId)effectId;
                string desc = null;
                if (!string.IsNullOrEmpty(text))
                {
                    var inst = new Il2CppCore.DataCenter.Metadata.Effect.Instance.EffectInstanceString();
                    inst.effectId = action;
                    inst.text = text;
                    desc = inst.description;
                }
                else if (diceNum != 0 || diceSide != 0)
                {
                    var inst = new Il2CppCore.DataCenter.Metadata.Effect.Instance.EffectInstanceDice();
                    inst.effectId = action;
                    inst.diceNum = diceNum;
                    inst.diceSide = diceSide;
                    inst.value = (int)Math.Clamp(value, int.MinValue, int.MaxValue);
                    desc = inst.description;
                }
                else
                {
                    var inst = new Il2CppCore.DataCenter.Metadata.Effect.Instance.EffectInstanceInteger();
                    inst.effectId = action;
                    inst.value = (int)Math.Clamp(value, int.MinValue, int.MaxValue);
                    desc = inst.description;
                }
                return CleanRichText(desc);
            }
            catch
            {
                return "";
            }
        }

        private static string CleanRichText(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = Regex.Replace(raw, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<[^>]+>", "");
            return s.Trim();
        }

        public static VisualElement IconTile(int iconId, float size)
        {
            var place = new VisualElement();
            place.style.width = place.style.height = new StyleLength(size);
            place.style.flexShrink = new StyleFloat(0f);
            place.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            place.pickingMode = PickingMode.Ignore;

            if (_noIcons || iconId <= 0) return place;
            try
            {
                var kind = Il2CppCore.UILogic.Admin.AdminSelectItemUI.ResourceType.Item;
                if (!IconTypes.TryGetValue(kind, out var type))
                    IconTypes[kind] = type = Il2CppCore.UILogic.Admin.AdminSelectItemUI.FindIconAddressableEntryType(kind);

                var tile = new Il2CppCore.UILogic.Components.Slots.Tile();
                tile.imgAddress = new Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntry(type, iconId);
                tile.pickingMode = PickingMode.Ignore;
                tile.style.width = tile.style.height = new StyleLength(size);
                place.Add(tile);
            }
            catch (Exception ex)
            {
                _noIcons = true;
                MelonLogger.Warning($"[DofusQoL] Item icons unavailable: {ex.Message}");
            }
            return place;
        }

        public static void KeepPointerEventsInside(VisualElement element)
        {
            try { element.RegisterCallback<PointerDownEvent>(Stop<PointerDownEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { element.RegisterCallback<PointerUpEvent>(Stop<PointerUpEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { element.RegisterCallback<MouseDownEvent>(Stop<MouseDownEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { element.RegisterCallback<MouseUpEvent>(Stop<MouseUpEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { element.RegisterCallback<ClickEvent>(Stop<ClickEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { element.RegisterCallback<WheelEvent>(Stop<WheelEvent>(), TrickleDown.NoTrickleDown); } catch { }
        }

        private static EventCallback<T> Stop<T>() where T : EventBase<T>, new()
            => DelegateSupport.ConvertDelegate<EventCallback<T>>(new Action<T>(e =>
            {
                try { e.StopPropagation(); } catch { }
            }));

        public static Il2CppSystem.Action ToIl2CppAction(Action action)
            => DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(() =>
            {
                try { action?.Invoke(); }
                catch (Exception ex) { MelonLogger.Warning($"[DofusQoL] Action error: {ex.Message}"); }
            }));

        public static void StyleTextField(DofusTextField field, float fontSize = 15f, float minHeight = 36f)
        {
            if (field == null) return;
            field.style.fontSize = new StyleLength(fontSize);
            field.style.minHeight = new StyleLength(minHeight);
            try
            {
                var input = UQueryExtensions.Q(field, "unity-text-input", (string)null);
                if (input != null)
                {
                    input.style.fontSize = new StyleLength(fontSize);
                    input.style.minHeight = new StyleLength(minHeight - 4f);
                }
            }
            catch { }
        }

        public static void ClampOverlayToViewport(
            VisualElement box,
            UnityEngine.Rect anchorWorldBound,
            VisualElement rootLayer,
            float margin = 12f)
        {
            if (box == null || rootLayer == null) return;
            var rb = rootLayer.worldBound;
            if (rb.width <= 0f || rb.height <= 0f) return;

            float bw = box.worldBound.width;
            if (float.IsNaN(bw) || bw <= 1f) bw = box.resolvedStyle.width;
            if (float.IsNaN(bw) || bw <= 1f) bw = 360f;

            float bh = box.worldBound.height;
            if (float.IsNaN(bh) || bh <= 1f) bh = box.resolvedStyle.height;
            if (float.IsNaN(bh) || bh <= 1f) bh = 180f;

            float left = anchorWorldBound.xMax - rb.x + 8f;
            if (left + bw > rb.width - margin)
                left = anchorWorldBound.x - rb.x - bw - 8f;
            if (left < margin)
                left = Math.Max(margin, rb.width - bw - margin);
            left = Math.Clamp(left, margin, Math.Max(margin, rb.width - bw - margin));

            float top = anchorWorldBound.y - rb.y;
            if (top + bh > rb.height - margin)
                top = anchorWorldBound.yMax - rb.y - bh;
            if (top < margin)
                top = margin;
            top = Math.Clamp(top, margin, Math.Max(margin, rb.height - bh - margin));

            box.style.left = new StyleLength(left);
            box.style.top = new StyleLength(top);
        }

        public static bool IsPointerOver(VisualElement element)
        {
            if (!IsElementAlive(element)) return false;
            try
            {
                var mouse = UnityEngine.InputSystem.Mouse.current;
                var panel = element.panel;
                if (mouse == null || !IsAlive(panel)) return false;
                var pos = mouse.position.ReadValue();
                var onPanel = RuntimePanelUtils.ScreenToPanel(panel, new UnityEngine.Vector2(pos.x, UnityEngine.Screen.height - pos.y));
                return element.worldBound.Contains(onPanel);
            }
            catch
            {
                return false;
            }
        }
    }
}
