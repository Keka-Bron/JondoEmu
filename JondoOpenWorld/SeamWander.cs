using System;
using System.Collections.Generic;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Two drawn maps that are not each other's neighbours (the stencil side of it; Seams.cs is about translucent
    /// decor). Where the world keeps two generations of a place (the castle of Amakna: 3333 beside the harbour
    /// 68419586, whose own left neighbour does not exist), the maps the
    /// mod puts side by side were never painted to meet: grass stopped against water in a straight line as tall as
    /// the map. Neither picture can be made to continue the other, so the line is made a shore instead of a cut:
    /// along such an edge the stencil's border wanders (the same three sines as the veils, in world coordinates,
    /// so it does not move at a recentre), each map's number going a little way into the other's rectangle, where
    /// its ground's painted margin shows. It runs to nothing at both ends of the edge.
    /// An edge is one of these when neither map names the other past it and at least one names a different map
    /// there; two maps that name nothing past the edge are left as they are.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _seamWander = true;
        internal static float _seamAcross = 70f, _seamAlong = 26f;     // how far the border wanders: side edges, top and bottom edges
        private const float SeamStep = 14f, SeamEnds = 110f;
        private static readonly Dictionary<(long, long), bool> SeamsKnown = new Dictionary<(long, long), bool>();
        public static int SeamsWandering;
        internal static readonly List<string> SeamsNamed = new List<string>();     // the last sync's, for the console

        /// <summary>
        /// Whether the edge from a toward b (0 right, 2 bottom, 4 left, 6 top) joins two maps that are not
        /// neighbours: neither names the other past that side (scroll passage, or its own data where the table
        /// has no word), and at least one names another map there.
        /// </summary>
        private static bool Unlinked(MapRenderer ra, MapRenderer rb, int dir)
        {
            long a = ra.dfkf, b = rb.dfkf;
            if (SeamsKnown.TryGetValue((a, b), out bool known)) return known;
            long na = SideOf(ra, dir), nb = SideOf(rb, (dir + 4) % 8);
            if (na == NotKnown || nb == NotKnown) return false;      // a map's data not there yet: asked again
            bool unlinked = na != b && nb != a && (na > 0 || nb > 0);
            if (SeamsKnown.Count > 4000) SeamsKnown.Clear();
            return SeamsKnown[(a, b)] = unlinked;
        }

        private const long NotKnown = long.MinValue;

        /// <summary>The map a map names past a side; 0 for none, NotKnown while its data is not there.</summary>
        private static long SideOf(MapRenderer r, int dir)
        {
            try
            {
                var d = (r.dfkd ?? r.dfke)?.mapData;
                if (d == null) return NotKnown;
                long n = NeighbourOf(r.dfkf, dir, dir == 0 ? d.rightNeighbourId : dir == 4 ? d.leftNeighbourId : dir == 6 ? d.topNeighbourId : d.bottomNeighbourId);
                return n > 0 ? n : 0;
            }
            catch { return NotKnown; }
        }

        /// <summary>
        /// The triangles in which map i's number goes over a map it is not a neighbour of: on each such edge, the
        /// strip between the straight edge and the wandering border, on the other map's side.
        /// </summary>
        private static void SeamBulges(int i, List<(MapRenderer r, Vector3 origin, bool centre)> maps, List<Box> rects, Vector2 worldOff, float z, List<Vector3> verts, List<int> idx)
        {
            var me = rects[i];
            for (int j = 0; j < rects.Count; j++)
            {
                if (j == i) continue;
                var o = rects[j];
                float y0 = Math.Max(me.yMin, o.yMin), y1 = Math.Min(me.yMax, o.yMax);
                float x0 = Math.Max(me.xMin, o.xMin), x1 = Math.Min(me.xMax, o.xMax);
                if (y1 - y0 > 1f)
                {
                    if (Math.Abs(o.xMin - me.xMax) < 2f && Unlinked(maps[i].r, maps[j].r, 0)) { Strip(true, me.xMax, 1f, y0, y1); Named(j, "right"); }
                    else if (Math.Abs(o.xMax - me.xMin) < 2f && Unlinked(maps[i].r, maps[j].r, 4)) Strip(true, me.xMin, -1f, y0, y1);
                }
                if (x1 - x0 > 1f)
                {
                    if (Math.Abs(o.yMin - me.yMax) < 2f && Unlinked(maps[i].r, maps[j].r, 6)) { Strip(false, me.yMax, 1f, x0, x1); Named(j, "top"); }
                    else if (Math.Abs(o.yMax - me.yMin) < 2f && Unlinked(maps[i].r, maps[j].r, 2)) Strip(false, me.yMin, -1f, x0, x1);
                }
            }

            // Each edge once, from its left or lower map, with what each of the two names past it.
            void Named(int j, string side)
            {
                int dir = side == "right" ? 0 : 6;
                SeamsNamed.Add($"{maps[i].r.dfkf} {side} {maps[j].r.dfkf} (names {SideOf(maps[i].r, dir)}; the other names {SideOf(maps[j].r, (dir + 4) % 8)})");
            }

            // side: the edge runs along y at x = edge. into: +1 when the other map lies on the greater side.
            void Strip(bool side, float edge, float into, float s0, float s1)
            {
                float amp = side ? _seamAcross : _seamAlong;
                float off = side ? worldOff.y : worldOff.x, seed = (edge + (side ? worldOff.x : worldOff.y)) * 0.0037f;
                int n = Math.Max(2, (int)Math.Ceiling((s1 - s0) / SeamStep));
                int pe = -1, pw = -1;
                for (int k = 0; k <= n; k++)
                {
                    float t = s0 + (s1 - s0) * k / n;
                    float ends = Mathf.Clamp01((t - s0) / SeamEnds) * Mathf.Clamp01((s1 - t) / SeamEnds);
                    // The border's place past the straight edge, toward the greater side: the same for both maps.
                    float g = amp * (2f * Wander(t + off, seed) - 1f) * ends;
                    float width = Math.Max(0f, g * into);
                    verts.Add(side ? new Vector3(edge, t, z) : new Vector3(t, edge, z));
                    verts.Add(side ? new Vector3(edge + into * width, t, z) : new Vector3(t, edge + into * width, z));
                    int ve = verts.Count - 2, vw = verts.Count - 1;
                    if (k > 0) { idx.Add(pe); idx.Add(pw); idx.Add(ve); idx.Add(ve); idx.Add(pw); idx.Add(vw); }
                    pe = ve; pw = vw;
                }
                SeamsWandering++;
            }
        }

        /// <summary>The seam triangles into a mesh, both faces (the strips wind either way).</summary>
        private static void FillSeam(Mesh mesh, List<Vector3> verts, List<int> idx)
        {
            var both = new int[idx.Count * 2];
            for (int k = 0; k < idx.Count; k += 3)
            {
                both[k * 2] = idx[k]; both[k * 2 + 1] = idx[k + 1]; both[k * 2 + 2] = idx[k + 2];
                both[k * 2 + 3] = idx[k]; both[k * 2 + 4] = idx[k + 2]; both[k * 2 + 5] = idx[k + 1];
            }
            var v = verts.ToArray();
            var uv = new Vector2[v.Length];
            var colors = new Color[v.Length];
            for (int k = 0; k < v.Length; k++) { uv[k] = new Vector2(0.5f, 0.5f); colors[k] = Color.white; }
            mesh.Clear();
            mesh.vertices = v; mesh.uv = uv; mesh.colors = colors;
            try { mesh.SetIndices(both, MeshTopology.Triangles, 0); }
            catch (NotSupportedException) { mesh.SetTriangles(both, 0); }
            try { mesh.RecalculateBounds(); } catch { }
        }
    }
}
