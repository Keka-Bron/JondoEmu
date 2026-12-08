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

        private static void PerfFrame()
        {
            long now = Clock();
            int managed = System.GC.CollectionCount(0), game = GameCollections();
            if (_perfLast != 0 && _mode != 0)
            {
                double ms = (now - _perfLast) * 1000.0 / Stopwatch.Frequency;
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
