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

        private static long Clock() => Stopwatch.GetTimestamp();

        private static void Spend(string what, long since)
        {
            double ms = (Clock() - since) * 1000.0 / Stopwatch.Frequency;
            Spent[what] = Spent.TryGetValue(what, out var x) ? x + ms : ms;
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

        private static void PerfFrame()
        {
            long now = Clock();
            int managed = System.GC.CollectionCount(0), game = GameCollections();
            if (_perfLast != 0 && _mode == 0)
            {
                double off = (now - _perfLast) * 1000.0 / Stopwatch.Frequency;
                if (FrameMs.Count < 20000) { FrameMs.Add((float)off); ModMs.Add(0f); }
            }
            if (_perfLast != 0 && _mode != 0)
            {
                double ms = (now - _perfLast) * 1000.0 / Stopwatch.Frequency;
                if (FrameMs.Count < 20000) foreach (var (k, v) in Spent) SumSpent[k] = (SumSpent.TryGetValue(k, out var x) ? x : 0) + v;
                if (FrameMs.Count < 20000) { FrameMs.Add((float)ms); ModMs.Add((float)((Spent.TryGetValue("tick", out var tk) ? tk : 0) + (Spent.TryGetValue("late", out var lt) ? lt : 0))); }
                if (ms > _slowMs && SlowFrames.Count < 400)
                    SlowFrames.Add($"frame {_frame} {ms:0} ms: " + string.Join(" ", Spent.Where(kv => kv.Value >= 1)
                        .OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:0}")) +
                        (managed != _gcManaged ? " [mod GC]" : "") + (game != _gcGame ? " [game GC]" : ""));
            }
            _gcManaged = managed; _gcGame = game;
            Spent.Clear();
            _perfLast = now;
        }
    }
}
