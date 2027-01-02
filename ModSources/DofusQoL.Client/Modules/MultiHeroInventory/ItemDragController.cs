using System;
using System.Collections.Generic;
using DofusQoL.Client.Core;
using Il2CppInterop.Runtime;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Modules.MultiHeroInventory
{
    internal sealed class ItemDragController
    {
        public sealed class DropTarget
        {
            public long CharacterId { get; set; }
            public VisualElement Element { get; set; }
            public bool InFight { get; set; }
            public Action<bool> OnHighlight { get; set; }
        }

        private const float DragThresholdPx = 6f;

        private readonly Func<bool> _isDragAllowed;
        private readonly Func<int> _getQuantityToMove;
        private readonly Func<long, long, List<long>> _resolveDraggedUids;
        private readonly Action<long, long, List<long>, int> _onDropItems;

        private bool _pointerHeld;
        private bool _dragging;
        private long _sourceCharId;
        private long _objectUid;
        private int _iconId;
        private int _stackQuantity;
        private List<long> _draggedUids = new List<long>();
        private UnityEngine.Vector2 _startScreenPos;

        private VisualElement _rootLayer;
        private VisualElement _ghost;
        private readonly List<DropTarget> _targets = new List<DropTarget>();
        private DropTarget _highlighted;

        private EventCallback<PointerMoveEvent> _moveHandler;
        private EventCallback<PointerUpEvent> _upHandler;

        public bool IsDragging => _dragging;

        public ItemDragController(
            Func<bool> isDragAllowed,
            Func<int> getQuantityToMove,
            Func<long, long, List<long>> resolveDraggedUids,
            Action<long, long, List<long>, int> onDropItems)
        {
            _isDragAllowed = isDragAllowed;
            _getQuantityToMove = getQuantityToMove;
            _resolveDraggedUids = resolveDraggedUids;
            _onDropItems = onDropItems;
        }

        public void SetDropTargets(IEnumerable<DropTarget> targets)
        {
            ClearHighlight();
            _targets.Clear();
            if (targets != null)
                _targets.AddRange(targets);
        }

        public void AttachSlot(VisualElement slot, long sourceCharId, long uid, int iconId, int quantity, bool canDrag)
        {
            if (!canDrag) return;

            slot.RegisterCallback<PointerDownEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                new Action<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    if (e.ctrlKey || e.shiftKey) return;
                    if (e.clickCount >= 2) return;
                    if (_isDragAllowed != null && !_isDragAllowed()) return;

                    BeginHold(sourceCharId, uid, iconId, quantity, e.position);
                })), TrickleDown.NoTrickleDown);
        }

        public void CancelDrag()
        {
            _pointerHeld = false;
            _dragging = false;
            _draggedUids.Clear();
            ClearHighlight();
            DetachRootListeners();
            RemoveGhost();
        }

        private void BeginHold(long sourceCharId, long uid, int iconId, int quantity, UnityEngine.Vector3 panelPos)
        {
            CancelDrag();

            _pointerHeld = true;
            _dragging = false;
            _sourceCharId = sourceCharId;
            _objectUid = uid;
            _iconId = iconId;
            _stackQuantity = quantity;
            _draggedUids = _resolveDraggedUids != null
                ? _resolveDraggedUids(sourceCharId, uid)
                : new List<long> { uid };
            if (_draggedUids == null || _draggedUids.Count == 0)
                _draggedUids = new List<long> { uid };

            _startScreenPos = new UnityEngine.Vector2(panelPos.x, panelPos.y);

            _rootLayer = NativeUiHelper.FindRootLayer();
            if (_rootLayer == null)
            {
                _pointerHeld = false;
                return;
            }

            _moveHandler ??= DelegateSupport.ConvertDelegate<EventCallback<PointerMoveEvent>>(new Action<PointerMoveEvent>(OnPointerMove));
            _upHandler ??= DelegateSupport.ConvertDelegate<EventCallback<PointerUpEvent>>(new Action<PointerUpEvent>(OnPointerUp));

            _rootLayer.RegisterCallback(_moveHandler, TrickleDown.TrickleDown);
            _rootLayer.RegisterCallback(_upHandler, TrickleDown.TrickleDown);
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (!_pointerHeld) return;

            var pos = new UnityEngine.Vector2(e.position.x, e.position.y);
            if (!_dragging)
            {
                if (UnityEngine.Vector2.Distance(pos, _startScreenPos) < DragThresholdPx)
                    return;

                _dragging = true;
                CreateGhost(pos);
            }

            UpdateGhostPosition(pos);
            UpdateTargetHighlight(pos);
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!_pointerHeld) return;

            bool wasDragging = _dragging;
            long src = _sourceCharId;
            var uids = new List<long>(_draggedUids);
            int stackQty = _stackQuantity;
            var dropTarget = FindTargetAt(new UnityEngine.Vector2(e.position.x, e.position.y));

            CancelDrag();

            if (wasDragging && dropTarget != null && dropTarget.CharacterId != src && !dropTarget.InFight)
            {
                int requested = _getQuantityToMove != null ? _getQuantityToMove() : 0;
                int qty = uids.Count == 1
                    ? (requested <= 0 ? stackQty : Math.Min(requested, stackQty))
                    : requested;
                _onDropItems?.Invoke(src, dropTarget.CharacterId, uids, qty);
            }
        }

        private void CreateGhost(UnityEngine.Vector2 pos)
        {
            if (_rootLayer == null) return;

            _ghost = new VisualElement();
            _ghost.pickingMode = PickingMode.Ignore;
            _ghost.style.position = new StyleEnum<Position>(Position.Absolute);
            _ghost.style.width = _ghost.style.height = new StyleLength(64f);
            _ghost.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.10f, 0.14f, 0.22f, 0.94f));
            _ghost.style.alignItems = new StyleEnum<Align>(Align.Center);
            _ghost.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            NativeUiHelper.Round(_ghost, 5f);
            NativeUiHelper.SetBorder(_ghost, 2f, _draggedUids.Count > 1 ? NativeUiHelper.AccentGold : NativeUiHelper.AccentEmerald);

            var tile = NativeUiHelper.IconTile(_iconId, 52f);
            _ghost.Add(tile);

            if (_draggedUids.Count > 1)
            {
                var badge = NativeUiHelper.Label($"×{_draggedUids.Count}", 15f, true, NativeUiHelper.AccentGold);
                badge.pickingMode = PickingMode.Ignore;
                badge.style.position = new StyleEnum<Position>(Position.Absolute);
                badge.style.right = new StyleLength(3f);
                badge.style.bottom = new StyleLength(2f);
                badge.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.04f, 0.06f, 0.10f, 0.88f));
                badge.style.paddingLeft = badge.style.paddingRight = new StyleLength(4f);
                NativeUiHelper.Round(badge, 3f);
                _ghost.Add(badge);
            }

            _rootLayer.Add(_ghost);
            _ghost.BringToFront();
            UpdateGhostPosition(pos);
        }

        private void UpdateGhostPosition(UnityEngine.Vector2 panelPos)
        {
            if (_ghost == null || _rootLayer == null) return;
            var rootBounds = _rootLayer.worldBound;
            _ghost.style.left = new StyleLength(panelPos.x - rootBounds.x - 32f);
            _ghost.style.top = new StyleLength(panelPos.y - rootBounds.y - 32f);
        }

        private void UpdateTargetHighlight(UnityEngine.Vector2 panelPos)
        {
            var found = FindTargetAt(panelPos);
            if (ReferenceEquals(found, _highlighted)) return;

            ClearHighlight();
            if (found != null && found.CharacterId != _sourceCharId && !found.InFight)
            {
                _highlighted = found;
                found.OnHighlight?.Invoke(true);
            }
        }

        private void ClearHighlight()
        {
            if (_highlighted != null)
            {
                try { _highlighted.OnHighlight?.Invoke(false); } catch { }
            }
            _highlighted = null;
        }

        private DropTarget FindTargetAt(UnityEngine.Vector2 panelPos)
        {
            foreach (var target in _targets)
            {
                if (target?.Element == null || target.Element.panel == null) continue;
                if (target.Element.worldBound.Contains(panelPos))
                    return target;
            }
            return null;
        }

        private void RemoveGhost()
        {
            if (_ghost != null)
            {
                try { _ghost.RemoveFromHierarchy(); } catch { }
                _ghost = null;
            }
        }

        private void DetachRootListeners()
        {
            if (_rootLayer != null)
            {
                try
                {
                    if (_moveHandler != null) _rootLayer.UnregisterCallback(_moveHandler, TrickleDown.TrickleDown);
                    if (_upHandler != null) _rootLayer.UnregisterCallback(_upHandler, TrickleDown.TrickleDown);
                }
                catch { }
            }
            _rootLayer = null;
        }
    }
}
