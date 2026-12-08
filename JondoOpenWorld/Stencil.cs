using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Every map's ground clipped to its own rectangle, to the pixel. A map's ground runs past its edge (a margin the
    /// client never shows) and the next map's does too. Hidden or kept piece by piece, those margins left a row of
    /// tile points along each edge, with bare earth or a dark outline between them (Amakna, the Astrub fields), and
    /// the map drawn last laid its margin over the next map (a sheet of water, a black base, a floor over lava).
    /// The game's shader has a stencil test: an invisible quad per map writes the map's number over its rectangle
    /// (and over the squares around it where no map is drawn, where its margin still shows) before any ground is
    /// drawn, and each map's ground materials draw only where the number is theirs. A material two maps share, or
    /// that decor draws with too, is left unclipped. Backdrops that differ from map to map fade into each other
    /// outside the clip (Backdrop.cs).
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _stencilClip = true;
        internal static float _stencilOverlayAlpha = 0.5f;
        private sealed class StencilWriter { public GameObject Go, CornerGo; public Mesh Mesh, CornerMesh; public Material Mat; public int Ref; public long Shape; }
        private const float StencilMargin = 1300f;     // past the drawn maps: as far as any backdrop reaches
        private static readonly Dictionary<long, StencilWriter> StencilWriters = new Dictionary<long, StencilWriter>();
        private static readonly Dictionary<long, int> StencilRefOf = new Dictionary<long, int>();
        // The ground materials given a stencil test, with what they had before.
        private static readonly Dictionary<IntPtr, (Material m, float refValue, float comp)> StencilTouched = new Dictionary<IntPtr, (Material, float, float)>();
        private static GameObject _stencilRoot;
        public static int StencilShared, StencilMaterials;
        private static string _stencilNote = "";
        private const int CompAlways = 8, CompEqual = 3, OpReplace = 2;

        private static int StencilRef(long mapId)
        {
            if (StencilRefOf.TryGetValue(mapId, out int r)) return r;
            var used = new HashSet<int>(StencilRefOf.Values);
            for (int k = 1; k < 255; k++)
                if (!used.Contains(k)) { StencilRefOf[mapId] = k; return k; }
            StencilRefOf.Clear();
            return StencilRefOf[mapId] = 1;
        }

        private static void StencilSync(List<(MapRenderer r, Vector3 origin, bool centre)> maps, List<Box> rects, List<LayerPieces> layers)
        {
            if (!_stencilClip) { if (StencilWriters.Count > 0 || StencilTouched.Count > 0) StencilOff(); return; }
            try
            {
                var ids = maps.Select(m => m.r.dfkf).ToList();
                foreach (var gone in StencilRefOf.Keys.Where(id => !ids.Contains(id)).ToList()) StencilRefOf.Remove(gone);
                // The ground's materials first: the quads go just before the earliest of their queues. A material
                // that two maps share, or that anything but the ground draws with too (standing decor, the copies of
                // tall pieces), is left unclipped: it would vanish from one map, or cut trees at the map's edge.
                var given = new Dictionary<IntPtr, (Material m, int refId)>();
                int firstQueue = int.MaxValue;
                Shader shader = null; int layer = 0;
                var unclipped = new HashSet<IntPtr>();
                foreach (var l in layers)
                {
                    var rend = l.Mf.GetComponent<MeshRenderer>();
                    if (rend == null) continue;
                    if (!l.Background) { foreach (var m in WholeMaterials(rend)) if (m != null) unclipped.Add(m.Pointer); continue; }
                    int refId = StencilRef(ids[l.Map]);
                    layer = l.Mf.gameObject.layer;
                    foreach (var m in WholeMaterials(rend))
                    {
                        if (m == null) continue;
                        if (given.TryGetValue(m.Pointer, out var had)) { if (had.refId != refId) unclipped.Add(m.Pointer); continue; }
                        given[m.Pointer] = (m, refId);
                    }
                }
                foreach (var c in Crops) if (Alive(c.Rend)) { var m = c.Rend.sharedMaterial; if (m != null) unclipped.Add(m.Pointer); }
                StencilShared = 0;
                foreach (var (ptr, (m, refId)) in given)
                {
                    if (!m.HasProperty("_StencilRef")) continue;
                    if (!StencilTouched.ContainsKey(ptr)) StencilTouched[ptr] = (m, m.GetFloat("_StencilRef"), m.GetFloat("_StencilComp"));
                    if (unclipped.Contains(ptr))
                    {
                        StencilShared++;
                        var was = StencilTouched[ptr];
                        m.SetFloat("_StencilRef", was.refValue);
                        m.SetFloat("_StencilComp", was.comp);
                        continue;
                    }
                    m.SetFloat("_StencilRef", refId);
                    m.SetFloat("_StencilComp", CompEqual);
                    shader ??= m.shader;
                    firstQueue = Math.Min(firstQueue, m.renderQueue);
                }
                StencilMaterials = given.Count;
                if (shader == null) return;
                if (_stencilRoot == null) _stencilRoot = new GameObject("OpenWorld Stencil");
                for (int i = 0; i < maps.Count; i++)
                {
                    long id = ids[i];
                    int refId = StencilRef(id);
                    if (!StencilWriters.TryGetValue(id, out var w) || !Alive(w.Go) || !Alive(w.CornerGo))
                    {
                        if (w != null) DropWriter(w);
                        w = new StencilWriter { Mat = new Material(shader) { name = "OpenWorld stencil" } };
                        w.Mat.mainTexture = Texture2D.whiteTexture;
                        w.Mat.SetFloat("_ColorMask", 0);
                        w.Mat.SetFloat("_StencilComp", CompAlways);
                        w.Mat.SetFloat("_StencilOp", OpReplace);
                        // The corners first: where a corner and a side claim the same undrawn square, the side wins.
                        (w.Go, w.Mesh) = WriterPart("OpenWorld stencil " + id, layer, short.MinValue + 1, w.Mat);
                        (w.CornerGo, w.CornerMesh) = WriterPart("OpenWorld stencil corners " + id, layer, short.MinValue, w.Mat);
                        w.Ref = -1;
                        StencilWriters[id] = w;
                    }
                    if (w.Ref != refId) { w.Mat.SetFloat("_StencilRef", refId); w.Ref = refId; }
                    if (firstQueue != int.MaxValue) w.Mat.renderQueue = Math.Max(0, firstQueue - 1);
                    // The map's own rectangle, and the strips past it where no map is drawn: there its margin (its own
                    // picture of the next map) still shows, as it did before the clip.
                    var r0 = rects[i];
                    var sides = new List<Box> { r0 };
                    var corners = new List<Box>();
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            var inner = new Box(r0.xMin + dx * MapW + 1f, r0.yMin + dy * MapH + 1f, r0.xMax + dx * MapW - 1f, r0.yMax + dy * MapH - 1f);
                            if (rects.Any(o => o.Overlaps(inner))) continue;
                            float x0 = dx < 0 ? r0.xMin - StencilMargin : dx > 0 ? r0.xMax : r0.xMin;
                            float x1 = dx < 0 ? r0.xMin : dx > 0 ? r0.xMax + StencilMargin : r0.xMax;
                            float y0 = dy < 0 ? r0.yMin - StencilMargin : dy > 0 ? r0.yMax : r0.yMin;
                            float y1 = dy < 0 ? r0.yMin : dy > 0 ? r0.yMax + StencilMargin : r0.yMax;
                            (dx != 0 && dy != 0 ? corners : sides).Add(new Box(x0, y0, x1, y1));
                        }
                    long shape = 17;
                    foreach (var q in sides.Concat(corners)) shape = unchecked(shape * 31 + (long)q.xMin * 7 + (long)q.yMin * 13 + (long)q.xMax * 17 + (long)q.yMax * 19);
                    if (w.Shape != shape)
                    {
                        w.Shape = shape;
                        FillQuads(w.Mesh, sides, maps[i].origin.z);
                        FillQuads(w.CornerMesh, corners, maps[i].origin.z);
                    }
                }
                foreach (var gone in StencilWriters.Keys.Where(id => !ids.Contains(id)).ToList())
                {
                    DropWriter(StencilWriters[gone]);
                    StencilWriters.Remove(gone);
                }
                _stencilNote = $"{StencilWriters.Count} quads at queue {(firstQueue == int.MaxValue ? -1 : firstQueue - 1)}, {StencilMaterials} ground materials, {StencilShared} left unclipped (shared)";
            }
            catch (Exception ex) { _stencilNote = "failed: " + ex.Message; }
        }

        private static (GameObject, Mesh) WriterPart(string name, int layer, int order, Material mat)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(_stencilRoot.transform, false);
            var mesh = new Mesh { name = "OpenWorld stencil" };
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.sortingOrder = order;
            mr.sharedMaterial = mat;
            return (go, mesh);
        }

        private static void FillQuads(Mesh mesh, List<Box> quads, float z)
        {
            var verts = new Vector3[quads.Count * 4];
            var uv = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var idx = new int[quads.Count * 6];
            int[] t = { 0, 1, 2, 0, 2, 3 };
            for (int k = 0; k < quads.Count; k++)
            {
                var q = quads[k];
                verts[k * 4] = new Vector3(q.xMin, q.yMin, z); verts[k * 4 + 1] = new Vector3(q.xMax, q.yMin, z);
                verts[k * 4 + 2] = new Vector3(q.xMax, q.yMax, z); verts[k * 4 + 3] = new Vector3(q.xMin, q.yMax, z);
                uv[k * 4] = new Vector2(0, 0); uv[k * 4 + 1] = new Vector2(1, 0); uv[k * 4 + 2] = new Vector2(1, 1); uv[k * 4 + 3] = new Vector2(0, 1);
                for (int v = 0; v < 4; v++) colors[k * 4 + v] = Color.white;
                for (int v = 0; v < 6; v++) idx[k * 6 + v] = k * 4 + t[v];
            }
            mesh.Clear();
            mesh.vertices = verts; mesh.uv = uv; mesh.colors = colors;
            try { mesh.SetIndices(idx, MeshTopology.Triangles, 0); }
            catch (NotSupportedException) { mesh.SetTriangles(idx, 0); }
            try { mesh.RecalculateBounds(); } catch { }
        }

        private static void DropWriter(StencilWriter w)
        {
            foreach (var o in new UnityEngine.Object[] { w.Go, w.CornerGo, w.Mesh, w.CornerMesh, w.Mat })
                if (Alive(o)) UnityEngine.Object.Destroy(o);
        }

        private static void StencilOff()
        {
            foreach (var (_, t) in StencilTouched)
                if (Alive(t.m)) { t.m.SetFloat("_StencilRef", t.refValue); t.m.SetFloat("_StencilComp", t.comp); }
            StencilTouched.Clear();
            foreach (var w in StencilWriters.Values) DropWriter(w);
            StencilWriters.Clear();
            StencilRefOf.Clear();
            _stencilNote = "off";
        }

        /// <summary>Console "stencil [0|1]": the ground clipped to each map's rectangle.</summary>
        internal static void StencilCommand(string[] a, System.Text.StringBuilder sb)
        {
            if (a.Length > 1) { _stencilClip = a[1] == "1"; _culledSignature = int.MinValue; if (!_stencilClip) StencilOff(); }
            if (a.Length > 2) _stencilOverlayAlpha = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
            sb.AppendLine($"stencil clip {_stencilClip}, overlays under {_stencilOverlayAlpha} hidden: {_stencilNote}");
        }
    }
}
