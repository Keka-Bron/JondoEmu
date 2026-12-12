using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// A translucent patch painted over a map's ground (a pool of light, a shade) often runs past the map's edge. The
    /// clip (Stencil.cs) cut it there in a straight line, and the next map, painted without it, showed a pale or dark
    /// rectangle ending at the edge (between two houses of Astrub). Such a patch is drawn by a copy outside the clip
    /// that fades out over a band before each edge it shares with another drawn map, and stops at that edge: the
    /// patch thins into the next map's ground instead of ending in a line. Edges facing no drawn map keep the margin.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _featherOverlays = true;
        internal static float _overlayBand = 140f;          // the fade, inside the map, before a shared edge
        // A light or a shade is a soft patch, half solid or less on average and a few cells wide; the tiles and the
        // sprites of the ground (a house's sketch on the map above, ~0.9 solid) stay cut by the clip: faded, they
        // showed as ghosts of the houses. Hundreds of copies also cost a draw each.
        internal static float _overlayFeatherMax = 0.8f;
        internal static float _overlayFeatherSize = 250f;
        // A standing piece less solid than this is light, not a building (Astrub's sun band 0.27; houses 0.7-0.99).
        internal static float _tallLightAlpha = 0.5f;
        private sealed class OverlayCopy
        {
            public GameObject Go; public MeshRenderer Rend; public Mesh Mesh;
            public MeshRenderer Layer; public GameObject LayerGo;
            public IntPtr MeshPtr; public int Piece; public long Shape; public int Stamp;
            public int Sub = -1; public Material Mat;   // a standing piece's copy draws with its slot's material
            public Mesh LayerMesh; public int IndexAt;  // where the piece starts in the layer's index buffer
            public int MatVersion = -1;
            public int Order = int.MinValue;            // the sorting order last given to the copy
        }
        private static readonly List<OverlayCopy> OverlayCopies = new List<OverlayCopy>();
        private static readonly Dictionary<IntPtr, Material> FadeMaterial = new Dictionary<IntPtr, Material>();
        internal static bool _fadeUnder = true;    // console "fadeunder 0|1": the ground fade's copies over the whole ground, as before
        // A ground fade's copy (ids -1000 and -2000 less the slot, FadeGroundLayer).
        private static bool IsFadeUnder(bool background, int piece) => _fadeUnder && background && piece <= -1000;
        private static readonly HashSet<int> FadeSubs = new HashSet<int>();
        private static readonly List<OverlayCopy> FadeKept = new List<OverlayCopy>();
        internal static bool _fadeKeep = true;     // console "fadekeep 0": the ground fade's copies made again at each cull
        public static int FadeKeptN;
        private static GameObject _overlayRoot;
        public static int OverlaysMade, OverlaysFeathered, OverlaysKept;

        // A copy's key holds where its map's rectangle lies in the layer's space. A neighbour's decor is baked (its
        // vertices moved by its map's offset, see Bake), so that place moved with every step although nothing
        // changed: each feathered piece and ground fade was clipped and written again in the cull after a step
        // (6 ms of it), while ShiftOverlays had already moved the copy with its layer. Measured from the offset the
        // vertices were moved by, the key holds while the copy does. Quarter units: the rectangle's lower edge
        // lies on a half unit, where a plain rounding flipped with the float noise.
        private static Vector3 BakedOffset(Mesh mesh) => mesh != null && Baked.TryGetValue(mesh.Pointer, out var b) ? b.off : default(Vector3);
        private static long Quarter(float v) => (long)Math.Round(v * 4f);

        private struct OvVertex { public Vector3 P; public Vector2 Uv; public Color C; }

        private static OvVertex Lerp(OvVertex a, OvVertex b, float t) =>
            new OvVertex { P = Vector3.Lerp(a.P, b.P, t), Uv = Vector2.Lerp(a.Uv, b.Uv, t), C = Color.Lerp(a.C, b.C, t) };

        private static float Axis(Vector3 p, int axis) => axis == 0 ? p.x : p.y;

        /// <summary>Splits a convex polygon by the line axis = value into the part below and the part above it.</summary>
        private static void SplitPoly(List<OvVertex> poly, int axis, float value, List<OvVertex> below, List<OvVertex> above)
        {
            below.Clear(); above.Clear();
            for (int k = 0; k < poly.Count; k++)
            {
                var a = poly[k]; var b = poly[(k + 1) % poly.Count];
                float da = Axis(a.P, axis) - value, db = Axis(b.P, axis) - value;
                if (da <= 0) below.Add(a);
                if (da >= 0) above.Add(a);
                if ((da < 0 && db > 0) || (da > 0 && db < 0))
                {
                    var m = Lerp(a, b, da / (da - db));
                    below.Add(m); above.Add(m);
                }
            }
        }

        private static bool StampOverlays(IntPtr meshPtr)
        {
            bool any = false;
            foreach (var o in OverlayCopies) if (o.MeshPtr == meshPtr) { o.Stamp = _cullStamp; any = true; }
            return any;
        }

        /// <summary>Draws a translucent ground piece by a copy that fades out before the edges it shares with drawn
        /// maps. False when there is no such edge or the copy cannot be made (the piece stays as it was).</summary>
        private static bool FeatherOverlay(LayerPieces l, int piece, int i, List<Box> rects, Vector3[] verts, Vector2[] uvs, Color[] cols)
        {
            try
            {
                var p = l.P;
                var layer = StencilRend(l.Mf);
                if (layer == null || verts == null || uvs == null || !p.First.TryGetValue(piece, out int start) || !l.Groups.TryGetValue(piece, out var b)) return false;
                var own = rects[i];
                // The sides of the map that another drawn map lies against, where the piece runs.
                bool Drawn(float x, float y) { for (int j = 0; j < rects.Count; j++) if (j != i && rects[j].Contains(x, y)) return true; return _phantom && _phantomRect.Contains(x, y); }
                float midY = (Math.Max(b.y0, own.yMin) + Math.Min(b.y1, own.yMax)) / 2, midX = (Math.Max(b.x0, own.xMin) + Math.Min(b.x1, own.xMax)) / 2;
                float band = _overlayBand;
                bool left = b.x0 < own.xMin + band && Drawn(own.xMin - 10f, midY);
                bool right = b.x1 > own.xMax - band && Drawn(own.xMax + 10f, midY);
                bool low = b.y0 < own.yMin + band && Drawn(midX, own.yMin - 10f);
                bool high = b.y1 > own.yMax - band && Drawn(midX, own.yMax + 10f);
                if (!left && !right && !low && !high) return false;

                // The rectangle in the layer's own space (the copy stands where the layer does).
                var t = l.Mf.transform;
                var lo = t.InverseTransformPoint(new Vector3(own.xMin, own.yMin, t.position.z));
                var hi = t.InverseTransformPoint(new Vector3(own.xMax, own.yMax, t.position.z));
                float x0 = lo.x, y0 = lo.y, x1 = hi.x, y1 = hi.y;
                var bo = BakedOffset(l.Mesh);
                long shape = unchecked(((((long)Quarter(x0 - bo.x) * 31 + Quarter(y0 - bo.y)) * 31 + (left ? 1 : 0) + (right ? 2 : 0) + (low ? 4 : 0) + (high ? 8 : 0)) * 31 + (long)band) * 31 + piece);
                // A loop, not a lambda: one over l and piece put the parameters on the heap at every call, and the
                // call is made for every faint piece at every cull (most of them kept as they were).
                OverlayCopy copy = null;
                IntPtr meshPtr = l.Mesh.Pointer;
                foreach (var o in OverlayCopies) if (o.MeshPtr == meshPtr && o.Piece == piece) { copy = o; break; }
                if (copy != null && copy.Shape == shape && Alive(copy.Go)) { copy.Stamp = _cullStamp; OverlaysKept++; return true; }

                // The cut lines: each shared edge, and the inner side of its band.
                var lines = new List<(int axis, float at)>();
                if (left) { lines.Add((0, x0)); lines.Add((0, x0 + band)); }
                if (right) { lines.Add((0, x1)); lines.Add((0, x1 - band)); }
                if (low) { lines.Add((1, y0)); lines.Add((1, y0 + band)); }
                if (high) { lines.Add((1, y1)); lines.Add((1, y1 - band)); }
                float Fade(Vector3 q)
                {
                    float f = 1f;
                    if (left) f = Math.Min(f, (q.x - x0) / band);
                    if (right) f = Math.Min(f, (x1 - q.x) / band);
                    if (low) f = Math.Min(f, (q.y - y0) / band);
                    if (high) f = Math.Min(f, (y1 - q.y) / band);
                    return Mathf.Clamp01(f);
                }
                bool Beyond(List<OvVertex> poly)
                {
                    float cx = 0, cy = 0;
                    foreach (var v in poly) { cx += v.P.x; cy += v.P.y; }
                    cx /= poly.Count; cy /= poly.Count;
                    return (left && cx < x0) || (right && cx > x1) || (low && cy < y0) || (high && cy > y1);
                }

                var P = new List<Vector3>(); var U = new List<Vector2>(); var C = new List<Color>(); var I = new List<int>();
                var work = new List<List<OvVertex>>(); var next = new List<List<OvVertex>>();
                var below = new List<OvVertex>(8); var above = new List<OvVertex>(8);
                for (int k = start; k + 2 < p.Tris.Length && p.Comp[p.Tris[k]] == piece; k += 3)
                {
                    ReturnPolys(work);
                    var tri = RentPoly();
                    for (int n = 0; n < 3; n++)
                    {
                        int v = p.Tris[k + n];
                        tri.Add(new OvVertex { P = verts[v], Uv = uvs[v], C = cols != null && v < cols.Length ? cols[v] : Color.white });
                    }
                    work.Add(tri);
                    foreach (var (axis, at) in lines)
                    {
                        next.Clear();
                        foreach (var poly in work)
                        {
                            SplitPoly(poly, axis, at, below, above);
                            if (below.Count >= 3) { var q = RentPoly(); q.AddRange(below); next.Add(q); }
                            if (above.Count >= 3) { var q = RentPoly(); q.AddRange(above); next.Add(q); }
                        }
                        ReturnPolys(work);
                        (work, next) = (next, work);
                    }
                    foreach (var poly in work)
                    {
                        if (Beyond(poly)) continue;
                        int first = P.Count;
                        foreach (var v in poly) { var c = v.C; c.a *= Fade(v.P); P.Add(v.P); U.Add(v.Uv); C.Add(c); }
                        for (int m = 1; m + 1 < poly.Count; m++) { I.Add(first); I.Add(first + m); I.Add(first + m + 1); }
                    }
                }
                ReturnPolys(work);
                if (I.Count == 0) return false;
                if (!PutOverlayCopy(l, start, piece, shape, layer, t, copy, P, U, C, I)) return false;
                OverlaysFeathered++;
                return true;
            }
            catch (Exception ex) { _overlayNote = "failed: " + ex.Message; return false; }
        }

        /// <summary>A copy of part of a layer's piece, made or drawn anew (shared by the feathered overlays and the
        /// ground fades).</summary>
        private static bool PutOverlayCopy(LayerPieces l, int start, int piece, long shape, MeshRenderer layer, Transform t, OverlayCopy copy,
                                           List<Vector3> P, List<Vector2> U, List<Color> C, List<int> I)
        {
                var p = l.P;
                int sub = 0;
                while (sub + 1 < p.IndexStart.Length && p.SubStart[sub + 1] <= start) sub++;
                var mats = WholeMaterials(layer);
                var mat = sub < mats.Length ? mats[sub] : null;
                if (mat == null) return false;
                // A standing piece (light over the decor) keeps its place among the pieces and actors of its map: the
                // copy draws with the slot's own material, followed every frame (OverlayTick) as the client hands
                // the materials round. A ground piece needs a copy of its material free of the clip.
                Material free = mat;
                if (l.Background && (!FreeMaterial.TryGetValue(mat.Pointer, out free) || !Alive(free)))
                {
                    free = new Material(mat) { name = "OpenWorld backdrop" };
                    if (StencilTouched.TryGetValue(mat.Pointer, out var was)) RestoreStencil(was, free);
                    else if (free.HasProperty("_StencilComp")) free.SetFloat("_StencilComp", 8f);
                    FreeMaterial[mat.Pointer] = free;
                }
                // The ground fade's copy sorts with the ground, one queue after its own slot: over the ground of the map
                // beside (its tiles' queue) and under what that map lays on its ground in later queues - the flat walls
                // and roofs of its houses. Sorted over the whole ground, a light of the map to the west lay over a house
                // of Madrestam as a green veil with a straight edge.
                bool fadeUnder = IsFadeUnder(l.Background, piece);
                if (fadeUnder)
                {
                    if (!FadeMaterial.TryGetValue(mat.Pointer, out var fm) || !Alive(fm))
                    {
                        fm = new Material(free) { name = "OpenWorld ground fade" };
                        FadeMaterial[mat.Pointer] = fm;
                    }
                    if (fm.renderQueue != mat.renderQueue + 1) fm.renderQueue = mat.renderQueue + 1;
                    free = fm;
                }

                if (copy == null || !Alive(copy.Go))
                {
                    if (copy != null) OverlayCopies.Remove(copy);
                    if (_overlayRoot == null) _overlayRoot = new GameObject("OpenWorld Overlays");
                    var go = new GameObject("OpenWorld overlay") { layer = l.Mf.gameObject.layer };
                    go.transform.SetParent(_overlayRoot.transform, false);
                    var mesh = new Mesh { name = "OpenWorld overlay" };
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var rend = go.AddComponent<MeshRenderer>();
                    rend.shadowCastingMode = ShadowCastingMode.Off;
                    rend.receiveShadows = false;
                    copy = new OverlayCopy { Go = go, Rend = rend, Mesh = mesh, MeshPtr = l.Mesh.Pointer, Piece = piece };
                    OverlayCopies.Add(copy);
                    OverlaysMade++;
                }
                copy.Layer = layer; copy.LayerGo = layer.gameObject; copy.Shape = shape; copy.Stamp = _cullStamp;
                copy.Sub = l.Background ? -1 : sub; copy.Mat = free; copy.LayerMesh = l.Mesh; copy.IndexAt = p.IndexStart != null && sub < p.IndexStart.Length ? p.IndexStart[sub] + start - p.SubStart[sub] : start;
                copy.Go.transform.position = t.position; copy.Go.transform.rotation = t.rotation; copy.Go.transform.localScale = t.lossyScale;
                copy.Rend.sharedMaterial = free;
                copy.Rend.sortingLayerID = layer.sortingLayerID;
                // Over every map's ground (order -1000), under the decor.
                copy.Order = layer.sortingOrder + (l.Background && !fadeUnder ? 1 : 0);   // a standing one sorts with its layer by queue
                copy.Rend.sortingOrder = copy.Order;
                copy.Mesh.Clear();
                copy.Mesh.vertices = P.ToArray(); copy.Mesh.uv = U.ToArray(); copy.Mesh.colors = C.ToArray();
                var idx = I.ToArray();
                try { copy.Mesh.SetIndices(idx, MeshTopology.Triangles, 0); }
                catch (NotSupportedException) { copy.Mesh.SetTriangles(idx, 0); }
                try { copy.Mesh.RecalculateBounds(); } catch { }
                return true;
        }
        private static string _overlayNote = "-";

        /// <summary>
        /// Two maps painted apart (the Dark Treechnid forest: one map's ground in shade, the next one lit by the glows
        /// under its trees) met at the clip in a straight line, and the current map stood as a dark rectangle among
        /// its neighbours. A map's ground runs a little past each edge: where the map drawn before it lies there, that
        /// margin is drawn by a copy over the other map's ground, whole at the edge and thinning out over a band, so
        /// one picture turns into the other instead of ending in a line. Of two neighbours only the one drawn later
        /// does it (drawn both ways, each would be whole on the wrong side of the edge).
        /// </summary>
        internal static bool _groundFade = true;
        internal static float _groundFadeBand = 200f;
        internal static float _groundFadeSolid = 0.9f;
        /// <summary>
        /// Opaque ground run one way over the map drawn before it (off by default). In Madrestam it smeared the grass
        /// of the map to the west over the paving of the one beside it, a pale green veil with a straight top where
        /// the strip ended, where both maps met cleanly without it. The faint lights (the glow that made the step in
        /// the Treechnid forest) still fade both ways.
        /// </summary>
        internal static bool _groundFadeOpaque = false;
        /// <summary>A piece wider or taller than this share of its map is not faded past it (0: no limit). It was 0.6 while
        /// the copies sorted over the whole ground: a whole-map light of the map west of Madrestam lay over a house
        /// there. Sorted with the ground now (IsFadeUnder), such a light fades past its edge as it should: without it,
        /// the glow of the Treechnid forest ended in a hard vertical line (luminance 36 -> 90 in a pixel).</summary>
        internal static float WholeMapPiece = 0f;
        public static int GroundFades;

        public static string GroundFadeNote = "-";
        private static readonly Dictionary<string, string> GroundFadeNotes = new Dictionary<string, string>();
        // Filled once the console has asked for them (OverlayStats).
        private static bool _fadeNotes;
        private static readonly List<float>[] FadeReach = { new List<float>(), new List<float>(), new List<float>(), new List<float>() };
        private static readonly List<int> FadeTaken = new List<int>();
        // The polygons a triangle is cut into: one list for each piece of each cut of each triangle was the most of
        // the mod's garbage while walking (every fading layer is cut again when a map arrives). Lent and given back.
        private static readonly Stack<List<OvVertex>> PolyPool = new Stack<List<OvVertex>>();
        private static List<OvVertex> RentPoly() => PolyPool.Count > 0 ? PolyPool.Pop() : new List<OvVertex>(8);
        private static void ReturnPolys(List<List<OvVertex>> polys)
        {
            foreach (var q in polys) { q.Clear(); if (PolyPool.Count < 4096) PolyPool.Push(q); }
            polys.Clear();
        }

        /// <summary>The value below which the given share of the values lie.</summary>
        private static float Share(List<float> v, float share)
        {
            if (v.Count == 0) return 0f;
            v.Sort();
            return v[Math.Min(v.Count - 1, (int)(share * v.Count))];
        }

        /// <summary>
        /// The ground's margin past each side where the map drawn before this one lies, drawn by one copy per
        /// texture of the layer (the ground is hundreds of small tiles: a copy each cost a draw each). The fade ends
        /// where most tiles still reach, so it is not cut by the tiles' own zigzag. Returns the tiles taken.
        /// With "only" and "bothWays": the faint lights kept under the clip (a glow of the Dark Treechnid forest, 6%
        /// solid but bright) run past every side where another map is drawn, so the glow does not end in a line.
        /// </summary>
        private static int FadeGroundLayer(LayerPieces l, int i, List<(MapRenderer r, Vector3 origin, bool centre)> maps, List<Box> rects,
                                           HashSet<int> hide, BoxIndex sharedGround,
                                           Vector3[] verts, Vector2[] uvs, Color[] cols, HashSet<int> only = null, bool bothWays = false)
        {
            try
            {
                var p = l.P;
                var layer = StencilRend(l.Mf);
                if (layer == null || verts == null || uvs == null || (only != null && only.Count == 0)) return 0;
                var own = rects[i];
                bool Under(float x, float y)
                {
                    for (int j = 0; j < rects.Count; j++)
                        if (j != i && rects[j].Contains(x, y)) return bothWays || DrawnBefore(maps[j].origin, maps[i].origin);
                    return false;
                }
                float midX = (own.xMin + own.xMax) / 2, midY = (own.yMin + own.yMax) / 2;
                bool left = Under(own.xMin - 10f, midY), right = Under(own.xMax + 10f, midY);
                bool low = Under(midX, own.yMin - 10f), high = Under(midX, own.yMax + 10f);
                // The notes are for the console: made at every cull for every layer they were the most of the
                // mod's garbage while walking (and the layer's name a new string in the game's heap each time).
                string who = _fadeNotes ? $"{maps[i].r.dfkf} {l.Mf.gameObject.name}{(bothWays ? " lights" : "")}" : null;
                if (who != null && GroundFadeNotes.Count > 64) GroundFadeNotes.Clear();
                if (who != null) GroundFadeNotes[who] = $"sides {(left ? "L" : "")}{(right ? "R" : "")}{(low ? "D" : "")}{(high ? "U" : "")}: nothing past them";
                if (!left && !right && !low && !high) { if (who != null) GroundFadeNotes[who] = "no map drawn before it beside it"; return 0; }
                int hidden = 0, sharedN = 0, wholeN = 0;

                // The tiles that run past a fading side, and how far each does.
                const float past = 4f;
                var reach = FadeReach;
                foreach (var e in reach) e.Clear();
                var taken = FadeTaken;
                taken.Clear();
                long sum = 17;
                foreach (var (c, b) in l.Groups)
                {
                    if (!p.First.ContainsKey(c) || (only != null && !only.Contains(c))) continue;
                    if (hide.Contains(c)) { hidden++; continue; }
                    bool rows = b.y1 > own.yMin && b.y0 < own.yMax, colsIn = b.x1 > own.xMin && b.x0 < own.xMax, any = false;
                    if (left && rows && b.x0 < own.xMin - past) { reach[0].Add(own.xMin - b.x0); any = true; }
                    if (right && rows && b.x1 > own.xMax + past) { reach[1].Add(b.x1 - own.xMax); any = true; }
                    if (low && colsIn && b.y0 < own.yMin - past) { reach[2].Add(own.yMin - b.y0); any = true; }
                    if (high && colsIn && b.y1 > own.yMax + past) { reach[3].Add(b.y1 - own.yMax); any = true; }
                    if (!any) continue;
                    // A piece over most of its map (its tint, a whole-map light) is no glow at an edge: run past the side
                    // it laid a rectangle of its colour over the map beside, with straight edges (Madrestam, 68551172).
                    if (WholeMapPiece > 0f && (b.x1 - b.x0 > WholeMapPiece * (own.xMax - own.xMin) || b.y1 - b.y0 > WholeMapPiece * (own.yMax - own.yMin))) { wholeN++; continue; }
                    if (sharedGround.AnyOther(i, b, rects)) { sharedN++; continue; }
                    taken.Add(c); sum = unchecked(sum * 31 + c);
                }
                if (who != null) GroundFadeNotes[who] = $"sides {(left ? "L" : "")}{(right ? "R" : "")}{(low ? "D" : "")}{(high ? "U" : "")}: {taken.Count} tiles past them, {sharedN} shared, {wholeN} over most of the map, {hidden} hidden in the layer";
                if (taken.Count == 0) return 0;
                // A side whose tiles barely pass it (a sliver) has nothing to fade.
                // A light thins out in its own picture: it fades over the whole band, or as far as it reaches.
                float W(List<float> e) { float w = Math.Min(_groundFadeBand, Share(e, bothWays ? 1f : 0.3f)); return w >= 12f ? w : 0f; }
                float wl = left ? W(reach[0]) : 0f, wr = right ? W(reach[1]) : 0f, wlo = low ? W(reach[2]) : 0f, whi = high ? W(reach[3]) : 0f;
                if (wl <= 0f && wr <= 0f && wlo <= 0f && whi <= 0f) return 0;

                var t = l.Mf.transform;
                var lo = t.InverseTransformPoint(new Vector3(own.xMin, own.yMin, t.position.z));
                var hi = t.InverseTransformPoint(new Vector3(own.xMax, own.yMax, t.position.z));
                float x0 = lo.x, y0 = lo.y, x1 = hi.x, y1 = hi.y;
                long shape = 17;
                void Mix(float f) => shape = unchecked(shape * 31 + (long)Math.Round(f));
                void MixAt(float f, float off) => shape = unchecked(shape * 31 + Quarter(f - off));
                var bo = BakedOffset(l.Mesh);
                MixAt(x0, bo.x); MixAt(y0, bo.y); MixAt(x1, bo.x); MixAt(y1, bo.y); Mix(wl); Mix(wr); Mix(wlo); Mix(whi); Mix(taken.Count);
                shape = unchecked(shape * 31 + sum);

                // The same pieces, band and place as when the copies were made: they stand, and the clipping below is
                // not done again (it made lists for every triangle of every fading layer at each cull: the most of
                // the mod's garbage left while walking).
                if (_fadeKeep)
                {
                    FadeSubs.Clear();
                    foreach (int piece in taken)
                    {
                        int start = p.First[piece];
                        int sub = 0;
                        while (sub + 1 < p.IndexStart.Length && p.SubStart[sub + 1] <= start) sub++;
                        FadeSubs.Add(sub);
                    }
                    IntPtr meshPtr = l.Mesh.Pointer;
                    bool allKept = FadeSubs.Count > 0;
                    FadeKept.Clear();
                    foreach (int sub in FadeSubs)
                    {
                        int id = (bothWays ? -2000 : -1000) - sub;
                        OverlayCopy copy = null;
                        foreach (var o in OverlayCopies) if (o.MeshPtr == meshPtr && o.Piece == id) { copy = o; break; }
                        if (copy == null || copy.Shape != shape || !Alive(copy.Go)) { allKept = false; break; }
                        FadeKept.Add(copy);
                    }
                    if (allKept)
                    {
                        foreach (var copy in FadeKept) copy.Stamp = _cullStamp;
                        FadeKeptN++;
                        if (who != null) GroundFadeNotes[who] += $", {FadeKept.Count} copies as they were";
                        return taken.Count;
                    }
                }

                var lines = new List<(int axis, float at)> { (0, x0), (0, x1), (1, y0), (1, y1) };
                if (wl > 0f) lines.Add((0, x0 - wl));
                if (wr > 0f) lines.Add((0, x1 + wr));
                if (wlo > 0f) lines.Add((1, y0 - wlo));
                if (whi > 0f) lines.Add((1, y1 + whi));
                int Strip(float cx, float cy)
                {
                    bool rows = cy > y0 && cy < y1, colsIn = cx > x0 && cx < x1;
                    if (wl > 0f && rows && cx < x0 && cx > x0 - wl) return 1;
                    if (wr > 0f && rows && cx > x1 && cx < x1 + wr) return 2;
                    if (wlo > 0f && colsIn && cy < y0 && cy > y0 - wlo) return 3;
                    if (whi > 0f && colsIn && cy > y1 && cy < y1 + whi) return 4;
                    return 0;
                }
                float Fade(int strip, Vector3 q)
                {
                    float d = strip == 1 ? (x0 - q.x) / wl : strip == 2 ? (q.x - x1) / wr : strip == 3 ? (y0 - q.y) / wlo : (q.y - y1) / whi;
                    float f = 1f - Mathf.Clamp01(d);
                    return f * f * (3f - 2f * f);
                }

                // One copy per slot (texture) of the layer.
                var bySub = new Dictionary<int, (int start, List<Vector3> P, List<Vector2> U, List<Color> C, List<int> I)>();
                var work = new List<List<OvVertex>>(); var next = new List<List<OvVertex>>();
                var below = new List<OvVertex>(8); var above = new List<OvVertex>(8);
                foreach (int piece in taken)
                {
                    int start = p.First[piece];
                    int sub = 0;
                    while (sub + 1 < p.IndexStart.Length && p.SubStart[sub + 1] <= start) sub++;
                    if (!bySub.TryGetValue(sub, out var acc)) bySub[sub] = acc = (start, new List<Vector3>(), new List<Vector2>(), new List<Color>(), new List<int>());
                    for (int k = start; k + 2 < p.Tris.Length && p.Comp[p.Tris[k]] == piece; k += 3)
                    {
                        ReturnPolys(work);
                        var tri = RentPoly();
                        for (int n = 0; n < 3; n++)
                        {
                            int v = p.Tris[k + n];
                            tri.Add(new OvVertex { P = verts[v], Uv = uvs[v], C = cols != null && v < cols.Length ? cols[v] : Color.white });
                        }
                        work.Add(tri);
                        foreach (var (axis, at) in lines)
                        {
                            next.Clear();
                            foreach (var poly in work)
                            {
                                SplitPoly(poly, axis, at, below, above);
                                if (below.Count >= 3) { var q = RentPoly(); q.AddRange(below); next.Add(q); }
                                if (above.Count >= 3) { var q = RentPoly(); q.AddRange(above); next.Add(q); }
                            }
                            ReturnPolys(work);
                            (work, next) = (next, work);
                        }
                        foreach (var poly in work)
                        {
                            float cx = 0, cy = 0;
                            foreach (var v in poly) { cx += v.P.x; cy += v.P.y; }
                            int strip = Strip(cx / poly.Count, cy / poly.Count);
                            if (strip == 0) continue;
                            int first = acc.P.Count;
                            foreach (var v in poly) { var c = v.C; c.a *= Fade(strip, v.P); acc.P.Add(v.P); acc.U.Add(v.Uv); acc.C.Add(c); }
                            for (int m = 1; m + 1 < poly.Count; m++) { acc.I.Add(first); acc.I.Add(first + m); acc.I.Add(first + m + 1); }
                        }
                    }
                }
                ReturnPolys(work);
                int made = 0;
                foreach (var (sub, acc) in bySub)
                {
                    if (acc.I.Count == 0) continue;
                    int id = (bothWays ? -2000 : -1000) - sub;
                    // A loop, not a lambda: one over l would put the parameters on the heap at every call.
                    OverlayCopy copy = null;
                    foreach (var o in OverlayCopies) if (o.MeshPtr == l.Mesh.Pointer && o.Piece == id) { copy = o; break; }
                    if (copy != null && copy.Shape == shape && Alive(copy.Go)) { copy.Stamp = _cullStamp; made++; OverlaysKept++; continue; }
                    if (PutOverlayCopy(l, acc.start, id, shape, layer, t, copy, acc.P, acc.U, acc.C, acc.I)) { made++; GroundFades++; }
                }
                if (who != null) GroundFadeNotes[who] += $", band left {wl:0} right {wr:0} low {wlo:0} high {whi:0}, {made} copies";
                GroundFadeNote = $"map {maps[i].r.dfkf}: {taken.Count} tiles, band left {wl:0} right {wr:0} low {wlo:0} high {whi:0}, {made} copies";
                return made > 0 ? taken.Count : 0;
            }
            catch (Exception ex) { _overlayNote = "ground fade failed: " + ex.Message; return 0; }
        }

        /// <summary>
        /// After the scenery gave the layers their depth: a copy sorts with its layer as the layer sorts now. A copy
        /// is made by the cull, before the scenery: for a map that had just become the current one the ground still
        /// had the order the game gave it, and the copy of a shade on the ground stayed above that map's decor - a
        /// green veil over a tower, with a straight edge, for as long as the player stayed on the map.
        /// </summary>
        private static void OverlayOrders()
        {
            foreach (var o in OverlayCopies)
            {
                if (!Alive(o.Go) || !Alive(o.Layer)) continue;
                int want = o.Layer.sortingOrder + (o.Sub < 0 && !IsFadeUnder(true, o.Piece) ? 1 : 0);
                if (o.Order == want) continue;
                o.Rend.sortingOrder = want; o.Order = want;
                OverlayOrdersSet++;
            }
        }
        public static int OverlayOrdersSet;

        /// <summary>After a cull: copies nobody asked for go.</summary>
        private static void OverlayCullEnd()
        {
            for (int k = OverlayCopies.Count - 1; k >= 0; k--)
            {
                var o = OverlayCopies[k];
                if (o.Stamp == _cullStamp && Alive(o.Go)) continue;
                if (Alive(o.Go)) UnityEngine.Object.Destroy(o.Go);
                if (Alive(o.Mesh)) UnityEngine.Object.Destroy(o.Mesh);
                OverlayCopies.RemoveAt(k);
            }
        }

        /// <summary>Every frame: a copy is shown while its layer is.</summary>
        private static void OverlayTick()
        {
            for (int k = OverlayCopies.Count - 1; k >= 0; k--)
            {
                var o = OverlayCopies[k];
                if (!Alive(o.Go)) { OverlayCopies.RemoveAt(k); continue; }
                if (!Alive(o.Layer)) { UnityEngine.Object.Destroy(o.Go); if (Alive(o.Mesh)) UnityEngine.Object.Destroy(o.Mesh); OverlayCopies.RemoveAt(k); continue; }
                bool on = EnabledOf(o.Layer) && ActiveInHierarchyOf(o.LayerGo);
                // The slot that holds the piece now: when its map becomes the current one, the client lays out its
                // submeshes anew, and a slot number kept from the cull drew the light with another piece's texture.
                int sub = !on || o.Sub < 0 ? o.Sub : Alive(o.LayerMesh) ? SlotHolding(o.LayerMesh, o.IndexAt, o.Sub) : -1;
                if (on && o.Sub >= 0 && sub < 0) on = false;
                if (ActiveSelfOf(o.Go) != on) o.Go.SetActive(on);
                if (!on || o.Sub < 0) continue;
                bool moved = o.Sub != sub;
                o.Sub = sub;
                if (!moved && o.Mat != null && o.MatVersion == _matVersion && !(_liveInTick && o.Layer.Pointer == LiveLayer())) continue;
                o.MatVersion = _matVersion;
                var mats = LayerMaterials(o.Layer);
                var m = o.Sub < mats.Length ? mats[o.Sub] ?? TakenMaterial(o.Layer, o.Sub) : null;
                if (m != null && (o.Mat == null || o.Mat.Pointer != m.Pointer)) { o.Rend.sharedMaterial = m; o.Mat = m; }
            }
        }

        /// <summary>The world moves by one map: the copies of a layer's pieces move with its vertices.</summary>
        private static void ShiftOverlays(Mesh mesh, Vector3 delta)
        {
            foreach (var o in OverlayCopies)
            {
                if (o.MeshPtr != mesh.Pointer || !Alive(o.Mesh)) continue;
                var v = Managed(o.Mesh.vertices);
                Add(v, delta);
                o.Mesh.vertices = v;
                try { var bd = o.Mesh.bounds; bd.center += delta; o.Mesh.bounds = bd; } catch { }
            }
        }

        private static void ClearOverlays()
        {
            foreach (var o in OverlayCopies)
            {
                if (Alive(o.Go)) UnityEngine.Object.Destroy(o.Go);
                if (Alive(o.Mesh)) UnityEngine.Object.Destroy(o.Mesh);
            }
            OverlayCopies.Clear();
        }

        internal static string OverlayStats() => (_fadeNotes = true) ?
            $"ground fade {_groundFade} band {_groundFadeBand} solid {_groundFadeSolid} opaque {_groundFadeOpaque}: {GroundFades} made, last {GroundFadeNote}; {string.Join(" | ", GroundFadeNotes.Select(kv => kv.Key + ": " + kv.Value))}; overlays feathered {_featherOverlays} band {_overlayBand} max {_overlayFeatherMax} size {_overlayFeatherSize}: copies {OverlayCopies.Count}, made {OverlaysMade}, written {OverlaysFeathered}, kept {OverlaysKept}; {_overlayNote}" : "";
    }
}
