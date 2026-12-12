using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Squares of the world that have a map, in the camera's view, and not drawn yet: black until the map comes (a
    /// far corner of the view on a first walk through a zone). Counted every frame; each stretch is told when it ends
    /// with what the load was doing when it began. Console "holes" (and "holes 0" to start counting again).
    /// </summary>
    public partial class OpenWorldMod
    {
        public static int ViewHoleFrames, ViewHoleStretches, ViewHoleLongest, ViewHoleFramesSeen;
        private static readonly Dictionary<(int x, int y), (int since, long map, string why)> ViewHoleSince =
            new Dictionary<(int x, int y), (int since, long map, string why)>();
        private static readonly HashSet<(int x, int y)> ViewDrawnCells = new HashSet<(int x, int y)>();
        private static readonly List<(int x, int y)> ViewHoleGone = new List<(int x, int y)>();
        private static readonly List<string> ViewHoleNotes = new List<string>();
        private static long _viewHoleCentre;

        private static void ViewHoleTick()
        {
            if (_mode == 0 || _indoor || _centerId == 0 || _zoomNow <= 0f) return;
            if (_viewHoleCentre != _centerId) { EndViewHoles(null, "the step"); _viewHoleCentre = _centerId; }
            ViewHoleFramesSeen++;
            ViewDrawnCells.Clear();
            ViewDrawnCells.Add((0, 0));
            foreach (var (mapId, r) in ByMap)
                if (Alive(r) && Placed.Contains(r.Pointer) && Wanted.TryGetValue(mapId, out var off)) ViewDrawnCells.Add(CellOf(off));
            if (_ghost != null && _ghostId != 0) ViewDrawnCells.Add(CellOf(_ghostOffset));     // the map left after a jump
            float halfH = _zoomNow, halfW = _zoomNow * _aspect;
            var a = CellAt(_camAt.x - halfW, _camAt.y - halfH);
            var b = CellAt(_camAt.x + halfW, _camAt.y + halfH);
            bool any = false;
            for (int x = a.x; x <= b.x; x++)
                for (int y = a.y; y <= b.y; y++)
                {
                    var c = (x, y);
                    if (ViewDrawnCells.Contains(c) || WorldHole(_centerId, c)) continue;
                    any = true;
                    if (ViewHoleSince.ContainsKey(c)) continue;
                    long map = 0;
                    foreach (var (id, off) in Wanted) if (CellOf(off) == c) { map = id; break; }
                    string why = map == 0 ? "not wanted yet"
                               : map == _loadingId ? "loading"
                               : Pending.Contains(map) ? $"waiting, {Pending.Count} in the queue" + (_loadingId != 0 ? $", {_loadingId} loading" : "")
                               : ByMap.ContainsKey(map) ? "loaded, not placed" : "wanted, not asked";
                    ViewHoleSince[c] = (_frame, map, why);
                }
            if (any) ViewHoleFrames++;
            if (ViewHoleSince.Count > 0) EndViewHoles(c => !ViewDrawnCells.Contains(c) && !WorldHole(_centerId, c) && InView(c, a, b), null);
        }

        private static bool InView((int x, int y) c, (int x, int y) a, (int x, int y) b) => c.x >= a.x && c.x <= b.x && c.y >= a.y && c.y <= b.y;

        /// <summary>The stretches that are over (all of them when still is null), each told.</summary>
        private static void EndViewHoles(Func<(int x, int y), bool> still, string cut)
        {
            if (ViewHoleSince.Count == 0) return;
            ViewHoleGone.Clear();
            foreach (var c in ViewHoleSince.Keys) if (still == null || !still(c)) ViewHoleGone.Add(c);
            foreach (var c in ViewHoleGone)
            {
                var (since, map, why) = ViewHoleSince[c];
                ViewHoleSince.Remove(c);
                int frames = _frame - since;
                if (frames <= 0) continue;
                ViewHoleStretches++;
                ViewHoleLongest = Math.Max(ViewHoleLongest, frames);
                ViewHoleNotes.Add($"t{since} cell {c.x},{c.y} of {_viewHoleCentre} map {map}: {frames} frames undrawn in view{(cut != null ? " until " + cut : "")}; at first {why}");
                if (ViewHoleNotes.Count > 40) ViewHoleNotes.RemoveAt(0);
            }
        }

        internal static void ViewHolesCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && a[1] == "0")
            {
                ViewHoleFrames = ViewHoleStretches = ViewHoleLongest = ViewHoleFramesSeen = 0;
                ViewHoleSince.Clear(); ViewHoleNotes.Clear();
            }
            sb.AppendLine($"frames with a map's square in view undrawn: {ViewHoleFrames} of {ViewHoleFramesSeen}; stretches {ViewHoleStretches}, longest {ViewHoleLongest} frames; open {ViewHoleSince.Count}");
            foreach (var n in ViewHoleNotes) sb.AppendLine(n);
        }
    }
}
