using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Some areas paint each map on a picture of its own: a sky over floating islands (the divine dimensions), fog
    /// over a dungeon's walls. Two maps' pictures do not match, and clipped at the edge (Stencil.cs) they met in a
    /// straight line, a rectangle of brighter sky in a darker one. A map's backdrop (a plain rectangle under all of
    /// its ground) is drawn by a copy instead, outside the clip, that runs a band past each edge where another map
    /// is drawn: of two neighbours, the one drawn first keeps its picture solid over the band and the other fades in
    /// over it, so one picture turns into the other. The plain base of ordinary maps (earth, water) gets the same and
    /// lies under every map's ground, where nobody sees the band.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _featherBackdrops = true;
        internal static float _featherBand = 220f;          // the width of the fade, across the edge
        private sealed class Backdrop
        {
            public GameObject Go; public Transform GoT; public MeshRenderer Rend; public Mesh Mesh;
            public MeshRenderer Layer; public Transform LayerT; public GameObject LayerGo;
            public IntPtr MeshPtr; public int Piece; public long Map; public long Shape; public int Stamp; public int Slot;
        }
        private static readonly List<Backdrop> Backdrops = new List<Backdrop>();
        private static readonly Dictionary<long, float> FeatherSolids = new Dictionary<long, float>();
        // One copy of each ground material, without the clip.
        private static readonly Dictionary<IntPtr, Material> FreeMaterial = new Dictionary<IntPtr, Material>();
        private static GameObject _backdropRoot;
        public static int BackdropsMade;

        private static bool StampBackdrops(IntPtr meshPtr)
        {
            bool any = false;
            foreach (var b in Backdrops) if (b.MeshPtr == meshPtr) { b.Stamp = _cullStamp; any = true; }
            return any;
        }

        /// <summary>Draws a backdrop piece by a feathered copy. False when the piece is not a plain rectangle.</summary>
        private static bool FeatherBackdrop(LayerPieces l, int piece, int i, List<(MapRenderer r, Vector3 origin, bool centre)> maps,
                                            List<Box> rects, bool[] fullGround, Vector3[] verts, Vector2[] uvs, Color[] cols, bool offerOnly = false, int slot = 0)
        {
            var p = l.P;
            if (verts == null || uvs == null || !p.First.TryGetValue(piece, out int start)) return false;
            var vs = new List<int>(6);
            for (int k = start; k + 2 < p.Tris.Length && p.Comp[p.Tris[k]] == piece; k += 3)
                for (int n = 0; n < 3; n++) if (!vs.Contains(p.Tris[k + n])) vs.Add(p.Tris[k + n]);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (int v in vs) { var q = verts[v]; x0 = Math.Min(x0, q.x); x1 = Math.Max(x1, q.x); y0 = Math.Min(y0, q.y); y1 = Math.Max(y1, q.y); }
            if (x1 - x0 < 1f || y1 - y0 < 1f) return false;
            float tol = Math.Max(3f, 0.005f * Math.Max(x1 - x0, y1 - y0));
            int a = -1, bx = -1, by = -1;
            foreach (int v in vs)
            {
                var q = verts[v];
                bool left = Math.Abs(q.x - x0) < tol, right = Math.Abs(q.x - x1) < tol, low = Math.Abs(q.y - y0) < tol, high = Math.Abs(q.y - y1) < tol;
                if (!(left || right) || !(low || high)) return false;
                if (left && low) a = v; else if (right && low) bx = v; else if (left && high) by = v;
            }
            if (a < 0 || bx < 0 || by < 0) return false;
            Vector2 u0 = uvs[a], du = uvs[bx] - uvs[a], dv = uvs[by] - uvs[a];
            float z = verts[a].z;
            var colour = cols != null && a < cols.Length ? cols[a] : Color.white;

            var at = PositionOf(l.Mf.transform);
            var own = rects[i];
            float ox0 = own.xMin - at.x, ox1 = own.xMax - at.x, oy0 = own.yMin - at.y, oy1 = own.yMax - at.y;
            float h = _featherBand / 2;
            // Each side: no map drawn there (the picture keeps its margin), a map drawn after this one (this picture
            // stays solid over the band) or before it (this one fades in over the band).
            int Side(Func<Box, bool> touches)
            {
                int found = 0;
                for (int j = 0; j < rects.Count; j++)
                {
                    if (j == i || !touches(rects[j])) continue;
                    // Fading in needs the earlier picture solid under the band: a map without a full base has none.
                    found = DrawnBefore(maps[j].origin, maps[i].origin) && fullGround[j] ? -1 : Math.Max(found, 1);
                    if (found < 0) break;
                }
                return found;
            }
            bool RowsMeet(Box o) => o.yMax > own.yMin + 1f && o.yMin < own.yMax - 1f;
            bool ColsMeet(Box o) => o.xMax > own.xMin + 1f && o.xMin < own.xMax - 1f;
            int left_ = Side(o => RowsMeet(o) && Math.Abs(o.xMax - own.xMin) < 2f);
            int right_ = Side(o => RowsMeet(o) && Math.Abs(o.xMin - own.xMax) < 2f);
            int low_ = Side(o => ColsMeet(o) && Math.Abs(o.yMax - own.yMin) < 2f);
            int high_ = Side(o => ColsMeet(o) && Math.Abs(o.yMin - own.yMax) < 2f);
            // A picture painted over the base (islands over a dimension's sky) keeps no margin into the void, where
            // its islands stood one map away from any other: it thins out past its own edge on every side.
            if (slot > 0) { if (left_ == 0) left_ = 1; if (right_ == 0) right_ = 1; if (low_ == 0) low_ = 1; if (high_ == 0) high_ = 1; }
            float ex0 = left_ == 0 ? x0 : Math.Max(x0, ox0 - h), ex1 = right_ == 0 ? x1 : Math.Min(x1, ox1 + h);
            float ey0 = low_ == 0 ? y0 : Math.Max(y0, oy0 - h), ey1 = high_ == 0 ? y1 : Math.Min(y1, oy1 + h);
            if (ex1 - ex0 < 1f || ey1 - ey0 < 1f) return false;
            long shape = 17;
            foreach (float f in new[] { ex0, ey0, ex1, ey1, left_, right_, low_, high_, _featherBand })
                shape = unchecked(shape * 31 + (long)Math.Round(f));

            // The fade, on every side with a drawn neighbour: 1 at its own edge, 0 at the band's outer side. Each
            // picture is whole over its own map and thins out over the next one's, so nothing ends in a line: a
            // picture with clear parts (a lake bed under translucent water) left a lighter rectangle where the
            // copy kept solid under its neighbour's stopped.
            // With no map drawn past a side, the picture keeps its margin and thins out over its last band into
            // the void (filled with the current map's picture's mean colour, Voids.cs) instead of ending in a line.
            float Ramp(float t, float edge, int side, bool lowSide, float end)
            {
                float s = side != 0 ? (lowSide ? (t - (edge - h)) / h : ((edge + h) - t) / h)
                                    : (lowSide ? (t - end) / h : (end - t) / h);
                return Mathf.Clamp01(s);
            }
            float AlphaAt(float x, float y) =>
                Ramp(x, ox0, left_, true, ex0) * Ramp(x, ox1, right_, false, ex1) * Ramp(y, oy0, low_, true, ey0) * Ramp(y, oy1, high_, false, ey1);
            var xs = new SortedSet<float> { ex0, ex1 };
            var ys = new SortedSet<float> { ey0, ey1 };
            foreach (float e in new[] { ox0 - h, ox0, ox0 + h, ox1 - h, ox1, ox1 + h, ex0 + h, ex1 - h }) if (e > ex0 && e < ex1) xs.Add(e);
            foreach (float e in new[] { oy0 - h, oy0, oy0 + h, oy1 - h, oy1, oy1 + h, ey0 + h, ey1 - h }) if (e > ey0 && e < ey1) ys.Add(e);

            long mapId = maps[i].r.dfkf;
            if (maps[i].centre)
            {
                var lr = l.Mf.GetComponent<MeshRenderer>();
                var lm = lr != null ? WholeMaterials(lr) : null;
                int sb_ = 0;
                while (sb_ + 1 < p.IndexStart.Length && p.SubStart[sb_ + 1] <= start) sb_++;
                if (lm != null && sb_ < lm.Length && lm[sb_] != null) OfferVoidBackdrop(mapId, lm[sb_].mainTexture, u0, du, dv, (x1 - x0) * (y1 - y0));
            }
            if (offerOnly) return false;
            var copy = Backdrops.FirstOrDefault(c => c.MeshPtr == l.Mesh.Pointer && c.Piece == piece);
            if (copy != null && copy.Shape == shape && Alive(copy.Go)) { copy.Stamp = _cullStamp; copy.Map = mapId; copy.Slot = slot; return true; }
            var layer = l.Mf.GetComponent<MeshRenderer>();
            if (layer == null) return false;
            int sub = 0;
            while (sub + 1 < p.IndexStart.Length && p.SubStart[sub + 1] <= start) sub++;
            var mats = WholeMaterials(layer);
            var mat = sub < mats.Length ? mats[sub] : null;
            if (mat == null) return false;
            if (!FreeMaterial.TryGetValue(mat.Pointer, out var free) || !Alive(free))
            {
                free = new Material(mat) { name = "OpenWorld backdrop" };
                // Outside the clip: the stencil state the material came with.
                if (StencilTouched.TryGetValue(mat.Pointer, out var was)) RestoreStencil(was, free);
                else if (free.HasProperty("_StencilComp")) free.SetFloat("_StencilComp", 8f);
                FreeMaterial[mat.Pointer] = free;
            }

            var X = xs.ToArray(); var Y = ys.ToArray();
            var P = new Vector3[X.Length * Y.Length]; var U = new Vector2[P.Length]; var C = new Color[P.Length];
            for (int yi = 0; yi < Y.Length; yi++)
                for (int xi = 0; xi < X.Length; xi++)
                {
                    int v = yi * X.Length + xi;
                    float x = X[xi], y = Y[yi];
                    P[v] = new Vector3(x, y, z);
                    U[v] = u0 + du * ((x - x0) / (x1 - x0)) + dv * ((y - y0) / (y1 - y0));
                    var c = colour; c.a *= AlphaAt(x, y); C[v] = c;
                }
            var I = new List<int>();
            for (int yi = 0; yi + 1 < Y.Length; yi++)
                for (int xi = 0; xi + 1 < X.Length; xi++)
                {
                    int v = yi * X.Length + xi, w = v + X.Length;
                    I.Add(v); I.Add(w); I.Add(v + 1); I.Add(v + 1); I.Add(w); I.Add(w + 1);
                }
            if (copy == null || !Alive(copy.Go))
            {
                if (copy != null) Backdrops.Remove(copy);
                if (_backdropRoot == null) _backdropRoot = new GameObject("OpenWorld Backdrops");
                var go = new GameObject("OpenWorld backdrop") { layer = l.Mf.gameObject.layer };
                go.transform.SetParent(_backdropRoot.transform, false);
                var mesh = new Mesh { name = "OpenWorld backdrop" };
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var rend = go.AddComponent<MeshRenderer>();
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
                copy = new Backdrop { Go = go, GoT = go.transform, Rend = rend, Mesh = mesh, MeshPtr = l.Mesh.Pointer, Piece = piece };
                Backdrops.Add(copy);
                BackdropsMade++;
            }
            copy.Layer = layer; copy.LayerT = layer.transform; copy.LayerGo = layer.gameObject;
            copy.Map = mapId; copy.Shape = shape; copy.Stamp = _cullStamp; copy.Slot = slot;
            copy.GoT.position = at;
            copy.Rend.sharedMaterial = free;
            copy.Rend.sortingLayerID = layer.sortingLayerID;
            copy.Mesh.Clear();
            copy.Mesh.vertices = P; copy.Mesh.uv = U; copy.Mesh.colors = C;
            var idx = I.ToArray();
            try { copy.Mesh.SetIndices(idx, MeshTopology.Triangles, 0); }
            catch (NotSupportedException) { copy.Mesh.SetTriangles(idx, 0); }
            try { copy.Mesh.RecalculateBounds(); } catch { }
            return true;
        }

        /// <summary>Which of two maps draws its backdrop first: the one farther north, then farther west.</summary>
        private static bool DrawnBefore(Vector3 a, Vector3 b) => a.y > b.y + 1f || (Math.Abs(a.y - b.y) <= 1f && a.x < b.x);

        /// <summary>After a cull: copies nobody asked for go, the others are put in drawing order, under all ground.</summary>
        private static void BackdropCullEnd(List<(MapRenderer r, Vector3 origin, bool centre)> maps)
        {
            for (int k = Backdrops.Count - 1; k >= 0; k--)
            {
                var b = Backdrops[k];
                if (b.Stamp == _cullStamp && Alive(b.Go)) continue;
                if (Alive(b.Go)) UnityEngine.Object.Destroy(b.Go);
                if (Alive(b.Mesh)) UnityEngine.Object.Destroy(b.Mesh);
                Backdrops.RemoveAt(k);
            }
            var order = maps.OrderByDescending(m => Mathf.RoundToInt(m.origin.y)).ThenBy(m => m.origin.x).Select(m => m.r.dfkf).ToList();
            foreach (var b in Backdrops)
            {
                int rank = order.IndexOf(b.Map);
                b.Rend.sortingOrder = -1100 + 2 * Math.Max(0, rank) + Math.Min(1, b.Slot);
            }
        }

        /// <summary>Every frame: the copies follow their layers (shown, place).</summary>
        private static void BackdropTick()
        {
            for (int k = Backdrops.Count - 1; k >= 0; k--)
            {
                var b = Backdrops[k];
                if (!Alive(b.Go)) { Backdrops.RemoveAt(k); continue; }
                if (!Alive(b.Layer)) { UnityEngine.Object.Destroy(b.Go); if (Alive(b.Mesh)) UnityEngine.Object.Destroy(b.Mesh); Backdrops.RemoveAt(k); continue; }
                bool on = EnabledOf(b.Layer) && ActiveInHierarchyOf(b.LayerGo);
                if (ActiveSelfOf(b.Go) != on) b.Go.SetActive(on);
                if (!on) continue;
                var lp = PositionOf(b.LayerT); var gp = PositionOf(b.GoT);
                if (gp.x != lp.x || gp.y != lp.y || gp.z != lp.z) b.GoT.position = lp;
            }
        }

        private static void ClearBackdrops()
        {
            foreach (var b in Backdrops)
            {
                if (Alive(b.Go)) UnityEngine.Object.Destroy(b.Go);
                if (Alive(b.Mesh)) UnityEngine.Object.Destroy(b.Mesh);
            }
            Backdrops.Clear();
        }
    }
}
