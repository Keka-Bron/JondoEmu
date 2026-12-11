using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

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
        private static GameObject _overlayRoot;
        public static int OverlaysMade, OverlaysFeathered;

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
                var layer = l.Mf.GetComponent<MeshRenderer>();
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
                long shape = unchecked(((((long)Math.Round(x0) * 31 + (long)Math.Round(y0)) * 31 + (left ? 1 : 0) + (right ? 2 : 0) + (low ? 4 : 0) + (high ? 8 : 0)) * 31 + (long)band) * 31 + piece);
                var copy = OverlayCopies.Find(o => o.MeshPtr == l.Mesh.Pointer && o.Piece == piece);
                if (copy != null && copy.Shape == shape && Alive(copy.Go)) { copy.Stamp = _cullStamp; return true; }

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
                    work.Clear();
                    var tri = new List<OvVertex>(3);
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
                            if (below.Count >= 3) next.Add(new List<OvVertex>(below));
                            if (above.Count >= 3) next.Add(new List<OvVertex>(above));
                        }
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
                if (I.Count == 0) return false;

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
                copy.Order = layer.sortingOrder + (l.Background ? 1 : 0);                 // a standing one sorts with its layer by queue
                copy.Rend.sortingOrder = copy.Order;
                copy.Mesh.Clear();
                copy.Mesh.vertices = P.ToArray(); copy.Mesh.uv = U.ToArray(); copy.Mesh.colors = C.ToArray();
                var idx = I.ToArray();
                try { copy.Mesh.SetIndices(idx, MeshTopology.Triangles, 0); }
                catch (NotSupportedException) { copy.Mesh.SetTriangles(idx, 0); }
                try { copy.Mesh.RecalculateBounds(); } catch { }
                OverlaysFeathered++;
                return true;
            }
            catch (Exception ex) { _overlayNote = "failed: " + ex.Message; return false; }
        }
        private static string _overlayNote = "-";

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
                int want = o.Layer.sortingOrder + (o.Sub < 0 ? 1 : 0);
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

        internal static string OverlayStats() =>
            $"overlays feathered {_featherOverlays} band {_overlayBand} max {_overlayFeatherMax} size {_overlayFeatherSize}: copies {OverlayCopies.Count}, made {OverlaysMade}, written {OverlaysFeathered}; {_overlayNote}";
    }
}
