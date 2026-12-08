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

        public static bool SkipExtraDisplayable(MethodBase __originalMethod, object[] __args)
        {
            string name = __originalMethod.Name;
            bool skip = false;
            try
            {
                // Interactives and particles are registered while a map loads: during a neighbour's load they are its own.
                bool extraLoading = _loading != null && _suppress;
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
                        string type = o.Cast<Il2CppSystem.Object>().GetIl2CppType().Name;
                        if (type == "Interactive") skip = extraLoading;
                        // An EntityDisplay (animated element, character) is left alone: skipping a neighbour's made the
                        // current map's interleave fail far more often, not less.
                        else if (type == "EntityDisplay") skip = false;
                        else
                        {
                            var c = o.TryCast<Component>();
                            if (c != null) skip = IsExtraRoot(c.transform.root.name);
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
