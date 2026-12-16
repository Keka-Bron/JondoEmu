using System;
using System.Collections.Generic;
using System.Linq;
using DofusQoL.Client.Core;
using UnityEngine.UIElements;

namespace DofusQoL.Client.Modules.MultiHeroInventory
{
    internal sealed class TeamMemberChoice
    {
        public long CharacterId { get; set; }
        public string Name { get; set; }
        public bool IsMaster { get; set; }
    }

    internal sealed class InventoryActionBar
    {
        private VisualElement _dropdownMenu;

        public VisualElement Build(
            FeatureFlagsState flags,
            int selectedQuantity,
            bool lockModeActive,
            bool selectModeActive,
            int selectedItemsCount,
            bool hasOppositeCharacter,
            bool showEquipButton,
            bool focusedIsEquipped,
            List<TeamMemberChoice> sendTargets,
            long selectedSendTargetId,
            Action<int> onQuantityChanged,
            Action onToggleEquip,
            Action onToggleLockMode,
            Action onToggleSelectMode,
            Action onClearSelection,
            Action onMoveSelected,
            Action onGatherItems,
            Action<long> onSelectSendTarget,
            Action<long> onSendCategory)
        {
            CloseDropdown();

            var bar = new VisualElement();
            bar.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            bar.style.flexShrink = new StyleFloat(0f);
            bar.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            bar.style.paddingLeft = bar.style.paddingRight = new StyleLength(8f);
            bar.style.paddingTop = new StyleLength(6f);
            bar.style.paddingBottom = new StyleLength(2f);
            bar.style.marginBottom = new StyleLength(6f);
            bar.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.10f, 0.12f, 0.18f, 0.96f));
            NativeUiHelper.Round(bar, 4f);
            NativeUiHelper.SetBorder(bar, 1f, NativeUiHelper.BorderSubtle);

            // Row 1: Quick quantity selector + multi-select controls
            var leftRow = new VisualElement();
            leftRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            leftRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            leftRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            leftRow.style.flexShrink = new StyleFloat(0f);

            var qtyLabel = NativeUiHelper.Label(LocalizationService.T("dofus_qol.inv.qty_label"), 14f, true, NativeUiHelper.MutedText);
            qtyLabel.style.marginRight = new StyleLength(6f);
            qtyLabel.style.marginBottom = new StyleLength(4f);
            leftRow.Add(qtyLabel);

            foreach (var (qtyVal, text) in new[]
            {
                (1, "1"),
                (10, "10"),
                (100, "100"),
                (0, LocalizationService.T("dofus_qol.inv.qty_all"))
            })
            {
                bool active = selectedQuantity == qtyVal;
                int captured = qtyVal;
                var qBtn = NativeUiHelper.MakeButton(
                    () => onQuantityChanged?.Invoke(captured),
                    text,
                    active ? NativeUiHelper.CardSelectedBg : NativeUiHelper.CardBg,
                    true,
                    14f);
                qBtn.style.paddingLeft = qBtn.style.paddingRight = new StyleLength(10f);
                qBtn.style.paddingTop = qBtn.style.paddingBottom = new StyleLength(5f);
                qBtn.style.marginRight = new StyleLength(6f);
                qBtn.style.marginBottom = new StyleLength(4f);
                NativeUiHelper.SetBorder(qBtn, 1f, active ? NativeUiHelper.AccentEmerald : NativeUiHelper.BorderSubtle);
                leftRow.Add(qBtn);
            }

            // Multi-select mode toggle (always available in Multi-Hero Inventory)
            bool showSelectActive = selectModeActive || selectedItemsCount > 0;
            string selText = selectedItemsCount > 0
                ? LocalizationService.T("dofus_qol.inv.select_mode_active", selectedItemsCount)
                : LocalizationService.T("dofus_qol.inv.select_mode");
            var selBtn = NativeUiHelper.MakeButton(
                () => onToggleSelectMode?.Invoke(),
                selText,
                showSelectActive ? new UnityEngine.Color(0.11f, 0.28f, 0.36f, 1f) : NativeUiHelper.CardBg,
                true,
                14f);
            selBtn.style.paddingLeft = selBtn.style.paddingRight = new StyleLength(10f);
            selBtn.style.paddingTop = selBtn.style.paddingBottom = new StyleLength(5f);
            selBtn.style.marginRight = new StyleLength(6f);
            selBtn.style.marginBottom = new StyleLength(4f);
            NativeUiHelper.SetBorder(selBtn, 1f, showSelectActive ? new UnityEngine.Color(0.30f, 0.80f, 0.95f, 1f) : NativeUiHelper.BorderSubtle);
            leftRow.Add(selBtn);

            if (selectedItemsCount > 0)
            {
                if (hasOppositeCharacter)
                {
                    var moveSelBtn = NativeUiHelper.MakeButton(
                        () => onMoveSelected?.Invoke(),
                        LocalizationService.T("dofus_qol.inv.move_selected_btn", selectedItemsCount),
                        new UnityEngine.Color(0.12f, 0.36f, 0.28f, 1f),
                        true,
                        14f);
                    moveSelBtn.style.paddingLeft = moveSelBtn.style.paddingRight = new StyleLength(10f);
                    moveSelBtn.style.paddingTop = moveSelBtn.style.paddingBottom = new StyleLength(5f);
                    moveSelBtn.style.marginRight = new StyleLength(6f);
                    moveSelBtn.style.marginBottom = new StyleLength(4f);
                    NativeUiHelper.SetBorder(moveSelBtn, 1f, NativeUiHelper.AccentEmerald);
                    leftRow.Add(moveSelBtn);
                }

                var clearBtn = NativeUiHelper.MakeButton(
                    () => onClearSelection?.Invoke(),
                    LocalizationService.T("dofus_qol.inv.clear_selection"),
                    NativeUiHelper.CardBg,
                    true,
                    14f);
                clearBtn.style.paddingLeft = clearBtn.style.paddingRight = new StyleLength(10f);
                clearBtn.style.paddingTop = clearBtn.style.paddingBottom = new StyleLength(5f);
                clearBtn.style.marginRight = new StyleLength(6f);
                clearBtn.style.marginBottom = new StyleLength(4f);
                leftRow.Add(clearBtn);
            }

            bar.Add(leftRow);

            // Row 2: Feature-flag gated actions (Lock Mode, Gather Items, Send To Hero)
            var actionsRow = new VisualElement();
            actionsRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            actionsRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            actionsRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            actionsRow.style.flexShrink = new StyleFloat(0f);
            actionsRow.style.marginTop = new StyleLength(2f);
            actionsRow.style.paddingTop = new StyleLength(5f);
            actionsRow.style.borderTopWidth = new StyleFloat(1f);
            actionsRow.style.borderTopColor = new StyleColor(new UnityEngine.Color(1f, 1f, 1f, 0.08f));

            if (showEquipButton)
            {
                string equipText = LocalizationService.T(focusedIsEquipped
                    ? "dofus_qol.inv.unequip_btn"
                    : "dofus_qol.inv.equip_btn");
                var equipBg = focusedIsEquipped
                    ? new UnityEngine.Color(0.36f, 0.24f, 0.14f, 1f)
                    : new UnityEngine.Color(0.14f, 0.34f, 0.42f, 1f);
                var equipBtn = NativeUiHelper.MakeButton(() => onToggleEquip?.Invoke(), equipText, equipBg, true, 14f);
                equipBtn.style.paddingLeft = equipBtn.style.paddingRight = new StyleLength(10f);
                equipBtn.style.paddingTop = equipBtn.style.paddingBottom = new StyleLength(5f);
                equipBtn.style.marginRight = new StyleLength(6f);
                equipBtn.style.marginBottom = new StyleLength(4f);
                NativeUiHelper.SetBorder(equipBtn, 1f, focusedIsEquipped ? NativeUiHelper.AccentAmber : NativeUiHelper.AccentEmerald);
                actionsRow.Add(equipBtn);
            }

            if (flags.ItemLock)
            {
                string lockText = LocalizationService.T(lockModeActive
                    ? "dofus_qol.inv.lock_mode_active"
                    : "dofus_qol.inv.lock_mode");
                var lockBg = lockModeActive
                    ? new UnityEngine.Color(0.45f, 0.32f, 0.08f, 1f)
                    : NativeUiHelper.CardBg;
                var lockBtn = NativeUiHelper.MakeButton(() => onToggleLockMode?.Invoke(), lockText, lockBg, true, 14f);
                lockBtn.style.paddingLeft = lockBtn.style.paddingRight = new StyleLength(10f);
                lockBtn.style.paddingTop = lockBtn.style.paddingBottom = new StyleLength(5f);
                lockBtn.style.marginRight = new StyleLength(6f);
                lockBtn.style.marginBottom = new StyleLength(4f);
                NativeUiHelper.SetBorder(lockBtn, 1f, lockModeActive ? NativeUiHelper.AccentGold : NativeUiHelper.BorderSubtle);
                actionsRow.Add(lockBtn);
            }

            if (flags.GatherItems)
            {
                bool hasOthers = sendTargets != null && sendTargets.Count > 0;
                var gatherBtn = NativeUiHelper.MakeButton(
                    () => onGatherItems?.Invoke(),
                    LocalizationService.T("dofus_qol.inv.gather_btn"),
                    new UnityEngine.Color(0.11f, 0.36f, 0.27f, 1f),
                    hasOthers,
                    14f);
                gatherBtn.style.paddingLeft = gatherBtn.style.paddingRight = new StyleLength(10f);
                gatherBtn.style.paddingTop = gatherBtn.style.paddingBottom = new StyleLength(5f);
                gatherBtn.style.marginRight = new StyleLength(6f);
                gatherBtn.style.marginBottom = new StyleLength(4f);
                actionsRow.Add(gatherBtn);
            }

            if (flags.SendToHero)
            {
                var sendLabel = NativeUiHelper.Label(LocalizationService.T("dofus_qol.inv.send_to_label"), 14f, true, NativeUiHelper.MutedText);
                sendLabel.style.marginRight = new StyleLength(6f);
                sendLabel.style.marginBottom = new StyleLength(4f);
                actionsRow.Add(sendLabel);

                var currentTarget = sendTargets?.FirstOrDefault(t => t.CharacterId == selectedSendTargetId)
                                    ?? sendTargets?.FirstOrDefault();
                bool hasTarget = currentTarget != null;
                string targetText = hasTarget
                    ? $"{currentTarget.Name} ▼"
                    : LocalizationService.T("dofus_qol.inv.send_to_none");

                VisualElement anchorRef = null;
                anchorRef = NativeUiHelper.MakeButton(
                    () =>
                    {
                        if (!hasTarget) return;
                        ToggleDropdown(anchorRef, sendTargets, onSelectSendTarget);
                    },
                    targetText,
                    NativeUiHelper.CardBg,
                    hasTarget,
                    14f);
                anchorRef.style.paddingLeft = anchorRef.style.paddingRight = new StyleLength(10f);
                anchorRef.style.paddingTop = anchorRef.style.paddingBottom = new StyleLength(5f);
                anchorRef.style.marginRight = new StyleLength(6f);
                anchorRef.style.marginBottom = new StyleLength(4f);
                NativeUiHelper.SetBorder(anchorRef, 1f, NativeUiHelper.AccentBlue);
                actionsRow.Add(anchorRef);

                var sendCatBtn = NativeUiHelper.MakeButton(
                    () =>
                    {
                        if (hasTarget)
                            onSendCategory?.Invoke(currentTarget.CharacterId);
                    },
                    LocalizationService.T("dofus_qol.inv.send_category_btn"),
                    new UnityEngine.Color(0.16f, 0.29f, 0.48f, 1f),
                    hasTarget,
                    14f);
                sendCatBtn.style.paddingLeft = sendCatBtn.style.paddingRight = new StyleLength(10f);
                sendCatBtn.style.paddingTop = sendCatBtn.style.paddingBottom = new StyleLength(5f);
                sendCatBtn.style.marginBottom = new StyleLength(4f);
                actionsRow.Add(sendCatBtn);
            }

            if (actionsRow.childCount > 0)
                bar.Add(actionsRow);
            return bar;
        }

        public void CloseDropdown()
        {
            if (_dropdownMenu != null)
            {
                try { _dropdownMenu.RemoveFromHierarchy(); } catch { }
                _dropdownMenu = null;
            }
        }

        private void ToggleDropdown(
            VisualElement anchor,
            List<TeamMemberChoice> targets,
            Action<long> onSelect)
        {
            if (_dropdownMenu != null)
            {
                CloseDropdown();
                return;
            }

            if (anchor == null || targets == null || targets.Count == 0) return;
            var root = NativeUiHelper.FindRootLayer();
            if (root == null) return;

            var menu = new VisualElement();
            menu.name = "JondoDofusQoLSendToDropdown";
            menu.style.position = new StyleEnum<Position>(Position.Absolute);
            menu.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.08f, 0.10f, 0.16f, 0.99f));
            menu.style.paddingLeft = menu.style.paddingRight = new StyleLength(5f);
            menu.style.paddingTop = menu.style.paddingBottom = new StyleLength(5f);
            menu.style.minWidth = new StyleLength(170f);
            NativeUiHelper.Round(menu, 4f);
            NativeUiHelper.SetBorder(menu, 1f, NativeUiHelper.AccentBlue);
            NativeUiHelper.KeepPointerEventsInside(menu);

            var ab = anchor.worldBound;
            var rb = root.worldBound;
            menu.style.left = new StyleLength(Math.Max(8f, ab.x - rb.x));
            menu.style.top = new StyleLength(Math.Max(8f, ab.yMax - rb.y + 3f));

            foreach (var choice in targets)
            {
                long id = choice.CharacterId;
                string badge = choice.IsMaster
                    ? $" [{LocalizationService.T("dofus_qol.inv.leader_badge")}]"
                    : "";
                var opt = NativeUiHelper.MakeButton(
                    () =>
                    {
                        CloseDropdown();
                        onSelect?.Invoke(id);
                    },
                    choice.Name + badge,
                    NativeUiHelper.CardBg,
                    true,
                    15f);
                opt.style.marginBottom = new StyleLength(3f);
                opt.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
                menu.Add(opt);
            }

            root.Add(menu);
            menu.BringToFront();
            _dropdownMenu = menu;
        }
    }
}
