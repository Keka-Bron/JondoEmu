using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppCore.UILogic.Components;
using Il2CppInterop.Runtime;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Core
{
    /// <summary>
    /// Integrates the Dofus QoL icon into the native Dofus 3.6 MENUS bar (gd_btnUis / gd_additionalBtns),
    /// skipping slots already claimed by other mods (such as JondoHeroesMenuButton) so there is zero overlap
    /// and zero floating overlay.
    /// </summary>
    internal sealed class HudIntegration
    {
        private const string ButtonName = "JondoDofusQoLMenuButton";
        private const string LightName = "JondoDofusQoLLight";

        private readonly FeatureFlagsState _flags;
        private readonly Action _onToggleWindow;

        private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Object> _documents;
        private float _documentsUntil;
        private VisualElement _menuNamed;
        private List<VisualElement> _menuGrids;
        private int _layersWalked = int.MinValue;
        private VisualElement _button;
        private UnityEngine.Vector2 _dressedFor;
        private UnityEngine.Texture2D _iconTexture;
        private VisualElement _tooltipBox;
        private DofusLabel _tooltipLabel;

        public HudIntegration(FeatureFlagsState flags, Action onToggleWindow)
        {
            _flags = flags;
            _onToggleWindow = onToggleWindow;
        }

        public void Tick()
        {
            bool visible = _flags.Enabled && _flags.HasAnyVisibleModule;
            if (!visible)
            {
                HideButton();
                return;
            }

            try
            {
                PlaceButton();
            }
            catch { }
        }

        private void HideButton()
        {
            if (_button != null)
            {
                try { _button.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); }
                catch { }
            }
            HideTooltip();
        }

        private void PlaceButton()
        {
            float clock = UnityEngine.Time.unscaledTime;
            if (_documents == null || clock >= _documentsUntil || _documents.Any(d => d == null))
            {
                _documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
                _documentsUntil = clock + 4f;
            }

            var documents = _documents;
            VisualElement named = _menuNamed != null && _menuNamed.panel != null ? _menuNamed : null;
            for (int i = 0; i < documents.Length && named == null; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                if (root != null)
                    named = UQueryExtensions.Q(root, "gd_btnUis", (string)null);
            }
            _menuNamed = named;

            if (named == null || named.panel == null || named.resolvedStyle.display == DisplayStyle.None
                || named.resolvedStyle.visibility != Visibility.Visible || named.worldBound.width <= 4f)
            {
                return;
            }

            VisualElement host = null, model = null, other = null;
            (float X, float Y, UnityEngine.Vector2 Size) place = default;

            var direct = FreePlace(named, out var directModel, out var directOther);
            if (direct != null)
            {
                host = named;
                model = directModel;
                other = directOther;
                place = direct.Value;
            }
            else
            {
                int layers = LayersSignature(documents);
                if (layers == _layersWalked && _menuGrids != null && _menuGrids.All(g => g.panel != null))
                {
                    foreach (var grid in _menuGrids)
                    {
                        if (grid.Pointer == named.Pointer) continue;
                        var found = FreePlace(grid, out var m, out var o);
                        if (found == null) continue;
                        host = grid;
                        model = m;
                        other = o;
                        place = found.Value;
                        break;
                    }
                    goto placed;
                }

                _layersWalked = layers;
                _menuGrids = null;

                var grids = new List<VisualElement>();
                for (int i = 0; i < documents.Length; i++)
                {
                    var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                    if (root != null) GridsUnder(root, grids);
                }

                grids = grids.Where(g => g.panel != null
                                         && g.resolvedStyle.display != DisplayStyle.None
                                         && g.resolvedStyle.visibility == Visibility.Visible
                                         && g.worldBound.width > 4f).ToList();

                var main = grids.FirstOrDefault(g => g.name == "gd_btnUis");
                if (main == null) return;

                var candidates = new List<VisualElement> { main };
                candidates.AddRange(grids.Where(g => g != main && OfTheMenu(g)));
                _menuGrids = candidates;

                foreach (var grid in candidates)
                {
                    var found = FreePlace(grid, out var m, out var o);
                    if (found == null) continue;
                    host = grid;
                    model = m;
                    other = o;
                    place = found.Value;
                    break;
                }
            }

        placed:
            if (host == null)
            {
                if (_button != null) _button.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return;
            }

            if (_button == null || _button.panel == null)
                _button = CreateMenuButton(host);
            else if (!NativeUiHelper.IsSameElement(_button.hierarchy.parent, host))
            {
                host.hierarchy.Add(_button);
                _dressedFor = default;
            }

            _button.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            _button.style.left = new StyleLength(place.X);
            _button.style.top = new StyleLength(place.Y);
            _button.style.width = new StyleLength(place.Size.x);
            _button.style.height = new StyleLength(place.Size.y);

            if (_dressedFor != place.Size)
            {
                _dressedFor = place.Size;
                Dress(_button, model, other, place.Size);
            }
        }

        private VisualElement CreateMenuButton(VisualElement grid)
        {
            var button = new VisualElement();
            button.name = ButtonName;
            button.style.position = new StyleEnum<Position>(Position.Absolute);
            _dressedFor = default;

            button.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                new Action<PointerDownEvent>(e =>
                {
                    try { e.StopImmediatePropagation(); } catch { }
                    HideTooltip();
                    _onToggleWindow?.Invoke();
                })), TrickleDown.TrickleDown);

            button.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                new Action<PointerEnterEvent>(_ =>
                {
                    Lit(button, true);
                    ShowTooltip(button, LocalizationService.T("dofus_qol.hud_tooltip"));
                })), TrickleDown.NoTrickleDown);

            button.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                new Action<PointerLeaveEvent>(_ =>
                {
                    Lit(button, false);
                    HideTooltip();
                })), TrickleDown.NoTrickleDown);

            grid.hierarchy.Add(button);
            return button;
        }

        private void ShowTooltip(VisualElement target, string text)
        {
            try
            {
                var layer = NativeUiHelper.FindRootLayer();
                if (layer == null) return;

                if (_tooltipBox == null || _tooltipBox.panel == null)
                {
                    _tooltipBox = new VisualElement();
                    _tooltipBox.pickingMode = PickingMode.Ignore;
                    _tooltipBox.style.position = new StyleEnum<Position>(Position.Absolute);
                    _tooltipBox.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.06f, 0.08f, 0.12f, 0.96f));
                    _tooltipBox.style.paddingLeft = _tooltipBox.style.paddingRight = new StyleLength(8f);
                    _tooltipBox.style.paddingTop = _tooltipBox.style.paddingBottom = new StyleLength(4f);
                    NativeUiHelper.Round(_tooltipBox, 4f);
                    NativeUiHelper.SetBorder(_tooltipBox, 1f, NativeUiHelper.AccentGold);
                    _tooltipLabel = NativeUiHelper.Label("", 11f, true);
                    _tooltipLabel.pickingMode = PickingMode.Ignore;
                    _tooltipBox.Add(_tooltipLabel);
                    layer.Add(_tooltipBox);
                }

                _tooltipLabel.text = text ?? "";
                var b = target.worldBound;
                _tooltipBox.style.left = new StyleLength(Math.Max(8f, b.x - 20f));
                _tooltipBox.style.top = new StyleLength(Math.Max(8f, b.y - 30f));
                _tooltipBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                _tooltipBox.BringToFront();
            }
            catch { }
        }

        private void HideTooltip()
        {
            if (_tooltipBox != null)
            {
                try { _tooltipBox.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); }
                catch { }
            }
        }

        private static (float, float, UnityEngine.Vector2)? FreePlace(
            VisualElement grid, out VisualElement model, out VisualElement other)
        {
            model = other = null;
            var slots = new List<VisualElement>();
            SlotsUnder(grid, slots);
            slots = slots.Where(s => s.resolvedStyle.display != DisplayStyle.None
                                     && s.resolvedStyle.visibility == Visibility.Visible
                                     && s.worldBound.width > 4f)
                         .OrderBy(s => Math.Round(s.worldBound.y))
                         .ThenBy(s => s.worldBound.x)
                         .ToList();

            if (slots.Count < 2) return null;

            var weight = slots.ToDictionary(s => s, Shows);
            var sorted = weight.Values.OrderBy(v => v).ToList();
            int usual = sorted[sorted.Count / 2];
            var full = slots.Where(s => weight[s] >= usual).ToList();
            if (full.Count < 2) return null;

            // Collect absolute-positioned overlay buttons added by other mods (e.g. Heroes)
            var modOverlays = new List<UnityEngine.Rect>();
            for (int i = 0; i < Kids(grid); i++)
            {
                var child = Kid(grid, i);
                if (child.name == ButtonName) continue;
                if (child.TryCast<Il2CppCore.UILogic.Components.Slots.Slot>() != null) continue;
                if (child.resolvedStyle.display == DisplayStyle.None || child.resolvedStyle.visibility != Visibility.Visible) continue;
                if (child.resolvedStyle.position == Position.Absolute && child.worldBound.width > 4f)
                    modOverlays.Add(child.worldBound);
            }

            int lastFull = slots.IndexOf(full[^1]);
            VisualElement free = null;
            for (int i = lastFull + 1; i < slots.Count; i++)
            {
                var candidate = slots[i];
                if (weight[candidate] >= usual) continue;
                var center = candidate.worldBound.center;
                if (modOverlays.Any(rect => rect.Contains(center))) continue;
                free = candidate;
                break;
            }

            if (free == null) return null;

            var viewports = new List<VisualElement>();
            Named(grid, "unity-content-viewport", viewports);
            var sight = viewports.Count > 0 ? viewports[0].worldBound : grid.worldBound;
            if (!sight.Contains(free.worldBound.center)) return null;

            var plain = full.Where(s => weight[s] == usual).Take(2).ToList();
            model = plain.Count > 0 ? plain[0] : full[0];
            other = plain.Count > 1 ? plain[1] : full[1];

            var at = free.worldBound;
            var origin = grid.worldBound;
            return (at.x - origin.x, at.y - origin.y, new UnityEngine.Vector2(at.width, at.height));
        }

        private void Dress(VisualElement button, VisualElement model, VisualElement other, UnityEngine.Vector2 size)
        {
            button.Clear();
            bool icon = false;
            if (model != null)
                Layers(model, other, model.worldBound, button, ref icon);

            if (!icon)
            {
                var picture = Layer(size.x * 0.14f, size.y * 0.14f, size.x * 0.72f, size.y * 0.72f);
                picture.style.backgroundImage = new StyleBackground(GetIconTexture());
                picture.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Contain));
                button.Add(picture);
            }

            float radius = 0f;
            for (int i = 0; i < button.childCount && radius <= 0f; i++)
                radius = button[i].style.borderTopLeftRadius.value.value;

            var light = Layer(0f, 0f, size.x, size.y);
            light.name = LightName;
            light.style.backgroundColor = new StyleColor(new UnityEngine.Color(1f, 1f, 1f, 0.16f));
            light.style.borderTopLeftRadius = light.style.borderTopRightRadius =
                light.style.borderBottomLeftRadius = light.style.borderBottomRightRadius = new StyleLength(radius > 0f ? radius : 4f);
            light.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            button.Add(light);
        }

        private void Layers(VisualElement a, VisualElement b, UnityEngine.Rect origin, VisualElement into, ref bool icon)
        {
            var s = a.resolvedStyle;
            if (s.display == DisplayStyle.None || s.visibility != Visibility.Visible || s.opacity < 0.02f) return;
            if (a.TryCast<TextElement>() != null) return;

            var r = a.worldBound;
            if (r.width >= 1f && r.height >= 1f)
            {
                var layer = Layer(r.x - origin.x, r.y - origin.y, r.width, r.height);
                layer.style.backgroundColor = new StyleColor(s.backgroundColor);
                layer.style.borderTopWidth = new StyleFloat(s.borderTopWidth);
                layer.style.borderBottomWidth = new StyleFloat(s.borderBottomWidth);
                layer.style.borderLeftWidth = new StyleFloat(s.borderLeftWidth);
                layer.style.borderRightWidth = new StyleFloat(s.borderRightWidth);
                layer.style.borderTopColor = new StyleColor(s.borderTopColor);
                layer.style.borderBottomColor = new StyleColor(s.borderBottomColor);
                layer.style.borderLeftColor = new StyleColor(s.borderLeftColor);
                layer.style.borderRightColor = new StyleColor(s.borderRightColor);
                layer.style.borderTopLeftRadius = new StyleLength(s.borderTopLeftRadius);
                layer.style.borderTopRightRadius = new StyleLength(s.borderTopRightRadius);
                layer.style.borderBottomLeftRadius = new StyleLength(s.borderBottomLeftRadius);
                layer.style.borderBottomRightRadius = new StyleLength(s.borderBottomRightRadius);
                layer.style.opacity = new StyleFloat(s.opacity);

                var picture = s.backgroundImage;
                if (HasPicture(picture))
                {
                    if (b != null && SamePicture(picture, b.resolvedStyle.backgroundImage))
                    {
                        layer.style.backgroundImage = new StyleBackground(picture);
                        layer.style.unityBackgroundImageTintColor = new StyleColor(s.unityBackgroundImageTintColor);
                        try { layer.style.backgroundSize = new StyleBackgroundSize(s.backgroundSize); } catch { }
                    }
                    else if (!icon)
                    {
                        icon = true;
                        layer.style.backgroundImage = new StyleBackground(GetIconTexture());
                        layer.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Contain));
                    }
                }
                into.Add(layer);
            }

            for (int i = 0; i < Kids(a); i++)
                Layers(Kid(a, i), b != null && i < Kids(b) ? Kid(b, i) : null, origin, into, ref icon);
        }

        private UnityEngine.Texture2D GetIconTexture()
        {
            if (_iconTexture != null) return _iconTexture;

            // Crisp 32x32 bag/chest emblem in emerald & gold matching Dofus QoL theme
            const int size = 32;
            var tex = new UnityEngine.Texture2D(size, size, UnityEngine.TextureFormat.RGBA32, false);
            var clear = new UnityEngine.Color(0f, 0f, 0f, 0f);
            var gold = new UnityEngine.Color(0.96f, 0.80f, 0.32f, 1f);
            var emerald = new UnityEngine.Color(0.18f, 0.78f, 0.56f, 1f);
            var dark = new UnityEngine.Color(0.10f, 0.24f, 0.22f, 1f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    var c = clear;
                    bool inBody = x >= 6 && x <= 25 && y >= 6 && y <= 21;
                    bool inHandle = x >= 11 && x <= 20 && y >= 22 && y <= 26 && (x <= 12 || x >= 19 || y >= 25);
                    if (inBody)
                    {
                        bool border = x == 6 || x == 25 || y == 6 || y == 21;
                        bool clasp = x >= 14 && x <= 17 && y >= 13 && y <= 17;
                        bool strap = y == 16;
                        c = clasp ? gold : (border || strap ? gold : (y > 16 ? emerald : dark));
                    }
                    else if (inHandle)
                    {
                        c = gold;
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            tex.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
            _iconTexture = tex;
            return tex;
        }

        private static void Lit(VisualElement button, bool on)
        {
            try
            {
                var light = new List<VisualElement>();
                Named(button, LightName, light);
                foreach (var el in light)
                    el.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            }
            catch { }
        }

        private static VisualElement Layer(float left, float top, float width, float height)
        {
            var layer = new VisualElement();
            layer.pickingMode = PickingMode.Ignore;
            layer.style.position = new StyleEnum<Position>(Position.Absolute);
            layer.style.left = new StyleLength(left);
            layer.style.top = new StyleLength(top);
            layer.style.width = new StyleLength(width);
            layer.style.height = new StyleLength(height);
            return layer;
        }

        private static bool HasPicture(Background picture)
            => picture.texture != null || picture.sprite != null || picture.vectorImage != null || picture.renderTexture != null;

        private static bool SamePicture(Background a, Background b)
        {
            static IntPtr Ptr(UnityEngine.Object o) => o == null ? IntPtr.Zero : o.Pointer;
            return Ptr(a.texture) == Ptr(b.texture)
                   && Ptr(a.sprite) == Ptr(b.sprite)
                   && Ptr(a.vectorImage) == Ptr(b.vectorImage)
                   && Ptr(a.renderTexture) == Ptr(b.renderTexture);
        }

        private static int LayersSignature(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Object> documents)
        {
            int mark = documents.Length;
            for (int i = 0; i < documents.Length; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                if (root == null) continue;
                int kids = Kids(root);
                mark = mark * 31 + kids;
                for (int j = 0; j < kids; j++) mark = mark * 31 + Kids(Kid(root, j));
                var more = UQueryExtensions.Q(root, "gd_additionalBtns", (string)null);
                mark = mark * 31 + (more == null ? 0 : more.resolvedStyle.display == DisplayStyle.None ? 1 : 2);
            }
            return mark;
        }

        private static void GridsUnder(VisualElement element, List<VisualElement> into)
        {
            for (int i = 0; i < Kids(element); i++)
            {
                var child = Kid(element, i);
                if (child.TryCast<Il2CppCore.UILogic.Components.Slots.SlotGrid>() != null) into.Add(child);
                else GridsUnder(child, into);
            }
        }

        private static bool OfTheMenu(VisualElement grid)
        {
            if (grid.name != null && grid.name.IndexOf("btn", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (var up = grid.hierarchy.parent; up != null; up = up.hierarchy.parent)
            {
                if (up.name != null && (up.name.IndexOf("Banner", StringComparison.OrdinalIgnoreCase) >= 0
                                        || up.name.IndexOf("moreBtn", StringComparison.OrdinalIgnoreCase) >= 0
                                        || up.name.IndexOf("additional", StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;
            }
            return false;
        }

        private static void SlotsUnder(VisualElement element, List<VisualElement> into)
        {
            for (int i = 0; i < Kids(element); i++)
            {
                var child = Kid(element, i);
                if (child.name == ButtonName || child.name == "JondoHeroesMenuButton") continue;
                if (child.TryCast<Il2CppCore.UILogic.Components.Slots.Slot>() != null) into.Add(child);
                else SlotsUnder(child, into);
            }
        }

        private static int Shows(VisualElement element)
        {
            if (element.resolvedStyle.display == DisplayStyle.None || element.resolvedStyle.visibility != Visibility.Visible) return 0;
            int count = 1;
            try
            {
                var picture = element.resolvedStyle.backgroundImage;
                if (HasPicture(picture)) count++;
            }
            catch { }
            for (int i = 0; i < Kids(element); i++) count += Shows(Kid(element, i));
            return count;
        }

        private static void Named(VisualElement element, string name, List<VisualElement> into)
        {
            for (int i = 0; i < Kids(element); i++) Named(Kid(element, i), name, into);
            if (element.name == name) into.Add(element);
        }

        private static int Kids(VisualElement element) => element.hierarchy.childCount;
        private static VisualElement Kid(VisualElement element, int i) => element.hierarchy.ElementAt(i);
    }
}
