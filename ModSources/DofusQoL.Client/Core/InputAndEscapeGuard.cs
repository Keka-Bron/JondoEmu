using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Core
{
    /// <summary>
    /// Handles ESC closing, optional Ctrl+Q toggle, and Harmony InputUtility patches
    /// so clicks over the Dofus QoL window never click through onto the game map.
    /// </summary>
    internal sealed class InputAndEscapeGuard
    {
        private static Func<VisualElement> _getProtectedElement;
        private static Func<bool> _isDragActive;

        private readonly Action _onToggleShortcut;
        private readonly Action _onEscapePressed;

        private bool _guardInstalled;
        private bool _inputHooked;
        private volatile bool _togglePressed;
        private volatile bool _escapePressed;
        private bool _comboDown;
        private bool _escapeDown;

        private static readonly int StateEvent = FourCC("STAT");
        private static readonly int KeyboardState = FourCC("KEYS");

        public InputAndEscapeGuard(
            Func<VisualElement> getProtectedElement,
            Func<bool> isDragActive,
            Action onToggleShortcut,
            Action onEscapePressed)
        {
            _getProtectedElement = getProtectedElement;
            _isDragActive = isDragActive;
            _onToggleShortcut = onToggleShortcut;
            _onEscapePressed = onEscapePressed;
        }

        public void InstallKeyHook()
        {
            try
            {
                var listener = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<UnityEngine.InputSystem.LowLevel.InputEventPtr, UnityEngine.InputSystem.InputDevice>>(
                    new Action<UnityEngine.InputSystem.LowLevel.InputEventPtr, UnityEngine.InputSystem.InputDevice>(OnInputEvent));
                UnityEngine.InputSystem.InputSystem.onEvent += listener;
                _inputHooked = true;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[DofusQoL] Keyboard hook fallback active: {ex.Message}");
            }
        }

        public void InstallPointerGuard()
        {
            if (_guardInstalled) return;
            _guardInstalled = true;

            try
            {
                var harmony = new HarmonyLib.Harmony("jondo.dofusqol.input");
                var overUi = new HarmonyLib.HarmonyMethod(typeof(InputAndEscapeGuard).GetMethod(nameof(SayOverUi)));
                var noButton = new HarmonyLib.HarmonyMethod(typeof(InputAndEscapeGuard).GetMethod(nameof(SayNoButton)));
                var type = typeof(Il2CppAnkama.Utilities.InputUtility);

                void Patch(string name, HarmonyLib.HarmonyMethod postfix)
                {
                    try
                    {
                        var method = HarmonyLib.AccessTools.Method(type, name);
                        if (method != null) harmony.Patch(method, postfix: postfix);
                    }
                    catch { }
                }

                Patch("get_isPointerOverUI", overUi);
                foreach (string name in new[]
                {
                    "GetPointerDown", "IsPointerDown", "GetPointerUp",
                    "GetSecondaryDown", "IsSecondaryDown", "GetSecondaryUp",
                    "GetTertiaryDown", "IsTertiaryDown", "GetTertiaryUp"
                })
                {
                    Patch(name, noButton);
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[DofusQoL] Pointer guard warning: {ex.Message}");
            }
        }

        public void Tick(bool windowOpen)
        {
            if (_escapePressed)
            {
                _escapePressed = false;
                if (windowOpen)
                    _onEscapePressed?.Invoke();
            }

            if (_togglePressed)
            {
                _togglePressed = false;
                if (!IsTyping())
                    _onToggleShortcut?.Invoke();
            }
            else if (!_inputHooked)
            {
                if (windowOpen && FallbackEscapePressed())
                    _onEscapePressed?.Invoke();
                else if (FallbackShortcutPressed() && !IsTyping())
                    _onToggleShortcut?.Invoke();
            }
        }

        public static bool PointerBlocked
        {
            get
            {
                if (_isDragActive != null && _isDragActive()) return true;
                var el = _getProtectedElement?.Invoke();
                return NativeUiHelper.IsElementAlive(el) && NativeUiHelper.IsPointerOver(el);
            }
        }

        public static void SayOverUi(ref bool __result)
        {
            if (PointerBlocked) __result = true;
        }

        public static void SayNoButton(ref bool __result)
        {
            if (PointerBlocked) __result = false;
        }

        private static bool FallbackShortcutPressed()
        {
            try
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                return kb != null && kb.iKey.wasPressedThisFrame
                       && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
            }
            catch
            {
                return false;
            }
        }

        private static bool FallbackEscapePressed()
        {
            try
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                return kb != null && kb.escapeKey.wasPressedThisFrame;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsTyping()
        {
            try
            {
                var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
                for (int i = 0; i < documents.Length; i++)
                {
                    if (!NativeUiHelper.IsUnityObjectAlive(documents[i])) continue;
                    var doc = documents[i].TryCast<UIDocument>();
                    if (!NativeUiHelper.IsUnityObjectAlive(doc)) continue;
                    var root = doc.rootVisualElement;
                    if (!NativeUiHelper.IsElementAlive(root)) continue;
                    var focused = root.panel?.focusController?.focusedElement;
                    if (focused == null) continue;
                    string typeName = focused.GetIl2CppType().Name;
                    if (typeName.Contains("Text") || typeName.Contains("Input")) return true;
                }
            }
            catch { }
            return false;
        }

        private static int FourCC(string s) => (s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3];

        private static unsafe bool IsKeyDown(IntPtr e, UnityEngine.InputSystem.Key key)
        {
            int k = (int)key;
            return (Marshal.ReadByte(e, 24 + k / 8) & (1 << (k % 8))) != 0;
        }

        private unsafe void OnInputEvent(
            UnityEngine.InputSystem.LowLevel.InputEventPtr input,
            UnityEngine.InputSystem.InputDevice device)
        {
            try
            {
                var keyboard = UnityEngine.InputSystem.Keyboard.current;
                if (keyboard == null || device == null || device.deviceId != keyboard.deviceId) return;
                IntPtr held = (IntPtr)input.ToPointer();
                if (held == IntPtr.Zero) return;
                IntPtr e = Marshal.ReadIntPtr(held);
                if (e == IntPtr.Zero || Marshal.ReadInt32(e) != StateEvent || Marshal.ReadInt32(e, 20) != KeyboardState)
                    return;

                bool ctrl = IsKeyDown(e, UnityEngine.InputSystem.Key.LeftCtrl) || IsKeyDown(e, UnityEngine.InputSystem.Key.RightCtrl);
                bool iDown = IsKeyDown(e, UnityEngine.InputSystem.Key.I);
                bool combo = ctrl && iDown;
                bool comboPressed = combo && !_comboDown;
                _comboDown = combo;

                if (combo)
                {
                    Marshal.WriteInt32(e, 16, Marshal.ReadInt32(e, 16) | unchecked((int)0x80000000));
                    if (comboPressed) _togglePressed = true;
                    return;
                }

                bool esc = IsKeyDown(e, UnityEngine.InputSystem.Key.Escape);
                bool escPressed = esc && !_escapeDown;
                _escapeDown = esc;
                bool isOpen = _getProtectedElement?.Invoke() != null;
                if (esc && isOpen)
                {
                    Marshal.WriteInt32(e, 16, Marshal.ReadInt32(e, 16) | unchecked((int)0x80000000));
                    if (escPressed) _escapePressed = true;
                }
            }
            catch { }
        }
    }
}
