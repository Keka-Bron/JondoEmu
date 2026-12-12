using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "allocprobe Type [method ...]" ("allocprobe Type list" names them): how much the game's heap grows inside each method of a client type
    /// (every declared method without parameters when none is named), per call and in all; "allocprobe" alone
    /// reports and starts the count afresh. A diagnostic: the methods stay patched until the client closes.
    /// While the mod holds the collector (gcsched) the heap only grows, so the difference is what the call made
    /// (plus what the game's other threads made meanwhile, little in a call this short).
    /// </summary>
    public partial class OpenWorldMod
    {
        private static readonly Dictionary<string, (long bytes, long calls)> ProbeBy = new Dictionary<string, (long, long)>();
        private static readonly HashSet<MethodBase> Probed = new HashSet<MethodBase>();
        private static long _probeSince;

        public static void ProbePre(out long __state) => __state = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();

        public static void ProbePost(long __state, MethodBase __originalMethod)
        {
            long d = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size() - __state;
            string key = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
            ProbeBy.TryGetValue(key, out var had);
            ProbeBy[key] = (had.bytes + (d > 0 && d < 64L << 20 ? d : 0), had.calls + 1);
        }

        internal static void AllocProbeCommand(string[] a, StringBuilder sb)
        {
            if (a.Length < 2)
            {
                double secs = Math.Max(0.001, (Clock() - _probeSince) / (double)System.Diagnostics.Stopwatch.Frequency);
                sb.AppendLine($"{Probed.Count} methods probed, {secs:0.0} s:");
                foreach (var kv in ProbeBy.OrderByDescending(x => x.Value.bytes).Take(25))
                    sb.AppendLine($"  {kv.Key}: {kv.Value.bytes / 1024.0 / secs:0} KB/s, {kv.Value.calls / secs:0} calls/s, {(kv.Value.calls > 0 ? kv.Value.bytes / kv.Value.calls : 0)} B a call");
                ProbeBy.Clear();
                _probeSince = Clock();
                return;
            }
            var pre0 = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ProbePre)));
            var post0 = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ProbePost)));
            if (a[1] == "updates")
            {
                // Every Update and LateUpdate of the client's behaviours (Unity keeps those names).
                int n = 0, failed = 0;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string an = asm.GetName().Name;
                    if (!an.StartsWith("Il2Cpp") || an.StartsWith("Il2CppInterop") || an == "Il2Cppmscorlib" || an.StartsWith("Il2CppSystem")) continue;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rex) { types = rex.Types.Where(x => x != null).ToArray(); }
                    catch { continue; }
                    foreach (var ty in types)
                    {
                        bool behaviour;
                        try { behaviour = typeof(UnityEngine.MonoBehaviour).IsAssignableFrom(ty) && !ty.IsGenericTypeDefinition; } catch { continue; }
                        if (!behaviour) continue;
                        foreach (var name in new[] { "Update", "LateUpdate" })
                        {
                            MethodInfo m;
                            try { m = ty.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null); } catch { continue; }
                            if (m == null || Probed.Contains(m)) continue;
                            try { _harmony.Patch(m, prefix: pre0, postfix: post0); Probed.Add(m); n++; } catch { failed++; }
                        }
                    }
                }
                ProbeBy.Clear();
                _probeSince = Clock();
                sb.AppendLine($"{n} Update/LateUpdate methods probed ({failed} failed)");
                return;
            }
            Type type = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!asm.GetName().Name.StartsWith("Il2Cpp")) continue;
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException rex) { types = rex.Types.Where(x => x != null).ToArray(); }
                catch { continue; }
                type = types.FirstOrDefault(x => x.FullName == a[1] || x.Name == a[1]);
                if (type != null) break;
            }
            if (type == null) { sb.AppendLine("no type " + a[1]); return; }
            if (a.Length > 2 && a[2] == "list")
            {
                foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    if (!m.Name.StartsWith("get_") && !m.Name.StartsWith("set_"))
                        sb.Append(m.Name).Append('(').Append(m.GetParameters().Length).Append(") ");
                sb.AppendLine();
                return;
            }
            var names = new HashSet<string>(a.Skip(2));
            var pre = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ProbePre)));
            var post = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ProbePost)));
            int done = 0;
            foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (Probed.Contains(m) || m.IsGenericMethod || m.Name.StartsWith("get_") || m.Name.StartsWith("set_")) continue;
                if (names.Count > 0 ? !names.Contains(m.Name) : m.GetParameters().Length != 0) continue;
                try { _harmony.Patch(m, prefix: pre, postfix: post); Probed.Add(m); done++; }
                catch (Exception ex) { sb.AppendLine($"  {m.Name}: {ex.Message}"); }
            }
            ProbeBy.Clear();
            _probeSince = Clock();
            sb.AppendLine($"{type.FullName}: {done} methods probed");
        }
    }
}
