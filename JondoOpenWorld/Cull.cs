using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// No-cut overlap rules, applied per whole decor piece. Each merged layer mesh is a concatenation of sprite
    /// meshes that share no vertices, so one connected group of triangles is one piece of decor; the element
    /// order is not needed. A piece whose anchor lies outside its own map's grid, over another map that is drawn,
    /// is a margin copy that frames the screen: it is hidden whole (its vertices collapse to a point). A piece
    /// anchored inside its map stays whole even when it overhangs. Wide translucent foreground overlays (light
    /// rays) end in straight edges: they are hidden in the neighbours. Everything is restored when the panorama
    /// turns off. Rules can be tuned live: `rules &lt;lightWidth&gt; &lt;lightOnCentre 0|1&gt; &lt;southQueue&gt;`.
    /// </summary>
    public partial class OpenWorldMod
    {
        // The grid's rectangle relative to its renderer: cells 0..559 span x -623.5..623.5 and y -376.25..505.25;
        // neighbours sit 1204 x 860 apart, so each map owns a 1204 x 860 rect centred 64.5 above its origin.
        private const float GridCentreY = 64.5f;
        private static float _lightWidth = 1000f;    // a foreground piece wider than this is a light overlay
        private static float _veilWidth = 1500f;     // a standing piece wider than this is a veil over the whole map
        private static float _quadSize = 600f;       // a foreground piece that is one plain quad this long is a light layer
        private static bool _lightOnCentre = true;          // also hide the centre map's own light overlays
        private static int _southQueue = 3140;       // above the character (3126): south maps' decor in front
        private static readonly Dictionary<IntPtr, Vector3[]> Original = new Dictionary<IntPtr, Vector3[]>();
        private static readonly Dictionary<IntPtr, Mesh> Touched = new Dictionary<IntPtr, Mesh>();
        private static readonly Dictionary<IntPtr, Vector2[]> OriginalUv = new Dictionary<IntPtr, Vector2[]>();
        private static readonly Dictionary<IntPtr, int> OriginalQueue = new Dictionary<IntPtr, int>();
        private static readonly Dictionary<IntPtr, Renderer> QueueTouched = new Dictionary<IntPtr, Renderer>();
        private static int _culledSignature;
        public static string LastCull = "";

        /// <summary>
        /// What a layer mesh is made of. It does not change while the mesh lives (a mesh only ever moves as a
        /// whole), so it is read once; the cull itself is then arithmetic on boxes, cheap enough to run in the
        /// frame a map is placed or dropped.
        /// </summary>
        private sealed class MeshPieces
        {
            public int Id, VertexCount;
            public Vector3 Off;                 // the baked offset the boxes stand at
            public int[] Tris;                  // every index, submesh after submesh
            public int[] SubStart;              // where each submesh starts in Tris (and, last, where they end)
            public int[] IndexStart;            // and in the mesh's index buffer
            public int[] Comp;
            public readonly Dictionary<int, (float x0, float y0, float x1, float y1)> Boxes = new Dictionary<int, (float, float, float, float)>();
            public readonly Dictionary<int, int> Sizes = new Dictionary<int, int>();
            public readonly Dictionary<int, int> First = new Dictionary<int, int>();        // per piece, its first triangle in Tris
            public readonly Dictionary<int, float> Alpha = new Dictionary<int, float>();    // per piece, how solid (measured when asked)
            public Vector2[] Uv;                // the whole mesh's, never the collapsed ones
            public Color[] Cols;
            public bool ColsRead;
            public HashSet<int> Hidden;         // the pieces collapsed in the mesh now
        }
        private static readonly Dictionary<IntPtr, MeshPieces> PieceCache = new Dictionary<IntPtr, MeshPieces>();
        public static int PiecesRead;

        internal static readonly List<string> PieceMisses = new List<string>();
        private static MeshPieces PiecesOf(Mesh mesh)
        {
            IntPtr key = mesh.Pointer;
            int id = mesh.GetInstanceID(), count = mesh.vertexCount;
            if (PieceCache.TryGetValue(key, out var p))
            {
                if (p.Id == id && p.VertexCount == count) return p;
                Touched.Remove(key); Original.Remove(key); OriginalUv.Remove(key);     // another mesh at a used address
            }
            PieceMisses.Add($"{(PieceCache.TryGetValue(key, out var was) ? $"changed (id {was.Id}->{id}, vertices {was.VertexCount}->{count})" : "new")} {count}v");
            if (PieceMisses.Count > 12) PieceMisses.RemoveAt(0);
            p = new MeshPieces { Id = id, VertexCount = count };
            var verts = Original.TryGetValue(key, out var whole) ? whole : (Vector3[])mesh.vertices;
            p.Off = Baked.TryGetValue(key, out var baked) ? baked.off : Vector3.zero;
            int subs = mesh.subMeshCount;
            var all = new List<int>();
            p.SubStart = new int[subs + 1];
            p.IndexStart = new int[subs];
            for (int s = 0; s < subs; s++)
            {
                p.SubStart[s] = all.Count;
                p.IndexStart[s] = mesh.GetSubMesh(s).indexStart;
                all.AddRange(SubIndices(mesh, s));
            }
            p.SubStart[subs] = all.Count;
            p.Tris = all.ToArray();
            p.Comp = Components(verts.Length, p.Tris);
            for (int v = 0; v < verts.Length; v++)
            {
                var w = verts[v];
                int c = p.Comp[v];
                p.Sizes.TryGetValue(c, out int n); p.Sizes[c] = n + 1;
                p.Boxes[c] = p.Boxes.TryGetValue(c, out var b)
                    ? (Math.Min(b.x0, w.x), Math.Min(b.y0, w.y), Math.Max(b.x1, w.x), Math.Max(b.y1, w.y))
                    : (w.x, w.y, w.x, w.y);
            }
            for (int i = 0; i + 2 < p.Tris.Length; i += 3)
            {
                int c = p.Comp[p.Tris[i]];
                if (!p.First.ContainsKey(c)) p.First[c] = i;
            }
            PieceCache[key] = p;
            PiecesRead++;
            return p;
        }

        private sealed class LayerPieces
        {
            public int Map;
            public MeshFilter Mf;
            public Mesh Mesh;
            public MeshPieces P;
            public bool Sortable, Foreground;
            public Dictionary<int, (float x0, float y0, float x1, float y1)> Groups;     // the pieces' boxes in the world
            public readonly Dictionary<int, float> Cuts = new Dictionary<int, float>();     // tall pieces that end at a height
        }

        private static bool SameBox((float x0, float y0, float x1, float y1) a, (float x0, float y0, float x1, float y1) b) =>
            Math.Abs(a.x0 - b.x0) <= 8f && Math.Abs(a.x1 - b.x1) <= 8f && Math.Abs(a.y1 - b.y1) <= 8f;

        private static Rect OwnRect(Vector3 origin) =>
            new Rect(origin.x - 602f, origin.y + GridCentreY - 430f, 1204f, 860f);

        /// <summary>Re-applies the rules when the set of drawn maps changed (a neighbour was placed).</summary>
        private static void CullIfChanged(MapRenderer main)
        {
            int sig = _ringVersion * 31 + (int)(main.dfkf & 0xFFFF);
            if (sig == _culledSignature) return;
            _culledSignature = sig;
            long t0 = Clock();
            Cull(main, null);
            Spend("cull", t0);
            t0 = Clock();
            Scenery(main);
            Spend("scenery", t0);
        }

        /// <summary>The area a piece's box shares with a map's rectangle.</summary>
        private static float Shared((float x0, float y0, float x1, float y1) b, Rect r) =>
            Math.Max(0f, Math.Min(b.x1, r.xMax) - Math.Max(b.x0, r.xMin)) * Math.Max(0f, Math.Min(b.y1, r.yMax) - Math.Max(b.y0, r.yMin));

        private static int _cullStamp;

        internal static void Cull(MapRenderer main, StringBuilder sb)
        {
            _cullStamp++;
            TallNotes.Clear();
            var maps = new List<(MapRenderer r, Vector3 origin, bool centre)> { (main, main.gameObject.transform.position, true) };
            foreach (var (mapId, r) in ByMap)
                if (r != null && Placed.Contains(r.Pointer) && mapId != main.dfkf) maps.Add((r, Wanted[mapId], false));
            var rects = maps.Select(m => OwnRect(m.origin)).ToList();
            int pieces = 0, margin = 0, light = 0, meshes = 0, haze = 0, beyond = 0, cropped = 0, sketched = 0, changed = 0, made = 0;
            // First every layer's pieces, then the rules: a tall piece is measured against the map above.
            long t0 = Clock();
            var layers = new List<LayerPieces>();
            var sketches = maps.Select(_ => new List<(float x0, float y0, float x1, float y1)>()).ToList();
            for (int i = 0; i < maps.Count; i++)
            {
                var root = maps[i].r.dfkh;
                if (root == null) continue;
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null || !mesh.isReadable) continue;
                    string name = mf.gameObject.name;
                    var p = PiecesOf(mesh);
                    if (p.VertexCount == 0 || p.Tris.Length == 0) continue;
                    var l = new LayerPieces { Map = i, Mf = mf, Mesh = mesh, P = p, Sortable = name.StartsWith("Layer_"), Foreground = name.StartsWith("MergedForeground") };
                    // The boxes follow the mesh: where it was baked since they were read, and where its object stands.
                    var now = Baked.TryGetValue(mesh.Pointer, out var baked) ? baked.off : Vector3.zero;
                    var moved = now - p.Off;
                    if (moved.sqrMagnitude > 0.0001f)
                    {
                        foreach (int c in p.Boxes.Keys.ToList())
                        {
                            var b = p.Boxes[c];
                            p.Boxes[c] = (b.x0 + moved.x, b.y0 + moved.y, b.x1 + moved.x, b.y1 + moved.y);
                        }
                        p.Off = now;
                    }
                    var at = mf.transform.position;
                    if (at.sqrMagnitude < 0.0001f) l.Groups = p.Boxes;
                    else
                    {
                        l.Groups = new Dictionary<int, (float, float, float, float)>(p.Boxes.Count);
                        foreach (var (c, b) in p.Boxes) l.Groups[c] = (b.x0 + at.x, b.y0 + at.y, b.x1 + at.x, b.y1 + at.y);
                    }
                    layers.Add(l);
                    // What a map draws of the row under it: standing pieces whose base is below its own rectangle.
                    if (l.Sortable)
                        foreach (var b in l.Groups.Values)
                            if (b.y0 < rects[i].yMin && b.y1 > rects[i].yMin) sketches[i].Add(b);
                }
            }
            Spend("cull.read", t0);
            t0 = Clock();
            // A tall piece rises into the map above only when that map draws the same thing: one of its sketches of
            // the row below with the same box (where the maps were painted to match, the sketch is the very sprite).
            // Otherwise the map above was painted without it: the piece ends at its own map's edge, and over its
            // stretch the map above keeps its own sketches, from the edge up (Crop). Each side shows the game's
            // own picture and the two fade into each other at the edge.
            var below = maps.Select(_ => new List<(float x0, float x1)>()).ToList();     // per map, the stretches cut under it
            if (_cropTall)
                foreach (var l in layers)
                {
                    if (!l.Sortable) continue;
                    int i = l.Map;
                    float line = rects[i].yMax;
                    foreach (var (c, b) in l.Groups)
                    {
                        float rise = b.y1 - line, width = b.x1 - b.x0;
                        if (rise < _tallRise || width > _veilWidth || !rects[i].Contains(new Vector2((b.x0 + b.x1) / 2, b.y0))) continue;
                        int up = -1;
                        for (int j = 0; j < rects.Count && up < 0; j++)
                            if (j != i && rects[j].Contains(new Vector2((b.x0 + b.x1) / 2, line + 10f))) up = j;
                        if (up < 0) continue;
                        bool drawn = sketches[up].Any(s => SameBox(s, b));
                        if (!drawn) { l.Cuts[c] = line; below[up].Add((b.x0, b.x1)); }
                        var o = maps[i].origin;
                        TallNotes.Add($"map {maps[i].r.dfkf} x {b.x0 - o.x:0}..{b.x1 - o.x:0} rises {rise:0} {(drawn ? "whole" : "cut")}");
                    }
                }
            var standing = layers.Where(l => l.Sortable).ToList();
            foreach (var l in layers)
            {
                int i = l.Map;
                bool centre = maps[i].centre, sortable = l.Sortable, foreground = l.Foreground;
                var mf = l.Mf; var mesh = l.Mesh; var p = l.P; var comp = p.Comp; var groups = l.Groups; var sizes = p.Sizes;
                IntPtr key = mesh.Pointer;
                meshes++;
                var hide = new HashSet<int>();
                var cuts = new List<(int piece, float at, bool above)>();
                foreach (var (c, b) in groups)
                {
                    pieces++;
                    // A standing piece belongs where its base stands; ground and overlays where their middle is.
                    var anchor = sortable ? new Vector2((b.x0 + b.x1) / 2, b.y0) : new Vector2((b.x0 + b.x1) / 2, (b.y0 + b.y1) / 2);
                    bool outside = !rects[i].Contains(anchor);
                    bool overOther = false;
                    if (outside)
                        for (int j = 0; j < rects.Count && !overOther; j++)
                            if (j != i && rects[j].Contains(anchor)) overOther = true;
                    if (overOther)
                    {
                        // Over a stretch where the piece from below was cut, the sketch is this map's picture:
                        // kept from the edge up, unless the row below draws the very same piece whole.
                        float wide = b.x1 - b.x0;
                        if (sortable && b.y0 < rects[i].yMin && b.y1 > rects[i].yMin + 20f &&
                            below[i].Any(st => Math.Min(b.x1, st.x1) - Math.Max(b.x0, st.x0) >= 0.5f * wide) &&
                            !standing.Any(o => o.Map != i && o.Groups.Values.Any(g => SameBox(g, b))))
                            cuts.Add((c, rects[i].yMin, true));
                        else { hide.Add(c); margin++; }
                        continue;
                    }
                    // Anchored where no drawn map is: a map's own sketch of what stands beyond the drawn maps,
                    // and no two maps sketch it alike (a tower of the row below rose twice over one square, at
                    // two heights). It may fill its own map's margin, never another drawn map's picture.
                    if (outside)
                    {
                        float own = Shared(b, rects[i]), others = 0f;
                        for (int j = 0; j < rects.Count; j++) if (j != i) others += Shared(b, rects[j]);
                        if (others > own) { hide.Add(c); beyond++; continue; }
                    }
                    // A veil of light or haze covers its whole map: wider than the foreground limit, or, among the
                    // standing decor, wider than a map with its margins.
                    // A light layer can also be narrow and long: a plain quad (a full-rectangle sprite, as the
                    // translucent overlays are) that crosses into the next map and ends there in a straight edge.
                    float width = b.x1 - b.x0, height = b.y1 - b.y0;
                    bool quad = foreground && sizes[c] == 4 && Math.Max(width, height) > _quadSize;
                    bool veil = (foreground && width > _lightWidth) || (sortable && width > _veilWidth) || quad;
                    if (veil && (!centre || _lightOnCentre)) { hide.Add(c); light++; continue; }
                    if (l.Cuts.TryGetValue(c, out float cutAt)) cuts.Add((c, cutAt, false));
                }
                Vector3[] whole = null;
                Vector3[] Whole() => whole ??= Original.TryGetValue(key, out var w) ? w : (Vector3[])mesh.vertices;
                Vector2[] WholeUv()
                {
                    if (p.Uv != null) return p.Uv;
                    try { p.Uv = OriginalUv.TryGetValue(key, out var u) ? u : (Vector2[])mesh.uv; } catch { }
                    if (p.Uv != null && p.Uv.Length != p.VertexCount) p.Uv = null;
                    return p.Uv;
                }
                if (cuts.Count > 0)
                {
                    long t1 = Clock();
                    var origin = maps[i].origin;
                    foreach (var (c, at, above) in cuts)
                    {
                        float atMap = at - origin.y;
                        var crop = Crops.FirstOrDefault(x => x.MeshPtr == key && x.Piece == c && x.Above == above && Math.Abs(x.CutMap - atMap) < 0.5f);
                        if (crop == null)
                        {
                            if (!p.ColsRead) { p.ColsRead = true; p.Cols = Colors(mesh, p.VertexCount); }
                            crop = MakeCrop(l, Whole(), WholeUv(), c, at, above);
                            if (crop != null) { crop.CutMap = atMap; made++; }
                        }
                        if (crop != null) crop.Stamp = _cullStamp;
                        if (above)
                        {
                            // A sketch that cannot be cut is hidden like any other margin piece.
                            if (crop != null)
                            {
                                var b = groups[c];
                                TallNotes.Add($"map {maps[i].r.dfkf} keeps its sketch x {b.x0 - origin.x:0}..{b.x1 - origin.x:0} up {b.y1 - rects[i].yMin:0}");
                                sketched++;
                            }
                            else margin++;
                            hide.Add(c);
                        }
                        else if (crop != null) { hide.Add(c); cropped++; }
                    }
                    Spend("cull.crops", t1);
                }
                // Translucent pieces that reach into another drawn map: blended twice in the shared band.
                HashSet<int> unknown = null;
                foreach (var (c, b) in groups)
                {
                    if (hide.Contains(c) || Math.Max(b.x1 - b.x0, b.y1 - b.y0) < _overlaySize || !ReachesOther(b, rects, i)) continue;
                    if (p.Alpha.TryGetValue(c, out float alpha)) { if (alpha < _overlayAlpha) { hide.Add(c); haze++; } }
                    else (unknown ??= new HashSet<int>()).Add(c);
                }
                if (unknown != null)
                {
                    long t1 = Clock();
                    MeasureAlpha(p, mf.GetComponent<MeshRenderer>(), WholeUv(), unknown);
                    foreach (int c in unknown)
                        if (p.Alpha.TryGetValue(c, out float alpha) && alpha < _overlayAlpha) { hide.Add(c); haze++; }
                    Spend("cull.alpha", t1);
                }
                if (p.Hidden == null ? hide.Count == 0 : p.Hidden.SetEquals(hide)) continue;
                // Only a mesh whose hidden pieces changed is written again, from its whole vertices.
                long t2 = Clock();
                changed++;
                var from = Whole();
                var fromUv = WholeUv();
                if (hide.Count == 0)
                {
                    mesh.vertices = from;
                    if (fromUv != null) mesh.uv = fromUv;
                    Touched.Remove(key); Original.Remove(key); OriginalUv.Remove(key);
                    p.Hidden = null;
                    Spend("cull.write", t2);
                    continue;
                }
                Original[key] = from;
                Touched[key] = mesh;
                if (fromUv != null) OriginalUv[key] = fromUv;
                // A hidden piece becomes one point. The shader moves each vertex by its texture coordinate too
                // (wind, swing), which would open the point into a flickering sliver: its vertices are made
                // the same in every respect.
                var verts = (Vector3[])from.Clone();
                var uvs = fromUv != null ? (Vector2[])fromUv.Clone() : null;
                var first = new Dictionary<int, int>();
                for (int v = 0; v < verts.Length; v++)
                {
                    int c = comp[v];
                    if (!hide.Contains(c)) continue;
                    if (!first.TryGetValue(c, out var f)) first[c] = f = v;
                    verts[v] = verts[f];
                    if (uvs != null) uvs[v] = uvs[f];
                }
                mesh.vertices = verts;
                if (uvs != null) mesh.uv = uvs;
                p.Hidden = hide;
                Spend("cull.write", t2);
            }
            // The cut copies nobody asked for this time go.
            for (int k = Crops.Count - 1; k >= 0; k--)
            {
                var c = Crops[k];
                if (c.Stamp == _cullStamp) continue;
                if (c.Go != null) UnityEngine.Object.Destroy(c.Go);
                if (c.Mesh != null) UnityEngine.Object.Destroy(c.Mesh);
                Crops.RemoveAt(k);
            }
            Spend("cull.rules", t0);
            t0 = Clock();
            int objects = CullObjects(maps, rects);
            Spend("cull.objects", t0);
            LastCull = $"maps {maps.Count} meshes {meshes} pieces {pieces} margin hidden {margin} beyond hidden {beyond} tall cut {cropped} sketches kept {sketched} light hidden {light} translucent hidden {haze} objects hidden {objects}; meshes written {changed} copies made {made} of {Crops.Count}";
            MelonLogger.Msg("[OpenWorld] cull: " + LastCull);
            sb?.AppendLine(LastCull);
        }

        internal static void Uncull()
        {
            ClearCrops();
            foreach (var (ptr, mesh) in Touched)
            {
                if (mesh == null) continue;
                if (Original.TryGetValue(ptr, out var v)) mesh.vertices = v;
                if (OriginalUv.TryGetValue(ptr, out var u)) mesh.uv = u;
            }
            foreach (var p in PieceCache.Values) p.Hidden = null;
            Touched.Clear(); Original.Clear(); OriginalUv.Clear();
            foreach (var (ptr, rend) in QueueTouched)
                if (rend != null && OriginalQueue.TryGetValue(ptr, out var q)) rend.material.renderQueue = q;
            QueueTouched.Clear(); OriginalQueue.Clear();
        }

        /// <summary>All triangle indices of a mesh (Mesh.triangles is stripped from this client's build).</summary>
        private static int[] Indices(Mesh mesh)
        {
            var all = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int[] part;
                try { part = (int[])mesh.GetIndices(s); }
                catch (NotSupportedException) { part = (int[])mesh.GetTriangles(s); }
                all.AddRange(part);
            }
            return all.ToArray();
        }

        /// <summary>Connected groups of vertices through the triangles (union-find): one group per sprite.</summary>
        private static int[] Components(int n, int[] tris)
        {
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                int a = Find(tris[i]), b = Find(tris[i + 1]), c = Find(tris[i + 2]);
                parent[b] = a; parent[Find(c)] = a;
            }
            for (int i = 0; i < n; i++) parent[i] = Find(i);
            return parent;
        }

        // Mouse wheel zoom while the panorama is on; the mode's size is the starting point.
        private static float _zoom;

        private static void WheelZoom()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return;
            float dy = mouse.scroll.ReadValue().y;
            if (Math.Abs(dy) < 0.01f) return;
            _zoom = Mathf.Clamp(_zoom * (dy > 0 ? 0.9f : 1.1f), MinZoom, MaxZoom);
        }

        /// <summary>pieces &lt;mapId|0&gt; &lt;minSize&gt;: the big pieces of a drawn map, per mesh, with world bounds.</summary>
        internal static void Pieces(string[] a, StringBuilder sb)
        {
            long id = long.Parse(a[1]);
            float min = float.Parse(a[2]);
            var main = Main();
            var r = id == 0 || id == main.dfkf ? main : ByMap.TryGetValue(id, out var x) ? x : null;
            if (r?.dfkh == null) { sb.AppendLine("no such map"); return; }
            foreach (var mf in r.dfkh.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var verts = (Vector3[])mesh.vertices;
                var comp = Components(verts.Length, Indices(mesh));
                var g = new Dictionary<int, (float x0, float y0, float x1, float y1, int n)>();
                for (int v = 0; v < verts.Length; v++)
                {
                    var w = mf.transform.TransformPoint(verts[v]);
                    g[comp[v]] = g.TryGetValue(comp[v], out var b)
                        ? (Math.Min(b.x0, w.x), Math.Min(b.y0, w.y), Math.Max(b.x1, w.x), Math.Max(b.y1, w.y), b.n + 1)
                        : (w.x, w.y, w.x, w.y, 1);
                }
                foreach (var (c, b) in g)
                    if (b.x1 - b.x0 >= min || b.y1 - b.y0 >= min)
                        sb.AppendLine($"{mf.gameObject.name} piece {c} verts {b.n} x {b.x0:0}..{b.x1:0} y {b.y0:0}..{b.y1:0}");
            }
        }

        /// <summary>at &lt;x&gt; &lt;y&gt; [minSize]: everything drawn over a world point: decor pieces of every map, then renderers.</summary>
        internal static void PiecesAt(string[] a, StringBuilder sb)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            float x = float.Parse(a[1], inv), y = float.Parse(a[2], inv), min = a.Length > 3 ? float.Parse(a[3], inv) : 300f;
            var main = Main();
            var all = new List<(long id, MapRenderer r)> { (main.dfkf, main) };
            all.AddRange(ByMap.Where(kv => kv.Value != null && kv.Key != main.dfkf).Select(kv => (kv.Key, kv.Value)));
            foreach (var (id, r) in all)
            {
                if (r.dfkh == null) continue;
                foreach (var mf in r.dfkh.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null || !mesh.isReadable) continue;
                    var verts = (Vector3[])mesh.vertices;
                    var comp = Components(verts.Length, Indices(mesh));
                    var g = new Dictionary<int, (float x0, float y0, float x1, float y1, int n)>();
                    for (int v = 0; v < verts.Length; v++)
                    {
                        var w = mf.transform.TransformPoint(verts[v]);
                        g[comp[v]] = g.TryGetValue(comp[v], out var b)
                            ? (Math.Min(b.x0, w.x), Math.Min(b.y0, w.y), Math.Max(b.x1, w.x), Math.Max(b.y1, w.y), b.n + 1)
                            : (w.x, w.y, w.x, w.y, 1);
                    }
                    var rend = mf.GetComponent<MeshRenderer>();
                    var listed = new HashSet<int>(g.Where(kv => x >= kv.Value.x0 && x <= kv.Value.x1 && y >= kv.Value.y0 && y <= kv.Value.y1 &&
                                                                (kv.Value.x1 - kv.Value.x0 >= min || kv.Value.y1 - kv.Value.y0 >= min)).Select(kv => kv.Key));
                    var alphas = PieceAlpha(mesh, rend, verts, comp, listed);
                    foreach (var (c, b) in g)
                        if (listed.Contains(c))
                            sb.AppendLine($"map {id} {mf.gameObject.name} piece {c} solid {(alphas.TryGetValue(c, out var al) ? al.ToString("0.00") : "?")} verts {b.n} x {b.x0:0}..{b.x1:0} y {b.y0:0}..{b.y1:0} order {(rend != null ? rend.sortingOrder : 0)} on {mf.gameObject.activeInHierarchy}");
                }
            }
            foreach (var rend in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (rend == null || !rend.enabled || !rend.gameObject.activeInHierarchy) continue;
                var bd = rend.bounds;
                if (x < bd.min.x || x > bd.max.x || y < bd.min.y || y > bd.max.y) continue;
                string n = rend.gameObject.name;
                if (IsDecor(n) && rend.transform.root.name.StartsWith("map_")) continue;
                if (bd.size.x < min && bd.size.y < min) continue;
                var m = rend.sharedMaterial;
                sb.AppendLine($"renderer {rend.GetIl2CppType().Name} '{n}' root '{rend.transform.root.name}' parent '{(rend.transform.parent != null ? rend.transform.parent.name : "-")}' x {bd.min.x:0}..{bd.max.x:0} y {bd.min.y:0}..{bd.max.y:0} order {rend.sortingOrder} layer {rend.gameObject.layer} shader {(m != null && m.shader != null ? m.shader.name : "-")} queue {(m != null ? m.renderQueue : 0)}");
            }
        }

        internal static void SetRules(string[] a, StringBuilder sb)
        {
            if (a.Length > 1) _lightWidth = float.Parse(a[1]);
            if (a.Length > 2) _lightOnCentre = a[2] == "1";
            if (a.Length > 3) _southQueue = int.Parse(a[3]);
            if (a.Length > 4) _veilWidth = float.Parse(a[4]);
            if (a.Length > 5) _quadSize = float.Parse(a[5]);
            if (a.Length > 6) _overlayAlpha = float.Parse(a[6], System.Globalization.CultureInfo.InvariantCulture);
            sb.AppendLine($"lightWidth {_lightWidth} lightOnCentre {_lightOnCentre} southQueue {_southQueue} veilWidth {_veilWidth} quadSize {_quadSize} overlayAlpha {_overlayAlpha}");
            var main = Main();
            if (main != null && _mode != 0) Cull(main, sb);
        }
    }
}
