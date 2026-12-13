using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// When the current map registers its own displayables after it is drawn (console "settle"): per method of the
    /// DisplayableService and kind of thing, how many calls and in which frames and milliseconds after the map was
    /// drawn (an "N:" before the name: while a neighbour was loading). Off unless asked for ("settle 1"): it
    /// looks at every call of the service for 150 frames after each map change.
    /// </summary>
    public partial class OpenWorldMod
    {
        private sealed class SettleSeen { public int First, Last, Calls; public float FirstMs, LastMs; }
        private static readonly Dictionary<string, SettleSeen> SettleNow = new Dictionary<string, SettleSeen>();
        private static readonly List<string> SettleLog = new List<string>();
        internal static bool _settleTrace;
        private static long _settleFor;
        private static int _settleFrame0;
        private static float _settleT0;

        private static void SettleStart(long id)
        {
            SettleFlush();
            _settleFor = id; _settleFrame0 = _frame; _settleT0 = Time.realtimeSinceStartup;
            SettleNow.Clear();
        }

        private static void SettleSaw(string what)
        {
            if (_settleFor == 0) return;
            int df = _frame - _settleFrame0;
            if (df > 150) return;
            float ms = (Time.realtimeSinceStartup - _settleT0) * 1000f;
            if (!SettleNow.TryGetValue(what, out var s)) SettleNow[what] = s = new SettleSeen { First = df, FirstMs = ms };
            s.Last = df; s.LastMs = ms; s.Calls++;
        }

        private static string SettleLine()
        {
            var sb = new StringBuilder($"{_settleFor} (fps {(_frame - _settleFrame0) / System.Math.Max(0.001f, Time.realtimeSinceStartup - _settleT0):0}):");
            foreach (var kv in SettleNow)
                sb.Append($" {kv.Key} {kv.Value.Calls}x f{kv.Value.First}-{kv.Value.Last} ({kv.Value.FirstMs:0}-{kv.Value.LastMs:0} ms);");
            return sb.ToString();
        }

        private static void SettleFlush()
        {
            if (_settleFor == 0) return;
            SettleLog.Add(SettleLine());
            if (SettleLog.Count > 10) SettleLog.RemoveAt(0);
        }

        internal static void SettleCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1) _settleTrace = a[1] == "1";
            sb.AppendLine($"settle trace {_settleTrace} (console \"settle 1|0\")");
            foreach (var l in SettleLog) sb.AppendLine("  " + l);
            if (_settleFor != 0) sb.AppendLine("  now " + SettleLine());
        }
    }
}
