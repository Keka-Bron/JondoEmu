using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// All renderers share one DisplayableService. The current map's LateUpdate interleaves every registered
    /// displayable (entities, animated elements, particles) into its own sortable mesh. A neighbour that registers
    /// its animated elements and particles there makes them play over the current map (leaves and kamas bags
    /// flying across the screen) and breaks the interleave (IndexOutOfRange in qdo: entities flicker).
    /// A neighbour is scenery: its displayables are never registered.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static readonly Dictionary<string, (int calls, int skipped)> DisplayableCalls = new Dictionary<string, (int, int)>();

        internal static void PatchDisplayables(HarmonyLib.Harmony h)
        {
            var t = typeof(Il2CppCore.Rendering.Displayables.DisplayableService);
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SkipExtraDisplayable)));
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (m.Name is "rus" or "ruy" or "rvb" or "rvz" or "rwa" || (m.GetParameters().Length == 0 && m.ReturnType == typeof(void) && m.Name.Length == 3))
                    try { h.Patch(m, prefix: prefix); Patched.Add("disp:" + m.Name); }
                    catch (Exception ex) { MelonLogger.Warning($"[OpenWorld] patch {m.Name}: {ex.Message}"); }
        }

        /// <summary>
        /// The current map's LateUpdate sets each registered character's material order (ApplyMaterialSortOrder). A
        /// character whose material is gone throws there, and the throw ended the whole interleave: every frame the
        /// client sorted, until the next map change (eight times a second after the open world was turned off and
        /// on). That character now keeps no slot and the others are ordered as usual.
        /// </summary>
        internal static void PatchSortOrder(HarmonyLib.Harmony h)
        {
            try
            {
                var m = typeof(Il2CppAnkama.Animations.Rendering.Animator2DCustomisableRenderer).GetMethod("ApplyMaterialSortOrder");
                if (m == null) { Patched.Add("sortorder: not found"); return; }
                h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SortOrderPrefix))),
                        finalizer: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SortOrderFinalizer))));
                Patched.Add("sortorder");
            }
            catch (Exception ex) { Patched.Add("sortorder: " + ex.Message); }
        }

        public static int SortOrderFailures, SortOrderSkips;
        private static int _sortOrderNotes;
        // Characters that threw once: a dropped map's animated elements, still registered with the client until its
        // next reset, whose materials went with the map. Skipped without the throw (each one cost a native exception
        // carried into managed code). Forgotten at each map change: the reset lets them go, and their addresses can
        // be used again.
        private static readonly HashSet<IntPtr> DeadSorters = new HashSet<IntPtr>();
        private static long _deadSortersFor;

        public static bool SortOrderPrefix(Il2CppAnkama.Animations.Rendering.Animator2DCustomisableRenderer __instance, int __0, ref int __result)
        {
            if (DeadSorters.Count == 0 || ReferenceEquals(__instance, null)) return true;
            if (_deadSortersFor != _centerId) { DeadSorters.Clear(); return true; }
            if (!DeadSorters.Contains(__instance.Pointer)) return true;
            SortOrderSkips++;
            __result = __0;
            return false;
        }
        public static Exception SortOrderFinalizer(Il2CppAnkama.Animations.Rendering.Animator2DCustomisableRenderer __instance, int __0, ref int __result, Exception __exception)
        {
            if (__exception == null) return null;
            SortOrderFailures++;
            if (!ReferenceEquals(__instance, null))
            {
                if (_deadSortersFor != _centerId) { DeadSorters.Clear(); _deadSortersFor = _centerId; }
                if (DeadSorters.Count < 4096) DeadSorters.Add(__instance.Pointer);
            }
            if (_sortOrderNotes < 6)
            {
                _sortOrderNotes++;
                try
                {
                    var mr = __instance != null ? __instance.m_meshRenderer : null;
                    var go = mr != null ? mr.gameObject : null;
                    var mats = __instance != null ? __instance.m_currentMaterials : null;
                    int dead = 0, all = 0;
                    if (mats != null) foreach (var mm in mats) { all++; if (mm == null) dead++; }

                    var root = go != null ? go.transform.root : null;
                    MelonLogger.Msg($"[OpenWorld] sort order failed on {(go == null ? "-" : go.name)} under {(root == null ? "-" : root.name)}, " +
                                    $"active {(go != null && go.activeInHierarchy)}, materials gone {dead}/{all}, centre {_centerId}, mode {_mode}: {__exception.Message.Split((char)10)[0]}");
                }
                catch { }
            }
            __result = __0;
            return null;
        }

        private static readonly Dictionary<IntPtr, string> ClassNames = new Dictionary<IntPtr, string>();
        private static readonly Dictionary<IntPtr, bool> ExtraRootOf = new Dictionary<IntPtr, bool>();
        private static int _extraRootRing = -1;

        public static bool SkipExtraDisplayable(MethodBase __originalMethod, object[] __args)
        {
            PatchCalls["SkipExtraDisplayable"] = PatchCalls.TryGetValue("SkipExtraDisplayable", out var pc__) ? pc__ + 1 : 1;
            string name = __originalMethod.Name;
            bool skip = false;
            try
            {
                // Interactives and particles are registered while a map loads: during a neighbour's load they are its own.
                bool extraLoading = _loading != null && _suppress;
                // The current map's own registrations: the server's word on it has been handled (Panorama, settled).
                if (_ownSeenFrame < _settledFrame && !extraLoading && name is "rvb" or "rus" && __args.Length > 0
                    && __args[0] is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase os)
                {
                    var clsS = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(os.Pointer);
                    if (!ClassNames.TryGetValue(clsS, out var tyS)) ClassNames[clsS] = tyS = os.Cast<Il2CppSystem.Object>().GetIl2CppType().Name;
                    if (tyS is "Interactive" or "EntityDisplay") _ownSeenFrame = _frame;
                }
                if (_settleTrace && _settleFor != 0 && __args.Length > 0 && _frame - _settleFrame0 <= 150)
                {
                    string key = name;
                    if (__args[0] is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o0)
                    {
                        var cls0 = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(o0.Pointer);
                        if (!ClassNames.TryGetValue(cls0, out var ty0)) ClassNames[cls0] = ty0 = o0.Cast<Il2CppSystem.Object>().GetIl2CppType().Name;
                        key += ":" + ty0;
                    }
                    SettleSaw((extraLoading ? "N:" : "") + key);
                }
                if (ExtraPtrs.Count > 0 && __args.Length > 0)
                {
                    if (name is "rvz" or "rwa")
                    {
                        skip = extraLoading;
                        if (!skip && __args.Length > 1 && __args[1] is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase rd)
                            skip = ExtraRenderData().Contains(rd.Pointer);
                    }
                    else if (__args[0] is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o)
                    {
                        // Called for every displayable in every frame: the type's name is kept per class and the
                        // answer per object (names and wrappers are new objects in the game's heap each time).
                        var cls = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(o.Pointer);
                        if (!ClassNames.TryGetValue(cls, out var type)) ClassNames[cls] = type = o.Cast<Il2CppSystem.Object>().GetIl2CppType().Name;
                        if (type == "Interactive") skip = extraLoading;
                        // An EntityDisplay (animated element, character) is left alone: skipping a neighbour's made the
                        // current map's interleave fail far more often, not less.
                        else if (type == "EntityDisplay") skip = false;
                        else
                        {
                            if (_extraRootRing != _ringVersion) { ExtraRootOf.Clear(); _extraRootRing = _ringVersion; }
                            if (!ExtraRootOf.TryGetValue(o.Pointer, out skip))
                            {
                                var c = o.TryCast<Component>();
                                skip = c != null && IsExtraRoot(c.transform.root.name);
                                if (ExtraRootOf.Count > 4096) ExtraRootOf.Clear();
                                ExtraRootOf[o.Pointer] = skip;
                            }
                        }
                    }
                    if (Samples.Count < 60) Samples.Add($"{name} extraLoading={extraLoading} skip={skip}");
                }
            }
            catch { }
            if (__args.Length == 0)
            {
                string k = name + (_loading != null && _suppress ? " (neighbour loading)" : "");
                DisplayableCalls.TryGetValue(k, out var z);
                DisplayableCalls[k] = (z.calls + 1, 0);
                return true;
            }
            DisplayableCalls.TryGetValue(name, out var n);
            DisplayableCalls[name] = (n.calls + 1, n.skipped + (skip ? 1 : 0));
            return !skip;
        }

        private static bool IsExtraRoot(string rootName) =>
            rootName.StartsWith("map_") && long.TryParse(rootName.Substring(4), out var id) && id != _centerId
            && ByMap.ContainsKey(id);

        private static HashSet<IntPtr> ExtraRenderData()
        {
            var set = new HashSet<IntPtr>();
            foreach (var r in ByMap.Values)
            {
                if (r == null) continue;
                foreach (var md in new[] { r.dfkd, r.dfke, r.dfkt })
                {
                    if (md == null) continue;
                    foreach (var rd in new[] { md.foregroundRenderData, md.backgroundRenderData, md.sortableRenderData })
                        if (rd != null) set.Add(rd.Pointer);
                }
            }
            return set;
        }

        private static readonly List<string> Samples = new List<string>();
        // Kept per map: once the map is gone its objects are collected and their addresses can be used again.
        private static readonly Dictionary<IntPtr, long> SkippedDisplayables = new Dictionary<IntPtr, long>();
        internal static void DisplayableStats(System.Text.StringBuilder sb)
        {
            foreach (var g in Samples.GroupBy(x => x)) sb.AppendLine($"  {g.Count()}x {g.Key}");
            Samples.Clear();
            foreach (var (k, v) in DisplayableCalls) sb.AppendLine($"{k}: calls {v.calls} skipped {v.skipped}");
        }
    }
}
