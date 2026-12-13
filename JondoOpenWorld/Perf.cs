using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace JondoOpenWorld
{
    /// <summary>Where a slow frame went: the mod's own work by part, kept for the console (`perf`).</summary>
    public partial class OpenWorldMod
    {
        private static readonly Dictionary<string, double> Spent = new Dictionary<string, double>();
        private static readonly List<string> SlowFrames = new List<string>();
        private static long _perfLast;
        private static float _slowMs = 60f;

        private static int _gcAtPerf, _modGcAtPerf;
        private static long Clock() => Stopwatch.GetTimestamp();

        /// <summary>The last part of the frame timed: where a failure of the world tick came after.</summary>
        private static string _lastSpent;

        private static void Spend(string what, long since)
        {
            _lastSpent = what;
            double ms = (Clock() - since) * 1000.0 / Stopwatch.Frequency;
            Spent[what] = Spent.TryGetValue(what, out var x) ? x + ms : ms;
            if (_allocTrack) AllocMark(what);
        }

        // Console "alloc 1": what grows the game's heap, part by part (the growth since the last mark goes to the
        // part that ends now; a collection in between drops that sample). The game's collections stop the frame.
        private static bool _allocTrack;
        private static long _heapLast;
        private static readonly Dictionary<string, long> AllocBy = new Dictionary<string, long>();
        private static long _allocSince, _managedLast;
        private static readonly Dictionary<string, long> ManagedBy = new Dictionary<string, long>();

        private static void AllocMark(string what)
        {
            long heap;
            try { heap = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size(); } catch { return; }
            long d = heap - _heapLast;
            _heapLast = heap;
            if (d > 0 && d < 512L << 20) AllocBy[what] = AllocBy.TryGetValue(what, out var x) ? x + d : d;
            // The mod's own (.NET) garbage too: its collections stop the main thread as well.
            long m = System.GC.GetAllocatedBytesForCurrentThread(), dm = m - _managedLast;
            _managedLast = m;
            if (dm > 0 && dm < 512L << 20) ManagedBy[what] = ManagedBy.TryGetValue(what, out var y) ? y + dm : dm;
        }

        private static string AllocReport()
        {
            double secs = (Clock() - _allocSince) / (double)Stopwatch.Frequency;
            long total = AllocBy.Values.Sum();
            string s = $"game heap growth {total / 1048576.0:0.0} MB in {secs:0} s ({total / 1024.0 / System.Math.Max(1, secs):0} KB/s): " +
                       string.Join(" ", AllocBy.OrderByDescending(kv => kv.Value).Take(20).Select(kv => $"{kv.Key} {kv.Value / 1024}K"));
            long mt = ManagedBy.Values.Sum();
            s += $"\nmod (.NET) garbage {mt / 1048576.0:0.0} MB ({mt / 1024.0 / System.Math.Max(1, secs):0} KB/s, {System.GC.CollectionCount(0)} collections so far): " +
                 string.Join(" ", ManagedBy.OrderByDescending(kv => kv.Value).Take(20).Select(kv => $"{kv.Key} {kv.Value / 1024}K"));
            AllocBy.Clear(); ManagedBy.Clear(); _allocSince = Clock();
            return s;
        }

        /// <summary>At the start of a frame: the frame before, if it was slow, with what the mod did in it.</summary>
        private static int _gcManaged, _gcGame;
        private static int GameCollections()
        {
            try { return Il2CppSystem.GC.CollectionCount(0); } catch { return -1; }
        }

        private static readonly Dictionary<string, double> SumSpent = new Dictionary<string, double>();
        private static readonly List<float> FrameMs = new List<float>(), ModMs = new List<float>();

        /// <summary>The frames since the last report: rate, median, the slow tail and the mod's own share.</summary>
        private static string FrameStats()
        {
            if (FrameMs.Count == 0) return "no frames";
            var f = FrameMs.OrderBy(x => x).ToList();
            double total = FrameMs.Sum(), mod = ModMs.Sum();
            string s = $"frames {f.Count} in {total / 1000:0.0} s: {f.Count * 1000 / total:0.0} fps; median {f[f.Count / 2]:0.0} ms, " +
                       $"95% {f[(int)(f.Count * 0.95)]:0.0} ms, 99% {f[(int)(f.Count * 0.99)]:0.0} ms, worst {f[f.Count - 1]:0} ms; " +
                       $"mod {mod / f.Count:0.00} ms a frame ({mod * 100 / total:0.0}%); per frame: " +
                       string.Join(" ", SumSpent.Where(kv => kv.Value / f.Count >= 0.05).OrderByDescending(kv => kv.Value).Take(24)
                           .Select(kv => $"{kv.Key} {kv.Value / f.Count:0.00}"));
            FrameMs.Clear(); ModMs.Clear(); SumSpent.Clear();
            return s;
        }

        private static int _entsLast;
        private static long _heapPerf;
        private static long _texPerf;

        // Probe: the frames the client took a message of actors to show in (jsn), and by which method.
        internal static readonly List<string> ActorMessages = new List<string>();
        internal static void PatchActorMessages(HarmonyLib.Harmony h)
        {
            foreach (var (type, name) in new[] { (typeof(Il2Cpp.ehl), "xxk"), (typeof(Il2Cpp.ejv), "epi"), (typeof(Il2Cpp.ejv), "kdq"),
                                                 (typeof(Il2Cpp.ejv), "kgs"), (typeof(Il2Cpp.ejv), "yvy") })
            {
                try
                {
                    var m = type.GetMethods().FirstOrDefault(x => x.Name == name && x.GetParameters().Any(p => p.ParameterType == typeof(Il2Cpp.jsn)));
                    if (m == null) { Patched.Add("actormsg " + type.Name + "." + name + ": not found"); continue; }
                    h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ActorMessagePrefix))));
                    Patched.Add("actormsg " + type.Name + "." + name);
                }
                catch (Exception ex) { Patched.Add("actormsg " + type.Name + "." + name + ": " + ex.Message); }
            }
        }

        public static void ActorMessagePrefix(System.Reflection.MethodBase __originalMethod)
        {
            if (ActorMessages.Count < 400) ActorMessages.Add($"{_frame}:{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}");
        }
        // The actors first seen this frame, by the map they are of (0: the current map's own).
        internal static readonly Dictionary<long, int> NewActorsByMap = new Dictionary<long, int>();
        private static void PerfFrame()
        {
            long now = Clock();
            int managed = System.GC.CollectionCount(0), game = GameCollections();
            int ents = -1;
            try { if (!ReferenceEquals(_entitiesRoot, null)) ents = ChildCountOf(_entitiesRoot); } catch { }
            long heap = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
            // Texture memory on the card: a slow render that grows it is uploading the textures it first drew.
            long tex = 0;
            try { tex = (long)UnityEngine.Texture.currentTextureMemory; } catch { }
            if (_perfLast != 0 && _mode == 0)
            {
                double off = (now - _perfLast) * 1000.0 / Stopwatch.Frequency;
                if (FrameMs.Count < 20000) { FrameMs.Add((float)off); ModMs.Add(0f); }
                // The client alone (the mod off): its own slow frames, to compare a crossing with and without the mod.
                if (off > _slowMs && SlowFrames.Count < 400)
                    SlowFrames.Add($"frame {_frame} {off:0} ms (mod off)" + (game != _gcGame ? " [game GC]" : ""));
            }
            if (_perfLast != 0 && _mode != 0)
            {
                double ms = (now - _perfLast) * 1000.0 / Stopwatch.Frequency;
                if (FrameMs.Count < 20000) foreach (var (k, v) in Spent) SumSpent[k] = (SumSpent.TryGetValue(k, out var x) ? x : 0) + v;
                if (FrameMs.Count < 20000) { FrameMs.Add((float)ms); ModMs.Add((float)((Spent.TryGetValue("tick", out var tk) ? tk : 0) + (Spent.TryGetValue("late", out var lt) ? lt : 0))); }
                if (ms > _slowMs && SlowFrames.Count < 400)
                    SlowFrames.Add($"frame {_frame} {ms:0} ms: " + string.Join(" ", Spent.Where(kv => kv.Value >= 1)
                        .OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:0}")) +
                        (managed != _gcManaged ? " [mod GC]" : "") + (game != _gcGame ? " [game GC]" : "") +
                        $" [entities {ents} ({ents - _entsLast:+0;-0;0})" +
                        (NewActorsByMap.Count > 0 ? " new " + string.Join(",", NewActorsByMap.Select(kv => $"{kv.Key % 1000}x{kv.Value}")) : "") +
                        $", heap {(heap - _heapPerf) / 1048576.0:+0.0;-0.0} MB, textures {(tex - _texPerf) / 1048576.0:+0.0;-0.0} MB]");
            }
            _gcManaged = managed; _gcGame = game; _entsLast = ents; _heapPerf = heap; _texPerf = tex;
            NewActorsByMap.Clear();
            Spent.Clear();
            _perfLast = now;
        }
    }
}
