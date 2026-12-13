using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// A neighbour's decor layer is one renderer with a submesh, and so a draw call, per piece: hundreds a map.
    /// A submesh is not drawn at all while its slot holds no material, so the gate takes the material away from
    /// every submesh that cannot show - all its pieces cut by the cull, or its box off the screen (with a margin) -
    /// and gives it back the moment it can. The centre map is never gated: the client keeps its own renderers.
    /// </summary>
    public partial class OpenWorldMod
    {
        private sealed class GateState
        {
            public MeshRenderer Rend;
            public MeshPieces P;
            public long Map;
            public Material[] Taken;
            public bool[] Cut, Off;
            public float[] Box;                 // per submesh x0, y0, x1, y1 in the world; empty submeshes x0 > x1
            public float[] Local;               // the same about the layer's own object, kept while its pieces stand
            public MeshPieces LocalP; public float LocalOffX, LocalOffY; public int LocalCount;
            public float AtX = float.NaN, AtY;
            public bool Seen;
        }

        private static readonly Dictionary<IntPtr, GateState> Gates = new Dictionary<IntPtr, GateState>();
        private static readonly Dictionary<IntPtr, GateState> GateOfRend = new Dictionary<IntPtr, GateState>();
        private static readonly Dictionary<MeshPieces, int[][]> SubPieces = new Dictionary<MeshPieces, int[][]>();
        private static bool _gate = true, _gateDirty;
        private static float _gatePad = 40f;
        private static (float x0, float y0, float x1, float y1) _gateView;
        public static int GatedOff, GateChanges;

        /// <summary>The pieces each submesh draws.</summary>
        private static int[][] PiecesBySub(MeshPieces p)
        {
            if (SubPieces.TryGetValue(p, out var subs)) return subs;
            int n = p.SubStart.Length - 1;
            subs = new int[n][];
            var set = new HashSet<int>();
            for (int s = 0; s < n; s++)
            {
                set.Clear();
                for (int t = p.SubStart[s]; t < p.SubStart[s + 1]; t += 3) set.Add(p.Comp[p.Tris[t]]);
                subs[s] = set.ToArray();
            }
            return SubPieces[p] = subs;
        }

        /// <summary>Called by the cull for every neighbour decor layer it reads: where its submeshes stand now.</summary>
        private static void GateSee(MeshFilter mf, MeshPieces p, long mapId, Vector3 at)
        {
            if (!_gate || p.SubStart == null || p.SubStart.Length < 2) return;
            if (!Gates.TryGetValue(mf.Pointer, out var g))
            {
                var rend = mf.GetComponent<MeshRenderer>();
                if (rend == null) return;
                int n = p.SubStart.Length - 1;
                g = new GateState { Rend = rend, Taken = new Material[n], Cut = new bool[n], Off = new bool[n], Box = new float[n * 4] };
                Gates[mf.Pointer] = g;
                GateOfRend[rend.Pointer] = g;
                Unify(rend);
            }
            // A new gate knows nothing of the cut yet: the rules run on the layer again to tell it.
            if (g.P != p) { g.P = p; Array.Clear(g.Cut, 0, g.Cut.Length); p.RuleDone = false; }
            g.Map = mapId;
            g.Seen = true;
            // Every cull asked each piece's box of every submesh of every neighbour again (2-3 ms a cull, and a
            // cull comes with every map placed and every step): the boxes about the layer's own object are kept
            // while its pieces stand, and a layer that has not moved is left as it is.
            bool fresh = g.Local == null || g.LocalP != p || g.LocalOffX != p.Off.x || g.LocalOffY != p.Off.y || g.LocalCount != p.Boxes.Count;
            if (fresh)
            {
                var subs = PiecesBySub(p);
                g.Local ??= new float[g.Box.Length];
                for (int s = 0; s < subs.Length && s * 4 + 3 < g.Local.Length; s++)
                {
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                    foreach (int c in subs[s])
                    {
                        if (!p.Boxes.TryGetValue(c, out var b)) continue;
                        if (b.x0 < x0) x0 = b.x0;
                        if (b.y0 < y0) y0 = b.y0;
                        if (b.x1 > x1) x1 = b.x1;
                        if (b.y1 > y1) y1 = b.y1;
                    }
                    g.Local[s * 4] = x0; g.Local[s * 4 + 1] = y0; g.Local[s * 4 + 2] = x1; g.Local[s * 4 + 3] = y1;
                }
                g.LocalP = p; g.LocalOffX = p.Off.x; g.LocalOffY = p.Off.y; g.LocalCount = p.Boxes.Count;
                GateBoxesRead++;
            }
            else if (g.AtX == at.x && g.AtY == at.y) return;
            for (int k = 0; k + 3 < g.Box.Length; k += 4)
            {
                g.Box[k] = g.Local[k] + at.x; g.Box[k + 1] = g.Local[k + 1] + at.y; g.Box[k + 2] = g.Local[k + 2] + at.x; g.Box[k + 3] = g.Local[k + 3] + at.y;
            }
            g.AtX = at.x; g.AtY = at.y;
            _gateDirty = true;
        }
        public static int GateBoxesRead;

        /// <summary>The cull's verdict on a layer: which submeshes have every piece hidden.</summary>
        private static void GateCut(MeshFilter mf, MeshPieces p, HashSet<int> hide)
        {
            if (!Gates.TryGetValue(mf.Pointer, out var g) || g.P != p) return;
            var subs = PiecesBySub(p);
            bool changed = false;
            for (int s = 0; s < subs.Length && s < g.Cut.Length; s++)
            {
                bool all = subs[s].Length > 0;
                foreach (int c in subs[s]) if (!hide.Contains(c)) { all = false; break; }
                if (all != g.Cut[s]) { g.Cut[s] = all; changed = true; }
            }
            if (changed) GateApply(g);
        }

        /// <summary>
        /// The world recentred: every submesh's box goes with its map. The boxes were set again only by the next
        /// cull, and a recentre whose cull comes a frame later judged every neighbour by where it stood a map ago:
        /// for that frame the houses on screen lost their materials (bare ground and a black band).
        /// </summary>
        private static void ShiftGate(Vector3 shift)
        {
            foreach (var g in Gates.Values)
            {
                for (int k = 0; k + 3 < g.Box.Length; k += 4)
                {
                    if (g.Box[k] > g.Box[k + 2]) continue;      // an empty submesh
                    g.Box[k] -= shift.x; g.Box[k + 1] -= shift.y; g.Box[k + 2] -= shift.x; g.Box[k + 3] -= shift.y;
                }
                g.AtX = float.NaN;      // the next cull writes them again from where the layer stands then
            }
            _gateView = (_gateView.x0 - shift.x, _gateView.y0 - shift.y, _gateView.x1 - shift.x, _gateView.y1 - shift.y);
        }

        private static void GateCullStart()
        {
            foreach (var g in Gates.Values) g.Seen = false;
        }

        /// <summary>After a cull: a layer it no longer read (its map gone or now the centre) gets everything back.</summary>
        private static void GateCullEnd()
        {
            List<IntPtr> gone = null;
            foreach (var (ptr, g) in Gates)
                if (!g.Seen) (gone ??= new List<IntPtr>()).Add(ptr);
            if (gone == null) return;
            foreach (var ptr in gone)
            {
                var g = Gates[ptr];
                GateRestore(g);
                Gates.Remove(ptr);
                foreach (var k in GateOfRend.Where(kv => kv.Value == g).Select(kv => kv.Key).ToList()) GateOfRend.Remove(k);
            }
        }

        private static void GateRestore(GateState g)
        {
            Array.Clear(g.Cut, 0, g.Cut.Length);
            Array.Clear(g.Off, 0, g.Off.Length);
            GateApply(g);
        }

        private static void GiveSubmeshesBack()
        {
            Ununify();
            foreach (var g in Gates.Values) GateRestore(g);
            Gates.Clear();
            GateOfRend.Clear();
            SubPieces.Clear();
        }

        /// <summary>The material a slot had before the gate took it (the cut copies draw in its place).</summary>
        private static Material TakenMaterial(MeshRenderer rend, int sub) => TakenMaterial(rend.Pointer, sub);
        private static Material TakenMaterial(IntPtr rend, int sub)
            => GateOfRend.TryGetValue(rend, out var g) && sub < g.Taken.Length ? g.Taken[sub] : null;

        /// <summary>A renderer's materials as it draws them when whole: the slots the gate took hold their own again.</summary>
        private static Material[] WholeMaterials(Renderer rend)
        {
            var got = rend.sharedMaterials;
            var mats = new Material[got.Length];
            for (int s = 0; s < mats.Length; s++) mats[s] = got[s] ?? TakenMaterial(rend.Pointer, s);
            return mats;
        }

        private static void GateApply(GateState g)
        {
            if (!Alive(g.Rend)) return;
            // Unity's "== null" on a material comes back boxed through the bridge: an empty slot is a null wrapper.
            var mats = (Material[])g.Rend.sharedMaterials;
            bool changed = false, given = false;
            for (int s = 0; s < mats.Length && s < g.Taken.Length; s++)
            {
                bool shut = g.Cut[s] || g.Off[s], empty = ReferenceEquals(mats[s], null);
                if (shut && !empty) { g.Taken[s] = mats[s]; mats[s] = null; changed = true; }
                else if (!shut && empty && !ReferenceEquals(g.Taken[s], null)) { mats[s] = g.Taken[s]; g.Taken[s] = null; changed = given = true; PivotsGivenBackTo(mats[s], g.Map); }
            }
            if (!changed) return;
            g.Rend.sharedMaterials = mats; _matVersion++;
            GateChanges++;
            // The order of the map's sortable layer reads its materials again.
            if (Orders.TryGetValue(g.Map, out var stale)) stale.Mats = null;
            // A slot given back may share its material with another: the order makes it a copy of its own.
            if (given && Orders.TryGetValue(g.Map, out var order)) order.Signature = long.MinValue;
        }

        /// <summary>Each frame after the camera: shut what left the screen, open what comes into it.</summary>
        internal static void GateTick()
        {
            if (!_gate || _mode == 0 || Gates.Count == 0 || _zoomNow <= 0) return;
            float halfH = _zoomNow + _gatePad, halfW = _zoomNow * _aspect + _gatePad;
            var view = (_camAt.x - halfW, _camAt.y - halfH, _camAt.x + halfW, _camAt.y + halfH);
            // The view moves a little each frame while walking: only a step of some units is worth a pass.
            if (!_gateDirty && Math.Abs(view.Item1 - _gateView.x0) < 8f && Math.Abs(view.Item2 - _gateView.y0) < 8f &&
                Math.Abs(view.Item3 - _gateView.x1) < 8f && Math.Abs(view.Item4 - _gateView.y1) < 8f) return;
            _gateDirty = false;
            _gateView = view;
            int off = 0;
            foreach (var g in Gates.Values)
            {
                bool changed = false;
                for (int s = 0; s < g.Off.Length; s++)
                {
                    int k = s * 4;
                    bool o = g.Box[k] > g.Box[k + 2] || g.Box[k + 2] < view.Item1 || g.Box[k] > view.Item3 ||
                             g.Box[k + 3] < view.Item2 || g.Box[k + 1] > view.Item4;
                    if (o) off++;
                    if (o != g.Off[s]) { g.Off[s] = o; changed = true; }
                }
                if (changed) GateApply(g);
            }
            GatedOff = off;
        }

        private static string GateReport() =>
            $"gate {_gate} pad {_gatePad:0}: {Gates.Count} layers, {GatedOff} submeshes off screen, " +
            $"{Gates.Values.Sum(g => g.Cut.Count(c => c))} cut, changes {GateChanges}, boxes read {GateBoxesRead} times; unify {_unify}: {UnifiedKeywords} of {Unified.Count} materials given the moving variant";
    }
}
