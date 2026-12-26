using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppCore.UILogic.Components.Figma;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Core
{
    internal interface IQoLModuleView
    {
        string Id { get; }
        string TitleKey { get; }
        bool IsEnabled(FeatureFlagsState flags);
        VisualElement BuildContent();
        void OnFlagsChanged(FeatureFlagsState flags);
        void Tick(float unscaledTime);
        void OnWindowClosed();
    }

    /// <summary>
    /// Native WindowFigma container for Dofus QoL with modular top tabs so future Stages 2, 3, and 4
    /// plug in without refactoring Stage 1.
    /// </summary>
    internal sealed class QoLMainWindow
    {
        private readonly FeatureFlagsState _flags;
        private readonly InputAndEscapeGuard _inputGuard;
        private readonly List<IQoLModuleView> _modules = new List<IQoLModuleView>();

        private WindowFigma _window;
        private VisualElement _tabsBar;
        private VisualElement _moduleContainer;
        private string _activeModuleId;
        private IQoLModuleView _mountedModule;

        private VisualElement _rootLayer;
        private EventCallback<MouseUpEvent> _rootMouseUpCb;
        private EventCallback<PointerUpEvent> _rootPointerUpCb;
        private bool _wasWindowDragging;

        public bool IsOpen => _window != null && _window.panel != null;
        public VisualElement WindowElement => _window;

        public QoLMainWindow(FeatureFlagsState flags, InputAndEscapeGuard inputGuard)
        {
            _flags = flags;
            _inputGuard = inputGuard;
        }

        public void RegisterModule(IQoLModuleView module)
        {
            if (module != null)
                _modules.Add(module);
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Open()
        {
            if (!_flags.Enabled || !_flags.HasAnyVisibleModule)
                return;

            if (IsOpen)
            {
                _window.BringToFront();
                return;
            }

            try
            {
                var layer = NativeUiHelper.FindRootLayer();
                if (layer == null) return;

                _inputGuard.InstallPointerGuard();

                float w = layer.resolvedStyle.width;
                float h = layer.resolvedStyle.height;
                float width = float.IsNaN(w) || w <= 0 ? 1840f : Math.Min(w - 24f, Math.Max(1840f, w * 0.94f));
                float height = float.IsNaN(h) || h <= 0 ? 960f : Math.Min(h - 32f, Math.Max(940f, h * 0.90f));

                var window = new WindowFigma(true, LocalizationService.T("dofus_qol.title"), "", true);
                window.showCloseButton = true;
                window.name = "JondoDofusQoLWindow";
                window.style.position = new StyleEnum<Position>(Position.Absolute);
                window.style.width = new StyleLength(width);
                window.style.height = new StyleLength(height);
                window.style.left = new StyleLength(float.IsNaN(w) || w <= 0 ? 60f : Math.Max(0f, (w - width) / 2f));
                window.style.top = new StyleLength(float.IsNaN(h) || h <= 0 ? 16f : Math.Max(0f, (h - height) / 2f));

                var accent = new VisualElement();
                accent.style.height = new StyleLength(3f);
                accent.style.backgroundColor = new StyleColor(NativeUiHelper.AccentEmerald);
                window.Add(accent);

                var shell = new VisualElement();
                shell.style.flexGrow = new StyleFloat(1f);
                shell.style.backgroundColor = new StyleColor(NativeUiHelper.PanelBg);
                shell.style.paddingLeft = shell.style.paddingRight = new StyleLength(12f);
                shell.style.paddingTop = new StyleLength(8f);
                shell.style.paddingBottom = new StyleLength(10f);

                _tabsBar = new VisualElement();
                _tabsBar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                _tabsBar.style.alignItems = new StyleEnum<Align>(Align.Center);
                _tabsBar.style.marginBottom = new StyleLength(8f);
                _tabsBar.style.paddingBottom = new StyleLength(6f);
                _tabsBar.style.borderBottomWidth = new StyleFloat(1f);
                _tabsBar.style.borderBottomColor = new StyleColor(NativeUiHelper.BorderSubtle);
                shell.Add(_tabsBar);

                _moduleContainer = new VisualElement();
                _moduleContainer.style.flexGrow = new StyleFloat(1f);
                shell.Add(_moduleContainer);

                window.Add(shell);

                layer.Add(window);
                window.BringToFront();
                NativeUiHelper.KeepPointerEventsInside(shell);

                var closeBtn = window.header?.rightButton;
                if (closeBtn != null)
                    closeBtn.add_Clicked(NativeUiHelper.ToIl2CppAction(Close));

                _window = window;
                _rootLayer = layer;
                _wasWindowDragging = false;

                _rootMouseUpCb = DelegateSupport.ConvertDelegate<EventCallback<MouseUpEvent>>(
                    new Action<MouseUpEvent>(_ =>
                    {
                        if (_window != null && !IsWindowDragging())
                            ResetWindowDragCursor();
                    }));
                _rootPointerUpCb = DelegateSupport.ConvertDelegate<EventCallback<PointerUpEvent>>(
                    new Action<PointerUpEvent>(_ =>
                    {
                        if (_window != null && !IsWindowDragging())
                            ResetWindowDragCursor();
                    }));

                try { _rootLayer.RegisterCallback(_rootMouseUpCb, TrickleDown.NoTrickleDown); } catch { }
                try { _rootLayer.RegisterCallback(_rootPointerUpCb, TrickleDown.NoTrickleDown); } catch { }

                if (window.header != null)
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

                RebuildTabsAndBody();
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[DofusQoL] Could not open window: {ex.Message}");
                Close();
            }
        }

        public void Close()
        {
            if (_rootLayer != null)
            {
                try { if (_rootMouseUpCb != null) _rootLayer.UnregisterCallback(_rootMouseUpCb, TrickleDown.NoTrickleDown); } catch { }
                try { if (_rootPointerUpCb != null) _rootLayer.UnregisterCallback(_rootPointerUpCb, TrickleDown.NoTrickleDown); } catch { }
                _rootLayer = null;
            }
            _rootMouseUpCb = null;
            _rootPointerUpCb = null;

            ResetWindowDragCursor();

            if (_window != null)
            {
                try { _window.RemoveFromHierarchy(); } catch { }
            }
            _window = null;
            _wasWindowDragging = false;
            _tabsBar = null;
            _moduleContainer = null;
            _mountedModule = null;

            foreach (var module in _modules)
            {
                try { module.OnWindowClosed(); } catch { }
            }
        }

        public void OnFlagsChanged()
        {
            if (!_flags.Enabled || !_flags.HasAnyVisibleModule)
            {
                if (IsOpen) Close();
                return;
            }

            if (!IsOpen) return;

            RebuildTabsAndBody();
            var active = GetActiveModule();
            active?.OnFlagsChanged(_flags);
        }

        public void Tick(float unscaledTime)
        {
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

            GetActiveModule()?.Tick(unscaledTime);
        }

        private bool IsWindowDragging()
        {
            try
            {
                var dragger = _window?.m_movableManipulator?.TryCast<Il2CppCore.UILogic.Components.Manipulators.ElementDragger>();
                return dragger != null && dragger.m_active;
            }
            catch { return false; }
        }

        private void ResetWindowDragCursor()
        {
            try
            {
                Il2CppCore.UILogic.DofusCursor.SetLockState(false);
                if (_window == null) return;

                ClearCursorKey(_window);

                var header = _window.header;
                if (header != null)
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
            if (el == null) return;
            try { Il2CppCore.UILogic.DofusCursor.RemoveCursor(Il2CppCore.UILogic.CursorLayerEnum.UI, el); }
            catch { }
        }

        private void RebuildTabsAndBody()
        {
            if (_tabsBar == null || _moduleContainer == null) return;

            var enabledModules = _modules.Where(m => m.IsEnabled(_flags)).ToList();
            if (enabledModules.Count == 0)
            {
                Close();
                return;
            }

            if (string.IsNullOrEmpty(_activeModuleId) || !enabledModules.Any(m => m.Id == _activeModuleId))
                _activeModuleId = enabledModules[0].Id;

            _tabsBar.Clear();
            foreach (var mod in enabledModules)
            {
                bool active = mod.Id == _activeModuleId;
                var bg = active ? NativeUiHelper.CardSelectedBg : NativeUiHelper.CardBg;
                string id = mod.Id;
                var tabBtn = NativeUiHelper.MakeButton(() => SelectModule(id), LocalizationService.T(mod.TitleKey), bg, true, 17f);
                tabBtn.style.marginRight = new StyleLength(10f);
                tabBtn.style.paddingLeft = tabBtn.style.paddingRight = new StyleLength(16f);
                tabBtn.style.paddingTop = tabBtn.style.paddingBottom = new StyleLength(8f);
                NativeUiHelper.SetBorder(tabBtn, 1f, active ? NativeUiHelper.AccentEmerald : NativeUiHelper.BorderSubtle);
                _tabsBar.Add(tabBtn);
            }

            if (_mountedModule != null)
            {
                try { _mountedModule.OnWindowClosed(); } catch { }
                _mountedModule = null;
            }

            _moduleContainer.Clear();
            var selected = GetActiveModule();
            if (selected != null)
            {
                _mountedModule = selected;
                _moduleContainer.Add(selected.BuildContent());
            }
        }

        private void SelectModule(string id)
        {
            if (_activeModuleId == id) return;
            _activeModuleId = id;
            RebuildTabsAndBody();
        }

        private IQoLModuleView GetActiveModule()
        {
            return _modules.FirstOrDefault(m => m.Id == _activeModuleId && m.IsEnabled(_flags))
                   ?? _modules.FirstOrDefault(m => m.IsEnabled(_flags));
        }
    }
}
