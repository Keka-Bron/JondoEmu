using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "modcost 1" patches the per-frame methods (OnUpdate, OnLateUpdate, OnGUI, OnFixedUpdate) of the
    /// other mods in the client; "modcost" reports their time and .NET garbage since the last report. The mods
    /// share one .NET collector with this one, so their garbage stops the frame like the mod's own, and the
    /// perf timers count it in whatever part ends next (most of it fell in "game.render", 126 MB in 129 s).
    /// A diagnostic: the methods stay patched until the client closes.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static readonly Dictionary<string, (double ms, long bytes, long calls)> ModCostBy = new Dictionary<string, (double, long, long)>();
        private static readonly HashSet<MethodBase> ModCostPatched = new HashSet<MethodBase>();
        private static long _modCostSince;

        public static void ModCostPre(out (long t, long a) __state) =>
            __state = (Clock(), GC.GetAllocatedBytesForCurrentThread());

        public static void ModCostPost((long t, long a) __state, MethodBase __originalMethod)
        {
            long a = GC.GetAllocatedBytesForCurrentThread() - __state.a;
            double ms = (Clock() - __state.t) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            string key = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
            ModCostBy.TryGetValue(key, out var had);
            ModCostBy[key] = (had.ms + ms, had.bytes + Math.Max(0, a), had.calls + 1);
        }

        internal static void ModCostCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 2 && a[1] == "method")
            {
                // "modcost method Type.Method ...": every overload of those methods in the other mods' assemblies.
                var pre = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ModCostPre)));
                var post = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ModCostPost)));
                foreach (var want in a.Skip(2))
                {
                    int dot = want.LastIndexOf('.');
                    if (dot <= 0) continue;
                    string tn = want.Substring(0, dot), mn = want.Substring(dot + 1);
                    foreach (var melon in MelonLoader.MelonMod.RegisteredMelons)
                    {
                        if (melon.GetType() == typeof(OpenWorldMod)) continue;
                        Type[] types;
                        try { types = melon.GetType().Assembly.GetTypes(); } catch (ReflectionTypeLoadException rex) { types = rex.Types.Where(t => t != null).ToArray(); }
                        foreach (var ty in types.Where(t => t.Name == tn))
                            foreach (var m in ty.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m => m.Name == mn && !m.IsGenericMethodDefinition))
                            {
                                if (ModCostPatched.Contains(m)) continue;
                                try { _harmony.Patch(m, prefix: pre, postfix: post); ModCostPatched.Add(m); sb.AppendLine($"patched {ty.Name}.{m.Name}"); }
                                catch (Exception ex) { sb.AppendLine($"{ty.Name}.{m.Name}: {ex.Message}"); }
                            }
                    }
                }
                ModCostBy.Clear();
                _modCostSince = Clock();
                return;
            }
            if (a.Length > 1 && a[1] == "1")
            {
                var pre = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ModCostPre)));
                var post = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ModCostPost)));
                foreach (var melon in MelonLoader.MelonMod.RegisteredMelons)
                {
                    var ty = melon.GetType();
                    if (ty == typeof(OpenWorldMod)) continue;
                    foreach (var name in new[] { "OnUpdate", "OnLateUpdate", "OnGUI", "OnFixedUpdate" })
                    {
                        var m = ty.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                        if (m == null || ModCostPatched.Contains(m)) continue;
                        try { _harmony.Patch(m, prefix: pre, postfix: post); ModCostPatched.Add(m); sb.AppendLine($"patched {ty.Name}.{name}"); }
                        catch (Exception ex) { sb.AppendLine($"{ty.Name}.{name}: {ex.Message}"); }
                    }
                }
                ModCostBy.Clear();
                _modCostSince = Clock();
                return;
            }
            double secs = Math.Max(0.001, (Clock() - _modCostSince) / (double)System.Diagnostics.Stopwatch.Frequency);
            sb.AppendLine($"{ModCostPatched.Count} methods patched, {secs:0.0} s; mod collections so far {GC.CollectionCount(0)} (gen1 {GC.CollectionCount(1)}, gen2 {GC.CollectionCount(2)}; heap {GC.GetTotalMemory(false) / 1048576.0:0} MB, large objects {GC.GetGCMemoryInfo().GenerationInfo[3].SizeAfterBytes / 1048576.0:0} MB):");
            foreach (var kv in ModCostBy.OrderByDescending(x => x.Value.bytes))
                sb.AppendLine($"  {kv.Key}: {kv.Value.bytes / 1024.0 / secs:0} KB/s, {kv.Value.ms / secs:0.00} ms/s, {kv.Value.calls / secs:0} calls/s, " +
                              $"{(kv.Value.calls > 0 ? kv.Value.bytes / kv.Value.calls : 0)} B and {(kv.Value.calls > 0 ? kv.Value.ms / kv.Value.calls : 0):0.000} ms a call");
            ModCostBy.Clear();
            _modCostSince = Clock();
        }
    }
}
