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

        // The end of each frame's drawing (a WaitForEndOfFrame routine): it splits "game.render" (the end of the mod's
        // LateUpdate to its next Update) into "render.draw" (the cameras' drawing on the main thread) and
        // "render.after" (the present, the wait for the card, and the game's own work before the next Update).
        private static long _endOfFrame;
        private static bool _endOfFrameRunning;
        private static Unity.Profiling.ProfilerRecorder _setPassRec, _batchesRec;
        private static bool _recordersTried;

        private static System.Collections.IEnumerator EndOfFrameRoutine()
        {
            var wait = new UnityEngine.WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                _endOfFrame = Clock();
            }
        }

        private static void SpendBetween(string what, long from, long to)
        {
            double ms = (to - from) * 1000.0 / Stopwatch.Frequency;
            if (ms > 0) Spent[what] = Spent.TryGetValue(what, out var x) ? x + ms : ms;
        }

        /// <summary>Splits the time since the mod's last LateUpdate at the end of the frame's drawing.</summary>
        private static void SplitRender(long lateEnd)
        {
            if (!_endOfFrameRunning) { _endOfFrameRunning = true; MelonLoader.MelonCoroutines.Start(EndOfFrameRoutine()); }
            if (!_recordersTried)
            {
                _recordersTried = true;
                try
                {
                    _setPassRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "SetPass Calls Count");
                    _batchesRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Batches Count");
                }
                catch (Exception ex) { Patched.Add("recorders: " + ex.Message); }
            }
            long now = Clock();
            if (_endOfFrame <= lateEnd || _endOfFrame > now) return;
            SpendBetween("render.draw", lateEnd, _endOfFrame);
            SpendBetween("render.after", _endOfFrame, now);
        }

        private static string DrawCounts()
        {
            try
            {
                if (!_setPassRec.Valid) return "";
                return $", setpass {_setPassRec.LastValue}, batches {(_batchesRec.Valid ? _batchesRec.LastValue : -1)}";
            }
            catch { return ""; }
        }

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
        private static int _gcManaged, _gcGen1, _gcGen2, _gcGame;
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
        // Console "movecost": what the client's handling of each confirmed movement (jsj, eon.baio) costs, by actor.
        private static readonly List<(int frame, long id, int cells, float ms)> MoveCalls = new List<(int, long, int, float)>();
        private static long _moveT0;
        internal static void PatchMoveTimer(HarmonyLib.Harmony h)
        {
            try
            {
                var m = typeof(Il2Cpp.eon).GetMethods().FirstOrDefault(x => x.Name == "baio" && x.GetParameters().Any(p => p.ParameterType == typeof(Il2Cpp.jsj)));
                if (m == null) { Patched.Add("movetimer: not found"); return; }
                h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(MoveTimerPrefix))),
                        postfix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(MoveTimerPostfix))));
                Patched.Add("movetimer");
            }
            catch (Exception ex) { Patched.Add("movetimer: " + ex.Message); }
        }
        public static void MoveTimerPrefix() => _moveT0 = Clock();
        public static void MoveTimerPostfix(Il2Cpp.jsj __0)
        {
            double ms = (Clock() - _moveT0) * 1000.0 / Stopwatch.Frequency;
            Spent["client.move"] = (Spent.TryGetValue("client.move", out var x) ? x : 0) + ms;
            long id = 0; int cells = -1;
            try { id = __0.fuxd; cells = __0.fuwy.Count; } catch { }
            if (MoveCalls.Count < 20000) MoveCalls.Add((_frame, id, cells, (float)ms));
        }
        internal static void MoveCostCommand(string[] a, System.Text.StringBuilder sb)
        {
            if (a.Length > 1 && a[1] == "clear") { MoveCalls.Clear(); sb.AppendLine("cleared"); return; }
            string Kind(long id) => id <= -AliasBase ? "alias" : id < 0 ? "real monster/npc" : "real character";
            foreach (var g in MoveCalls.GroupBy(c => Kind(c.id)))
                sb.AppendLine($"{g.Key}: {g.Count()} moves, {g.Sum(c => c.ms):0.0} ms, mean {g.Average(c => c.ms):0.00}, worst {g.Max(c => c.ms):0.0}");
            foreach (var c in MoveCalls.OrderByDescending(c => c.ms).Take(12))
                sb.AppendLine($"  t{c.frame} {Kind(c.id)} {c.id} cells {c.cells}: {c.ms:0.0} ms");
        }

        // Console "gameerrors": the game's own Log.Error calls (each goes through Sentry's log handler), by text.
        private static readonly Dictionary<string, int> GameErrors = new Dictionary<string, int>();
        private static readonly List<int> GameErrorFrames = new List<int>();
        private static readonly Dictionary<string, List<int>> GameErrorAt = new Dictionary<string, List<int>>();
        internal static void PatchGameErrors(HarmonyLib.Harmony h)
        {
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies().Select(x => { try { return x.GetType("Il2CppAnkama.Logging.Log"); } catch { return null; } }).FirstOrDefault(t => t != null);
                if (type == null) { Patched.Add("gameerrors: no Log type"); return; }
                int n = 0;
                foreach (var m in type.GetMethods().Where(x => x.Name == "Error" && x.GetParameters().Length > 0 && x.GetParameters()[0].ParameterType == typeof(string)))
                { h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(GameErrorPrefix))),
                          postfix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(GameErrorPostfix)))); n++; }
                Patched.Add($"gameerrors: {n} methods");
            }
            catch (Exception ex) { Patched.Add("gameerrors: " + ex.Message); }
        }
        private static long _gameErrorT0;
        private static double _gameErrorMs;
        private static string _gameErrorKey;
        private static readonly Dictionary<string, double> GameErrorMs = new Dictionary<string, double>();
        public static void GameErrorPostfix()
        {
            double ms = (Clock() - _gameErrorT0) * 1000.0 / Stopwatch.Frequency;
            _gameErrorMs += ms;
            Spent["client.errors"] = (Spent.TryGetValue("client.errors", out var x) ? x : 0) + ms;
            if (_gameErrorKey != null) GameErrorMs[_gameErrorKey] = (GameErrorMs.TryGetValue(_gameErrorKey, out var y) ? y : 0) + ms;
        }
        public static void GameErrorPrefix(string __0)
        {
            _gameErrorT0 = Clock();
            string key = __0 == null ? "(null)" : (__0.Length > 120 ? __0.Substring(0, 120) : __0);
            key = System.Text.RegularExpressions.Regex.Replace(key, "[0-9]{3,}", "N");
            if (GameErrors.Count < 200 || GameErrors.ContainsKey(key)) GameErrors[key] = GameErrors.TryGetValue(key, out int c) ? c + 1 : 1;
            if (GameErrorFrames.Count < 5000) GameErrorFrames.Add(_frame);
            if (!GameErrorAt.TryGetValue(key, out var at)) GameErrorAt[key] = at = new List<int>();
            if (at.Count < 60) at.Add(_frame);
            _gameErrorKey = key;
            _gameErrorT0 = Clock();
        }
        internal static void GameErrorsCommand(string[] a, System.Text.StringBuilder sb)
        {
            if (a.Length > 1 && a[1] == "clear") { GameErrors.Clear(); GameErrorFrames.Clear(); GameErrorMs.Clear(); GameErrorAt.Clear(); _gameErrorMs = 0; sb.AppendLine("cleared"); return; }
            sb.AppendLine($"{GameErrorFrames.Count} errors logged by the game, in {GameErrorFrames.Distinct().Count()} frames, {_gameErrorMs:0.0} ms in all");
            foreach (var (k, v) in GameErrors.OrderByDescending(kv => kv.Value).Take(15))
            {
                sb.AppendLine($"  {v,5} {(GameErrorMs.TryGetValue(k, out var ms) ? ms : 0),7:0.0} ms  {k}");
                if (a.Length > 1 && a[1] == "frames" && GameErrorAt.TryGetValue(k, out var at)) sb.AppendLine("        frames " + string.Join(" ", at));
            }
        }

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
            int gen1 = System.GC.CollectionCount(1), gen2 = System.GC.CollectionCount(2);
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
                        (managed != _gcManaged ? (gen2 != _gcGen2 ? " [mod GC2]" : gen1 != _gcGen1 ? " [mod GC1]" : " [mod GC]") : "") + (game != _gcGame ? " [game GC]" : "") +
                        $" [entities {ents} ({ents - _entsLast:+0;-0;0})" +
                        (NewActorsByMap.Count > 0 ? " new " + string.Join(",", NewActorsByMap.Select(kv => $"{kv.Key % 1000}x{kv.Value}")) : "") +
                        $", heap {(heap - _heapPerf) / 1048576.0:+0.0;-0.0} MB, textures {(tex - _texPerf) / 1048576.0:+0.0;-0.0} MB{DrawCounts()}]");
            }
            _gcManaged = managed; _gcGen1 = gen1; _gcGen2 = gen2; _gcGame = game; _entsLast = ents; _heapPerf = heap; _texPerf = tex;
            NewActorsByMap.Clear();
            Spent.Clear();
            _perfLast = now;
        }
    }
}
