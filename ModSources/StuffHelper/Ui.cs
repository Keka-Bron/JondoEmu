using System;
using System.Collections.Generic;
using Il2CppCore.DataCenter.Metadata.Item;
using Il2CppCore.UILogic.Components;
using Il2CppCore.UILogic.Components.Figma;
using Il2CppInterop.Runtime;
using MelonLoader;
using StuffHelper.Core;
using UnityEngine.UIElements;

namespace StuffHelper
{
    /// <summary>The client's interface pieces this window is made of, as the Headhunters' and JondoFix's are.</summary>
    public static class Ui
    {
        public static Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntry NoIcon()
            => new Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntry();

        public static VisualElement Row()
        {
            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            return row;
        }

        public static DofusLabel Label(string text, bool bold = false)
        {
            var label = new DofusLabel();
            label.text = text;
            label.AddToClassList("textShort_largeRegular");
            label.AddToClassList("textColor_white_white100");
            if (bold) label.style.unityFontStyleAndWeight = new StyleEnum<UnityEngine.FontStyle>(UnityEngine.FontStyle.Bold);
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            label.style.marginBottom = new StyleLength(4f);
            return label;
        }

        public static VisualElement Button(Il2CppSystem.Action click, string text, bool strong)
        {
            var button = new VisualElement();
            button.style.flexShrink = new StyleFloat(0f);
            button.style.paddingLeft = new StyleLength(16f);
            button.style.paddingRight = new StyleLength(16f);
            button.style.paddingTop = new StyleLength(8f);
            button.style.paddingBottom = new StyleLength(8f);
            button.style.marginTop = new StyleLength(6f);
            button.style.marginRight = new StyleLength(8f);
            button.style.backgroundColor = new StyleColor(strong ? Strong : Plain);
            button.style.borderTopLeftRadius = new StyleLength(6f);
            button.style.borderTopRightRadius = new StyleLength(6f);
            button.style.borderBottomLeftRadius = new StyleLength(6f);
            button.style.borderBottomRightRadius = new StyleLength(6f);
            var label = Label(text, true);
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            label.style.color = new StyleColor(strong ? UnityEngine.Color.white : LightText);
            label.style.marginBottom = new StyleLength(0f);
            button.Add(label);
            button.AddManipulator(new Clickable(click).Cast<IManipulator>());
            return button;
        }

        public static Il2CppSystem.Action Do(Action action)
            => DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(() =>
            {
                try { action(); }
                catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] {ex.Message}"); }
            }));

        /// <summary>The layer the client opens its own windows on (RootHigh), else the top document's root.</summary>
        public static VisualElement FindLayer()
        {
            VisualElement high = null, topRoot = null;
            float topOrder = float.MinValue;
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length; i++)
            {
                var document = documents[i]?.TryCast<UIDocument>();
                var root = document?.rootVisualElement;
                if (root == null) continue;
                if (high == null)
                {
                    var named = UQueryExtensions.Q(root, "RootHigh", (string)null);
                    if (named != null && named.panel != null) high = named;
                }
                float width = root.resolvedStyle.width;
                if (!float.IsNaN(width) && width > 0 && document.sortingOrder >= topOrder)
                {
                    topOrder = document.sortingOrder;
                    topRoot = root;
                }
            }
            return high ?? topRoot;
        }

        public static void KeepEvents(VisualElement window)
        {
            try { window.RegisterCallback<PointerDownEvent>(Stop<PointerDownEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { window.RegisterCallback<PointerUpEvent>(Stop<PointerUpEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { window.RegisterCallback<MouseDownEvent>(Stop<MouseDownEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { window.RegisterCallback<MouseUpEvent>(Stop<MouseUpEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { window.RegisterCallback<ClickEvent>(Stop<ClickEvent>(), TrickleDown.NoTrickleDown); } catch { }
            try { window.RegisterCallback<WheelEvent>(Stop<WheelEvent>(), TrickleDown.NoTrickleDown); } catch { }
        }

        private static EventCallback<T> Stop<T>() where T : EventBase<T>, new()
            => DelegateSupport.ConvertDelegate<EventCallback<T>>(new Action<T>(e =>
            {
                try { e.StopPropagation(); } catch { }
            }));

        // ─── The mouse is the window's ───────────────────────────────────────────────────

        private static bool _guardInstalled;
        private static VisualElement _window;

        /// <summary>Whether the pointer is on the window.</summary>
        private static bool PointerOver
        {
            get
            {
                try { return _window != null && Pointer(out var at) && _window.worldBound.Contains(at); }
                catch { return false; }
            }
        }

        /// <summary>Where the pointer is, on the window's panel.</summary>
        public static bool Pointer(out UnityEngine.Vector2 at)
        {
            at = default;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var panel = _window?.panel;
            if (mouse == null || panel == null) return false;
            var screen = mouse.position.ReadValue();
            at = RuntimePanelUtils.ScreenToPanel(panel, new UnityEngine.Vector2(screen.x, UnityEngine.Screen.height - screen.y));
            return true;
        }

        /// <summary>
        /// A click on the window is not a click on the map: while the pointer is on it the game's
        /// InputUtility says «over the interface» and reports no button, as JondoFix's windows do.
        /// </summary>
        public static void Guard(VisualElement window)
        {
            _window = window;
            if (_guardInstalled) return;
            _guardInstalled = true;
            var harmony = new HarmonyLib.Harmony("jondo.stuffhelper.input");
            var overUi = new HarmonyLib.HarmonyMethod(typeof(Ui).GetMethod(nameof(SayOverUi)));
            var noButton = new HarmonyLib.HarmonyMethod(typeof(Ui).GetMethod(nameof(SayNoButton)));
            var type = typeof(Il2CppAnkama.Utilities.InputUtility);
            void Patch(string name, HarmonyLib.HarmonyMethod postfix)
            {
                try
                {
                    var method = HarmonyLib.AccessTools.Method(type, name);
                    if (method != null) harmony.Patch(method, postfix: postfix);
                }
                catch (Exception ex)
                {
                    MelonLogger.Warning($"[StuffHelper] InputUtility.{name} not guarded: {ex.Message}");
                }
            }
            Patch("get_isPointerOverUI", overUi);
            foreach (string name in new[] { "GetPointerDown", "IsPointerDown", "GetPointerUp", "GetSecondaryDown", "IsSecondaryDown",
                                            "GetSecondaryUp", "GetTertiaryDown", "IsTertiaryDown", "GetTertiaryUp" })
                Patch(name, noButton);
        }

        public static void SayOverUi(ref bool __result)
        {
            if (PointerOver) __result = true;
        }

        public static void SayNoButton(ref bool __result)
        {
            if (PointerOver) __result = false;
        }

        // ─── Colours, icons ──────────────────────────────────────────────────────────────

        private static readonly UnityEngine.Color LightText = new UnityEngine.Color(0.93f, 0.90f, 0.82f, 1f);
        private static readonly UnityEngine.Color Plain = new UnityEngine.Color(0.30f, 0.20f, 0.12f, 0.95f);
        private static readonly UnityEngine.Color Strong = new UnityEngine.Color(0.55f, 0.12f, 0.08f, 0.95f);
        private static readonly UnityEngine.Color Green = new UnityEngine.Color(0.45f, 0.90f, 0.40f, 1f);
        private static readonly UnityEngine.Color Yellow = new UnityEngine.Color(1f, 0.85f, 0.30f, 1f);
        private static readonly UnityEngine.Color Red = new UnityEngine.Color(1f, 0.42f, 0.38f, 1f);

        /// <summary>
        /// Worn green, stored yellow, missing red. A resource already in the bag is as good as it gets, so it is green;
        /// what is to be crafted is neither.
        /// </summary>
        public static UnityEngine.Color ColorOf(Place place, bool resource) => place switch
        {
            Place.Worn => Green,
            Place.Bag => resource ? Green : Yellow,
            Place.HavenBag or Place.Bank => Yellow,
            Place.Missing => Red,
            _ => LightText,
        };

        public static void Border(VisualElement element, UnityEngine.Color color, float width)
        {
            element.style.borderTopWidth = element.style.borderBottomWidth = element.style.borderLeftWidth = element.style.borderRightWidth = new StyleFloat(width);
            element.style.borderTopColor = element.style.borderBottomColor = element.style.borderLeftColor = element.style.borderRightColor = new StyleColor(color);
        }

        /// <summary>What an item gives and takes, as in the client's tooltips.</summary>
        public static readonly UnityEngine.Color Bonus = new UnityEngine.Color(0.53f, 0.85f, 0.36f, 1f);
        public static readonly UnityEngine.Color Malus = Red;

        // The icon each empty slot has on the client's character sheet (its EquipmentComponent).
        private static readonly Dictionary<int, FigmaIcons> SlotIcons = new Dictionary<int, FigmaIcons>
        {
            [StuffSlots.Amulet] = FigmaIcons.amulet, [StuffSlots.Weapon] = FigmaIcons.weapon, [StuffSlots.LeftRing] = FigmaIcons.ring,
            [StuffSlots.Belt] = FigmaIcons.belt, [StuffSlots.RightRing] = FigmaIcons.ring, [StuffSlots.Boots] = FigmaIcons.boots,
            [StuffSlots.Hat] = FigmaIcons.helmet, [StuffSlots.Cloak] = FigmaIcons.cape, [StuffSlots.Pet] = FigmaIcons.familiar,
            [StuffSlots.Shield] = FigmaIcons.shield,
        };

        /// <summary>A slot with nothing in it: the outline of what goes there.</summary>
        public static VisualElement EmptySlot(int slot, float size)
        {
            var place = new VisualElement { pickingMode = PickingMode.Ignore };
            place.style.width = place.style.height = new StyleLength(size);
            place.style.alignItems = new StyleEnum<Align>(Align.Center);
            place.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            try
            {
                var icon = new DofusIcon();
                icon.prefersBig = true;
                icon.icon = SlotIcons.TryGetValue(slot, out var known) ? known : FigmaIcons.dofus;
                icon.style.unityBackgroundScaleMode = new StyleEnum<UnityEngine.ScaleMode>(UnityEngine.ScaleMode.ScaleToFit);
                icon.style.width = icon.style.height = icon.style.minWidth = icon.style.minHeight = new StyleLength(size * 0.6f);
                icon.style.flexShrink = new StyleFloat(0f);
                icon.style.opacity = new StyleFloat(0.4f);
                icon.pickingMode = PickingMode.Ignore;
                place.Add(icon);
            }
            catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] No picture for an empty slot: {ex.Message}"); }
            return place;
        }

        private static bool _icons = true;

        /// <summary>A square with the item's picture, empty when it has none.</summary>
        public static VisualElement Icon(int gid, float size)
        {
            var place = new VisualElement();
            place.style.width = new StyleLength(size);
            place.style.height = new StyleLength(size);
            place.style.flexShrink = new StyleFloat(0f);
            place.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            place.pickingMode = PickingMode.Ignore;
            int icon = gid > 0 && _icons ? ItemData.GetItemById(gid)?.iconId ?? 0 : 0;
            if (icon <= 0) return place;
            try
            {
                var tile = new Il2CppCore.UILogic.Components.Slots.Tile();
                tile.imgAddress = new Il2CppAnkama.AddressableUtilities.Runtime.AddressableEntry(
                    Il2CppCore.UILogic.Admin.AdminSelectItemUI.FindIconAddressableEntryType(Il2CppCore.UILogic.Admin.AdminSelectItemUI.ResourceType.Item), icon);
                tile.pickingMode = PickingMode.Ignore;
                tile.style.width = new StyleLength(size);
                tile.style.height = new StyleLength(size);
                place.Add(tile);
            }
            catch (Exception ex)
            {
                _icons = false;
                MelonLogger.Warning($"[StuffHelper] No icons: {ex.Message}");
            }
            return place;
        }

        public static void Pad(VisualElement element, float sides, float ends)
        {
            element.style.paddingLeft = element.style.paddingRight = new StyleLength(sides);
            element.style.paddingTop = element.style.paddingBottom = new StyleLength(ends);
        }

        public static void Clicked(VisualElement element, Action action)
            => element.AddManipulator(new Clickable(Do(action)).Cast<IManipulator>());
    }
}
