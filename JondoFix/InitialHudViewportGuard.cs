using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppCore.UILogic.GameUICore;
using Il2CppCore.UILogic.Tutorial;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The first spawn can initialize the game action bar and the guided tutorial hint
    /// below the UI Toolkit viewport, until the player disconnects and re-enters. We do
    /// not reset layouts or force elements visible: only a *visible* UI root whose whole
    /// body lies beyond the bottom edge is brought back inside its own panel. This also
    /// avoids modifying any carefully customized HUD when it already fits.
    /// </summary>
    public static class InitialHudViewportGuard
    {
        private sealed class Watch
        {
            public VisualElement Root;
            public float CheckAfter;
            public int Tries;
        }

        private static readonly Dictionary<IntPtr, Watch> Pending = new Dictionary<IntPtr, Watch>();
        private static int _warnings;

        internal static void Register(VisualElement root)
        {
            if (!JondoFixMod.UseLocalRedirect || root == null || root.Pointer == IntPtr.Zero) return;
            Pending[root.Pointer] = new Watch { Root = root, CheckAfter = Time.unscaledTime + 1.8f };
        }

        internal static void Tick()
        {
            if (Pending.Count == 0) return;
            var done = new List<IntPtr>();
            foreach (var pair in Pending)
            {
                var w = pair.Value;
                if (Time.unscaledTime < w.CheckAfter) continue;
                if (++w.Tries > 8) { done.Add(pair.Key); continue; }
                w.CheckAfter = Time.unscaledTime + 0.3f;
                try
                {
                    var node = w.Root;
                    if (node == null || node.Pointer != pair.Key || node.panel == null) { done.Add(pair.Key); continue; }
                    if (!node.visible || node.resolvedStyle.display == DisplayStyle.None) continue;
                    var viewport = node.panel.visualTree.worldBound;
                    var bounds = node.worldBound;
                    if (viewport.height < 100 || bounds.height < 48) continue;
                    // Do not alter normal bottom-edge UI, such as a task bar intentionally
                    // touching the window edge. The entire root must be almost invisible.
                    if (bounds.yMin < viewport.yMax - 24 || bounds.yMax <= viewport.yMax + 36)
                    {
                        done.Add(pair.Key);
                        continue;
                    }
                    float lift = bounds.yMax - (viewport.yMax - 8);
                    if (lift < 40 || lift > viewport.height * 2) { done.Add(pair.Key); continue; }
                    var pos = node.transform.position;
                    node.transform.position = new Vector3(pos.x, pos.y - lift, pos.z);
                    MelonLogger.Msg("[JondoFix] Recovered initial off-screen HUD element " + node.name +
                                    " by " + lift.ToString("0") + " UI units.");
                    done.Add(pair.Key);
                }
                catch (Exception ex)
                {
                    if (_warnings++ < 3) MelonLogger.Warning("[JondoFix] HUD viewport: " + ex.Message);
                    done.Add(pair.Key);
                }
            }
            foreach (var key in done) Pending.Remove(key);
        }
    }

    [HarmonyPatch(typeof(UIActionBar), "OnEnable")]
    internal static class ActionBarViewportGuardPatch
    {
        private static void Postfix(UIActionBar __instance)
        {
#if JONDO_PROTOCOL_DECEMBER
            try { if (__instance?.foyf != null) InitialHudViewportGuard.Register(__instance.foyf); }
#else
            try { if (__instance?.fktr != null) InitialHudViewportGuard.Register(__instance.fktr); }
#endif
            catch (Exception) { }
        }
    }

    [HarmonyPatch(typeof(TutorialUI), "OnEnable")]
    internal static class TutorialViewportGuardPatch
    {
        private static void Postfix(TutorialUI __instance)
        {
#if JONDO_PROTOCOL_DECEMBER
            try { if (__instance?.foyf != null) InitialHudViewportGuard.Register(__instance.foyf); }
#else
            try { if (__instance?.fktr != null) InitialHudViewportGuard.Register(__instance.fktr); }
#endif
            catch (Exception) { }
        }
    }
}
