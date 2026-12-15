using System;
using System.Text;
using UnityEngine;
using UnityEngine.Scripting;
using Il2CppInterop.Runtime;

namespace JondoOpenWorld
{
    /// <summary>
    /// The game's garbage collector is not incremental: each collection stops the frame for 100-250 ms. Walking in
    /// the open world makes garbage several times faster than the game alone (every actor of a neighbouring map is
    /// made again at each map change, by the game's own code), so the stops came every few seconds while walking.
    /// While the open world is on, the collector is left to the mod (Unity's manual mode): it collects when the
    /// character stands still, or when the heap has grown by a cap, whichever comes first. Mode 0 gives the game its
    /// own collector back.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _gcSchedule = true;
        // A collection stops the frame for about the same time however much garbage it frees (the heap's live part
        // is what it walks): fewer, larger ones. Walking makes 100-250 MB a map step, so 128 MB had one at every stop.
        internal static long _gcCapMb = 768;            // collect anyway past this much new garbage (~40 s of walking)
        internal static long _gcIdleMinMb = 384;        // standing still: collect once there is this much
        internal static float _gcIdleSeconds = 0.5f;
        // Standing longer: collect what there is. Past 22 s still in Bonta the heap was under the idle mark, it passed
        // it with the click that started the next walk, and the collection (231 ms) fell on the first step. Kept under
        // the idle mark for that; at 48 MB every rest after a crossing stopped the frame (7 stops in 6 crossings),
        // at 256 MB, with the neighbours' garbage cut (NeighbourTicks.cs), one rest in two does (3 in 6).
        internal static long _gcLongIdleMinMb = 256;
        internal static float _gcLongIdleSeconds = 2f;
        public static int GcLongIdle, GcBusySkips;
        // Once per rest: the game makes ~2.4 MB of garbage a second standing still, and a collection each 48 MB was a
        // stop every 20 s for a player who waits. A rest is new once the character moves again.
        private static bool _gcRestCollected;
        private static Vector3 _gcRestPos;
        internal static int _gcSettleFrames = 120;
        /// <summary>A map is being loaded (the client's own or a neighbour), or the centre changed a moment ago.</summary>
        private static bool WorldBusy() =>
            OwnLoadPending() || _loading != null || Pending.Count > 0 || _frame - _orderCentreFrame < _gcSettleFrames;
        private static bool _gcManual;
        private static int _gcErrors;
        private static long _gcBase;
        private static Vector3 _gcLastPos;
        private static float _gcStill;
        public static int GcIdle, GcCapped;
        public static double GcMsSum, GcMsWorst;

        private static void GcTick()
        {
            bool want = _gcSchedule && _mode != 0;
            if (!want)
            {
                if (_gcManual) { IL2CPP.il2cpp_gc_enable(); _gcManual = false; }
                return;
            }
            if (!_gcManual)
            {
                // GarbageCollector.GCMode's setter is stripped from this build: the runtime's own switch instead.
                IL2CPP.il2cpp_gc_disable();
                _gcManual = true;
                _gcBase = IL2CPP.il2cpp_gc_get_used_size();
            }
            long grown = IL2CPP.il2cpp_gc_get_used_size() - _gcBase;
            // Still: the character has not moved since the last frame (and the camera follows it).
            bool moved = true;
            try
            {
                var pl = Player();
                if (Alive(pl))
                {
                    var at = PositionOf(pl);
                    moved = Vec.Sq(at, _gcLastPos) > 0.01f;
                    _gcLastPos = at;
                }
            }
            catch { }
            // Standing at the edge while the map changes is no rest: the client loads its map, the maps beside it
            // follow, and a collection there (130-145 ms) stopped the crossing itself. Still counts from a settled world.
            bool busy = WorldBusy();
            if (busy && !moved) GcBusySkips++;
            _gcStill = moved || busy ? 0f : _gcStill + Time.unscaledDeltaTime;
            // An idle character sways a little: a new rest needs a step away (half a cell) from the last collection.
            if (_gcRestCollected && Vec.Sq(_gcLastPos, _gcRestPos) > 40f * 40f) _gcRestCollected = false;
            if (grown > _gcCapMb * 1048576L) { GcCollect(); GcCapped++; }
            else if (_gcStill >= _gcIdleSeconds && grown > _gcIdleMinMb * 1048576L) { GcCollect(); GcIdle++; }
            else if (!_gcRestCollected && _gcStill >= _gcLongIdleSeconds && grown > _gcLongIdleMinMb * 1048576L)
            { GcCollect(); GcIdle++; GcLongIdle++; _gcRestCollected = true; _gcRestPos = _gcLastPos; }
        }

        private static void GcCollect()
        {
            long t0 = Clock();
            // A disabled collector ignores a collection: it is let run for this one.
            IL2CPP.il2cpp_gc_enable();
            IL2CPP.il2cpp_gc_collect(0);
            IL2CPP.il2cpp_gc_disable();
            double ms = (Clock() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            GcMsSum += ms; GcMsWorst = Math.Max(GcMsWorst, ms);
            _gcBase = IL2CPP.il2cpp_gc_get_used_size();
        }

        // The mod's own (.NET) collector held through a crossing: a crossing makes several megabytes of the mod's
        // garbage in a second, and two or three of its collections (3-10 ms each) fell in the slow frames round
        // each step (8-10 a run of four crossings). From the walk to the border (or the client's own load, for a
        // crossing the mod did not start) to a moment after the recentre, no collection runs; the one that was due
        // runs after, in an ordinary frame. A held region whose room runs out ends by itself (one collection then).
        internal static bool _modGcHold = true;
        internal static long _modGcHoldMb = 64;
        internal static int _modGcHoldAfter = 90;          // frames after the recentre
        internal static float _modGcHoldMost = 5f;         // seconds at most
        private static float _modGcHeldSince = -1f;
        private static int _modGcHeldCentre;
        public static int ModGcHolds, ModGcHoldsFailed, ModGcHoldsRanOut;

        private static void HoldModGc()
        {
            if (!_modGcHold || _modGcHeldSince >= 0f) return;
            try
            {
                // No full collection to make room (it would stop this frame for longer than all it saves).
                if (!GC.TryStartNoGCRegion(_modGcHoldMb * 1048576L, true)) { ModGcHoldsFailed++; return; }
            }
            catch (Exception) { ModGcHoldsFailed++; return; }
            _modGcHeldSince = Time.unscaledTime;
            _modGcHeldCentre = _orderCentreFrame;
            ModGcHolds++;
        }

        private static void ModGcTick()
        {
            if (_modGcHeldSince < 0f) return;
            bool still = System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion;
            if (!still) { ModGcHoldsRanOut++; _modGcHeldSince = -1f; return; }
            bool recentred = _orderCentreFrame != _modGcHeldCentre && _frame - _orderCentreFrame >= _modGcHoldAfter;
            if (!recentred && Time.unscaledTime < _modGcHeldSince + _modGcHoldMost && _modGcHold) return;
            _modGcHeldSince = -1f;
            try { GC.EndNoGCRegion(); } catch (InvalidOperationException) { ModGcHoldsRanOut++; }
        }

        /// <summary>Console "gcsched [0|1] [cap MB] [idle MB] [long idle MB]".</summary>
        [System.Runtime.InteropServices.DllImport("GameAssembly")] private static extern bool il2cpp_gc_is_incremental();
        [System.Runtime.InteropServices.DllImport("GameAssembly")] private static extern bool il2cpp_gc_has_strict_wbarriers();
        [System.Runtime.InteropServices.DllImport("GameAssembly")] private static extern long il2cpp_gc_get_max_time_slice_ns();

        internal static void GcCommand(string[] a, StringBuilder sb)
        {
            try { sb.AppendLine($"incremental {il2cpp_gc_is_incremental()} strict barriers {il2cpp_gc_has_strict_wbarriers()} slice {il2cpp_gc_get_max_time_slice_ns()} ns"); }
            catch (Exception ex) { sb.AppendLine("incremental? " + ex.Message); }
            if (a.Length > 1) _gcSchedule = a[1] == "1";
            if (a.Length > 2) _gcCapMb = long.Parse(a[2]);
            if (a.Length > 3) _gcIdleMinMb = long.Parse(a[3]);
            if (a.Length > 4) _gcLongIdleMinMb = long.Parse(a[4]);
            sb.AppendLine($"mod gc hold {_modGcHold} {_modGcHoldMb} MB, {_modGcHoldAfter} frames after the recentre: {ModGcHolds} held, {ModGcHoldsFailed} failed, {ModGcHoldsRanOut} ran out");
            long grown = IL2CPP.il2cpp_gc_get_used_size() - _gcBase;
            int n = GcIdle + GcCapped;
            sb.AppendLine($"gc schedule {_gcSchedule} (collector {(IL2CPP.il2cpp_gc_is_disabled() ? "left to the mod" : "the game's")}): cap {_gcCapMb} MB, idle {_gcIdleMinMb} MB after {_gcIdleSeconds} s; " +
                          $"rest collected {_gcRestCollected} at {_gcRestPos} now {_gcLastPos} still {_gcStill:0.0} s; still frames skipped while the world loads {GcBusySkips}; collected {GcIdle} standing ({GcLongIdle} after {_gcLongIdleSeconds:0} s past {_gcLongIdleMinMb} MB), {GcCapped} at the cap, {(n > 0 ? GcMsSum / n : 0):0} ms each, worst {GcMsWorst:0}; grown {grown / 1048576} MB, heap {IL2CPP.il2cpp_gc_get_heap_size() / 1048576} MB; live after the last collection {_gcBase / 1048576} MB");
        }
    }
}
