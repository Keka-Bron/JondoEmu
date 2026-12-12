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
        private sealed class StencilWriter { public GameObject SeamGo; public Mesh SeamMesh; public long SeamShape; public GameObject Go, CornerGo, FeatherGo, BaseGo; public Mesh Mesh, CornerMesh, FeatherMesh, BaseMesh; public Material Mat, FeatherMat, BaseMat; public bool BaseOn; public Box BaseBox; public Color BaseColour; public int Ref; public long Shape; }
        // Two maps' ground meet in a straight line, and two maps of different areas are painted in different tones
        // (the Cania fields beside the Bonta shores): the line showed. Each map's ground runs some way past its edge,
        // so across a band on each shared edge the stencil gets the other map's number on a share of the pixels, by
        // an ordered dither: half of them at the edge, none at the band's inner side. One ground turns into the
        // other over the band instead of at a line. Off: past an edge a map's ground ends in tile points, and the
        // dither showed black holes between them (top and bottom edges) and streaks (console "stencil feather 64").
        internal static bool _stencilFeather;
        internal static float _featherWidth = 64f;     // from the edge into each map; the grounds run ~100 past it
        private const float DitherTexel = 2f;          // world units per dither texel: about a pixel at the open zoom
        private static Texture2D _ditherTex;
        private const float StencilMargin = 1300f;     // past the drawn maps: as far as any backdrop reaches
        private static readonly Dictionary<long, StencilWriter> StencilWriters = new Dictionary<long, StencilWriter>();
        private static readonly Dictionary<long, int> StencilRefOf = new Dictionary<long, int>();
        // The ground materials given a stencil test, with what they had before.
        private static readonly Dictionary<IntPtr, (Material m, float refValue, float comp, float op, float zWrite, float zTest)> StencilTouched = new Dictionary<IntPtr, (Material, float, float, float, float, float)>();
        private static GameObject _stencilRoot;
        public static int StencilShared, StencilMaterials;
        private static HashSet<IntPtr> StencilUnclipped = new HashSet<IntPtr>();
        // StencilSync runs at each cull: its tables are kept and emptied, not made anew (garbage at every frame of a walk).
        private static readonly List<long> SyncIds = new List<long>(), SyncGone = new List<long>();
        private static readonly Dictionary<IntPtr, (Material m, int refId)> SyncGiven = new Dictionary<IntPtr, (Material m, int refId)>();
        private static readonly HashSet<IntPtr> SyncUnclipped = new HashSet<IntPtr>(), SyncNowUnclipped = new HashSet<IntPtr>();
        private static int StencilUnclippedVersion;
        private static string _stencilNote = "";
        private const int CompAlways = 8, CompEqual = 3, CompLess = 2, OpReplace = 2, OpKeep = 0;

        // An undrawn square (an indoor map's place, the world's end) is claimed by every drawn map beside it, each
        // with its own picture of it in its margin. The claims overlapped at one sorting order and the one drawn
        // last won, by chance: the same square showed one map's margin before a step and another's after it (by
        // the castle of Amakna a soft shore turned into a straight line as the character walked into the harbour).
        // The square is shared out the same way whatever the current map: each map keeps the band along its own
        // edge (where its ground runs on), the map under or over the square before the ones beside it, then the
        // rest by the same order, the squares across a corner last. No two claims overlap any more.
        internal static bool _stencilShare = true;
        internal static float _shareNear = 140f;
        public static int SharesCut;

        private static void SubtractBox(Box a, Box b, List<Box> into)
        {
            if (!(b.xMax > a.xMin && b.xMin < a.xMax && b.yMax > a.yMin && b.yMin < a.yMax)) { into.Add(a); return; }
            SharesCut++;
            if (b.yMin - a.yMin >= 1f) into.Add(new Box(a.xMin, a.yMin, a.xMax, b.yMin));
            if (a.yMax - b.yMax >= 1f) into.Add(new Box(a.xMin, b.yMax, a.xMax, a.yMax));
            float y0 = Math.Max(a.yMin, b.yMin), y1 = Math.Min(a.yMax, b.yMax);
            if (y1 - y0 < 1f) return;
            if (b.xMin - a.xMin >= 1f) into.Add(new Box(a.xMin, y0, b.xMin, y1));
            if (a.xMax - b.xMax >= 1f) into.Add(new Box(b.xMax, y0, a.xMax, y1));
        }

        private static (List<Box>[] strips, List<Box>[] corners) UndrawnShares(List<Box> rects, List<long> ids)
        {
            int n = rects.Count;
            var claims = new List<(int map, Box box, int rank, bool corner)>();
            for (int i = 0; i < n; i++)
            {
                var r0 = rects[i];
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        var inner = new Box(r0.xMin + dx * MapW + 1f, r0.yMin + dy * MapH + 1f, r0.xMax + dx * MapW - 1f, r0.yMax + dy * MapH - 1f);
                        bool drawn = false;
                        foreach (var o in rects) if (o.Overlaps(inner)) { drawn = true; break; }
                        if (drawn) continue;
                        float x0 = dx < 0 ? r0.xMin - StencilMargin : dx > 0 ? r0.xMax : r0.xMin;
                        float x1 = dx < 0 ? r0.xMin : dx > 0 ? r0.xMax + StencilMargin : r0.xMax;
                        float y0 = dy < 0 ? r0.yMin - StencilMargin : dy > 0 ? r0.yMax : r0.yMin;
                        float y1 = dy < 0 ? r0.yMin : dy > 0 ? r0.yMax + StencilMargin : r0.yMax;
                        // Past the empty square a strip stops at the next map's rectangle.
                        var strip = new Box(x0 + 1f, y0 + 1f, x1 - 1f, y1 - 1f);
                        foreach (var o in rects)
                        {
                            if (!o.Overlaps(strip)) continue;
                            if (dx < 0) x0 = Math.Max(x0, o.xMax); else if (dx > 0) x1 = Math.Min(x1, o.xMin);
                            if (dy < 0) y0 = Math.Max(y0, o.yMax); else if (dy > 0) y1 = Math.Min(y1, o.yMin);
                        }
                        if (x1 - x0 < 1f || y1 - y0 < 1f) continue;
                        if (dx != 0 && dy != 0) { claims.Add((i, new Box(x0, y0, x1, y1), 1, true)); continue; }
                        // The band along the map's own edge, then what lies past it.
                        int near = dy > 0 ? 9 : dy < 0 ? 8 : dx < 0 ? 7 : 6, far = near - 4;
                        if (dy > 0) { float m = Math.Min(y1, y0 + _shareNear); claims.Add((i, new Box(x0, y0, x1, m), near, false)); if (y1 - m >= 1f) claims.Add((i, new Box(x0, m, x1, y1), far, false)); }
                        else if (dy < 0) { float m = Math.Max(y0, y1 - _shareNear); claims.Add((i, new Box(x0, m, x1, y1), near, false)); if (m - y0 >= 1f) claims.Add((i, new Box(x0, y0, x1, m), far, false)); }
                        else if (dx < 0) { float m = Math.Max(x0, x1 - _shareNear); claims.Add((i, new Box(m, y0, x1, y1), near, false)); if (m - x0 >= 1f) claims.Add((i, new Box(x0, y0, m, y1), far, false)); }
                        else { float m = Math.Min(x1, x0 + _shareNear); claims.Add((i, new Box(x0, y0, m, y1), near, false)); if (x1 - m >= 1f) claims.Add((i, new Box(m, y0, x1, y1), far, false)); }
                    }
            }
            var strips = new List<Box>[n]; var corners = new List<Box>[n];
            for (int i = 0; i < n; i++) { strips[i] = new List<Box>(); corners[i] = new List<Box>(); }
            var parts = new List<Box>(); var next = new List<Box>();
            foreach (var c in claims)
            {
                parts.Clear(); parts.Add(c.box);
                foreach (var d in claims)
                {
                    if (d.map == c.map) continue;
                    // The claim that ranks higher keeps the ground; of two alike, the map with the lower id.
                    if (d.rank < c.rank || (d.rank == c.rank && ids[d.map] > ids[c.map])) continue;
                    if (d.rank == c.rank && ids[d.map] == ids[c.map]) continue;
                    next.Clear();
                    foreach (var p in parts) SubtractBox(p, d.box, next);
                    parts.Clear(); parts.AddRange(next);
                    if (parts.Count == 0) break;
                }
                (c.corner ? corners : strips)[c.map].AddRange(parts);
            }
            return (strips, corners);
        }

        private static int StencilRef(long mapId)
        {
            if (StencilRefOf.TryGetValue(mapId, out int r)) return r;
            var used = new HashSet<int>(StencilRefOf.Values);
            for (int k = 1; k < 255; k++)
                if (!used.Contains(k)) { StencilRefOf[mapId] = k; return k; }
            StencilRefOf.Clear();
            return StencilRefOf[mapId] = 1;
        }

        // Per renderer, its whole materials as last read (kept while its first slot holds the same material), and
        // per ground material, the number last given to it (-1: given back unclipped).
        private static readonly Dictionary<IntPtr, (IntPtr first, Material[] mats)> StencilMatsOf = new Dictionary<IntPtr, (IntPtr, Material[])>();
        private static readonly Dictionary<IntPtr, MeshRenderer> StencilRendOf = new Dictionary<IntPtr, MeshRenderer>();
        private static readonly HashSet<IntPtr> StencilSeen = new HashSet<IntPtr>();
        private static readonly Dictionary<IntPtr, int> StencilApplied = new Dictionary<IntPtr, int>();
        public static int StencilKept;
        private static MeshRenderer StencilRend(MeshFilter mf)
        {
            if (StencilRendOf.TryGetValue(mf.Pointer, out var r) && Alive(r)) return r;
            r = mf.GetComponent<MeshRenderer>();
            if (r != null) StencilRendOf[mf.Pointer] = r; else StencilRendOf.Remove(mf.Pointer);
            return r;
        }
        private static Material[] StencilMats(MeshRenderer rend)
        {
            var f = rend.sharedMaterial;
            IntPtr fp = ReferenceEquals(f, null) ? IntPtr.Zero : f.Pointer;
            StencilSeen.Add(rend.Pointer);
            if (StencilMatsOf.TryGetValue(rend.Pointer, out var c) && c.first == fp) return c.mats;
            var mats = WholeMaterials(rend);
            StencilMatsOf[rend.Pointer] = (fp, mats);
            return mats;
        }

        // A map's ground is painted over the map's own background colour (black for most; a sea's colour on a few):
        // translucent water tiles over an unpainted floor show it. The camera has one clear colour, the current
        // map's, or its picture's rim colour where the map's own is black (Voids.cs): a neighbour's harbour basins
        // came out pale, with a white patch, over the light grey rim colour of the current map's ground. Under the
        // ground of each drawn map that paints its whole rectangle (or asked for a colour of its own) lies a plain
        // rectangle of that map's colour, cut to its own rectangle; a map of islands with no ground of its own
        // keeps the camera's colour between them.
        internal static bool _ownBase = true;
        internal static readonly Dictionary<IntPtr, Color> BackgroundOf = new Dictionary<IntPtr, Color>();
        public static int BasesOn;

        private static Color OwnBackground(MapRenderer r, bool centre)
        {
            if (centre) return _mainBackground;
            return r != null && BackgroundOf.TryGetValue(r.Pointer, out var c) ? c : Color.black;
        }

        private static void StencilSync(List<(MapRenderer r, Vector3 origin, bool centre)> maps, List<Box> rects, List<LayerPieces> layers, bool[] fullGround = null)
        {
            if (!_stencilClip) { if (StencilWriters.Count > 0 || StencilTouched.Count > 0) StencilOff(); return; }
            try
            {
                var ids = SyncIds;
                ids.Clear();
                foreach (var mp in maps) ids.Add(mp.r.dfkf);
                SyncGone.Clear();
                foreach (var id in StencilRefOf.Keys) if (!ids.Contains(id)) SyncGone.Add(id);
                foreach (var gone in SyncGone) StencilRefOf.Remove(gone);
                // The ground's materials first: the quads go just before the earliest of their queues. A material
                // that two maps share, or that anything but the ground draws with too (standing decor, the copies of
                // tall pieces), is left unclipped: it would vanish from one map, or cut trees at the map's edge.
                var given = SyncGiven;
                given.Clear();
                int firstQueue = int.MaxValue;
                Shader shader = null; int layer = 0;
                var unclipped = SyncUnclipped;
                unclipped.Clear();
                StencilSeen.Clear();
                foreach (var l in layers)
                {
                    var rend = StencilRend(l.Mf);
                    if (rend == null) continue;
                    if (!l.Background) { foreach (var m in StencilMats(rend)) if (m != null) unclipped.Add(m.Pointer); continue; }
                    int refId = StencilRef(ids[l.Map]);
                    layer = l.Mf.gameObject.layer;
                    foreach (var m in StencilMats(rend))
                    {
                        if (m == null) continue;
                        if (given.TryGetValue(m.Pointer, out var had)) { if (had.refId != refId) unclipped.Add(m.Pointer); continue; }
                        given[m.Pointer] = (m, refId);
                    }
                }
                foreach (var c in Crops) if (Alive(c.Rend)) { var m = c.Rend.sharedMaterial; if (m != null) unclipped.Add(m.Pointer); }
                StencilShared = 0;
                // The cull lets a clipped piece keep its margin (the clip cuts it): a ground material left unclipped
                // does not get that cut, so its pieces go through the margin rules (Cull, UnclippedPiece).
                var nowUnclipped = SyncNowUnclipped;
                nowUnclipped.Clear();
                foreach (var ptr in given.Keys) if (unclipped.Contains(ptr)) nowUnclipped.Add(ptr);
                if (!nowUnclipped.SetEquals(StencilUnclipped)) { StencilUnclipped = new HashSet<IntPtr>(nowUnclipped); StencilUnclippedVersion++; _cullAgain = true; }
                foreach (var (ptr, (m, refId)) in given)
                {
                    // What was set last time stands: setting every ground material of every map again on each cull
                    // took some 2 ms of the pass.
                    bool shared = unclipped.Contains(ptr);
                    if (StencilApplied.TryGetValue(ptr, out int applied) && applied == (shared ? -1 : refId) && StencilTouched.ContainsKey(ptr))
                    {
                        if (shared) StencilShared++;
                        else { shader ??= m.shader; firstQueue = Math.Min(firstQueue, m.renderQueue); }
                        StencilKept++;
                        continue;
                    }
                    if (!m.HasProperty("_StencilRef")) continue;
                    if (!StencilTouched.ContainsKey(ptr))
                        StencilTouched[ptr] = (m, m.GetFloat("_StencilRef"), m.GetFloat("_StencilComp"), Prop(m, "_StencilOp"), Prop(m, "_ZWrite"), Prop(m, "_ZTestComp"));
                    StencilApplied[ptr] = shared ? -1 : refId;
                    if (shared)
                    {
                        StencilShared++;
                        var was = StencilTouched[ptr];
                        m.SetFloat("_StencilRef", was.refValue);
                        m.SetFloat("_StencilComp", was.comp);
                        RestoreStencil(was);
                        DrawOnceByDepth(m, was.comp);
                        continue;
                    }
                    m.SetFloat("_StencilRef", refId);
                    m.SetFloat("_StencilComp", CompEqual);
                    // The water's tiles overlap, and the game draws each of its pixels once through the stencil (ref
                    // 32, not equal, replace): with the map's number in its place every tile blended again over the
                    // last and the sea came out in dark squares (Animatopia, the Otomai beaches). A stencil mark would
                    // also hide the shore drawn over it (the shader has no read mask), so the depth does it: the
                    // first tile writes it and the next ones at the same depth fail; the rest test less-or-equal.
                    DrawOnceByDepth(m, StencilTouched[ptr].comp);
                    shader ??= m.shader;
                    firstQueue = Math.Min(firstQueue, m.renderQueue);
                }
                StencilMaterials = given.Count;
                if (StencilMatsOf.Count > StencilSeen.Count + 64)
                {
                    foreach (var k in StencilMatsOf.Keys.Where(k => !StencilSeen.Contains(k)).ToList()) StencilMatsOf.Remove(k);
                    foreach (var k in StencilRendOf.Where(kv => !Alive(kv.Value)).Select(kv => kv.Key).ToList()) StencilRendOf.Remove(k);
                }
                if (shader == null) return;
                if (_stencilRoot == null) _stencilRoot = new GameObject("OpenWorld Stencil");
                var (stripsOf, cornersOf) = _stencilShare ? UndrawnShares(rects, ids) : (null, null);
                SeamsWandering = 0; SeamsNamed.Clear();
                var seamOff = maps.Count > 0 ? WorldOffset(ids[0], maps[0].origin) : default;
                for (int i = 0; i < maps.Count; i++)
                {
                    long id = ids[i];
                    int refId = StencilRef(id);
                    if (!StencilWriters.TryGetValue(id, out var w) || !Alive(w.Go) || !Alive(w.CornerGo) || !Alive(w.FeatherGo) || !Alive(w.BaseGo) || !Alive(w.SeamGo))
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
                        w.FeatherMat = new Material(w.Mat) { name = "OpenWorld stencil feather" };
                        w.FeatherMat.mainTexture = DitherTexture();
                        if (w.FeatherMat.HasProperty("_AlphaClip")) w.FeatherMat.SetFloat("_AlphaClip", 0.5f);
                        (w.FeatherGo, w.FeatherMesh) = WriterPart("OpenWorld stencil feather " + id, layer, short.MinValue + 2, w.FeatherMat);
                        // After every map's own rectangle: over a map it is no neighbour of, the border wanders (SeamWander.cs).
                        (w.SeamGo, w.SeamMesh) = WriterPart("OpenWorld stencil seam " + id, layer, short.MinValue + 2, w.Mat);
                        w.SeamShape = 0;
                        // The map's own colour: drawn after the numbers, only where the map's own number stands, and
                        // it leaves the numbers as they are.
                        // A plain sprite shader shows the colour as the camera would clear to it (the ground's own
                        // shader tints and brightens a colour given to it), tests no number and writes none.
                        var plain = Shader.Find("Sprites/Default");
                        w.BaseMat = plain != null ? new Material(plain) { name = "OpenWorld base" } : null;
                        if (w.BaseMat != null) w.BaseMat.mainTexture = Texture2D.whiteTexture;
                        (w.BaseGo, w.BaseMesh) = WriterPart("OpenWorld base " + id, layer, short.MinValue + 3, w.BaseMat ?? w.Mat);
                        w.BaseOn = false; w.BaseColour = new Color(-1f, 0f, 0f, 0f);
                        w.Ref = -1;
                        StencilWriters[id] = w;
                    }
                    if (w.Ref != refId) { w.Mat.SetFloat("_StencilRef", refId); w.FeatherMat.SetFloat("_StencilRef", refId); w.Ref = refId; }
                    if (firstQueue != int.MaxValue)
                    {
                        w.Mat.renderQueue = w.FeatherMat.renderQueue = Math.Max(0, firstQueue - 1);
                        if (w.BaseMat != null) w.BaseMat.renderQueue = w.Mat.renderQueue;
                    }
                    {
                        var own = OwnBackground(maps[i].r, maps[i].centre);
                        bool on = _ownBase && w.BaseMat != null && ((fullGround != null && i < fullGround.Length && fullGround[i]) || own.r + own.g + own.b > 0.06f);
                        var box = rects[i];
                        if (on != w.BaseOn || (on && (own != w.BaseColour || box.xMin != w.BaseBox.xMin || box.yMin != w.BaseBox.yMin || box.xMax != w.BaseBox.xMax || box.yMax != w.BaseBox.yMax)))
                        {
                            w.BaseOn = on; w.BaseBox = box; w.BaseColour = own;
                            w.BaseGo.transform.localPosition = Vector3.zero;
                            FillQuads(w.BaseMesh, on ? new List<Box> { box } : new List<Box>(), maps[i].origin.z, new Color(own.r, own.g, own.b, 1f));
                        }
                    }
                    // The map's own rectangle, and the strips past it where no map is drawn: there its margin (its own
                    // picture of the next map) still shows, as it did before the clip.
                    var r0 = rects[i];
                    // Lists kept from frame to frame: this runs for every drawn map at every cull.
                    var sides = StSides; sides.Clear(); sides.Add(r0);
                    var corners = StCorners; corners.Clear();
                    if (stripsOf != null) { sides.AddRange(stripsOf[i]); corners.AddRange(cornersOf[i]); }
                    else
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            var inner = new Box(r0.xMin + dx * MapW + 1f, r0.yMin + dy * MapH + 1f, r0.xMax + dx * MapW - 1f, r0.yMax + dy * MapH - 1f);
                            if (AnyOverlaps(rects, inner)) continue;
                            float x0 = dx < 0 ? r0.xMin - StencilMargin : dx > 0 ? r0.xMax : r0.xMin;
                            float x1 = dx < 0 ? r0.xMin : dx > 0 ? r0.xMax + StencilMargin : r0.xMax;
                            float y0 = dy < 0 ? r0.yMin - StencilMargin : dy > 0 ? r0.yMax : r0.yMin;
                            float y1 = dy < 0 ? r0.yMin : dy > 0 ? r0.yMax + StencilMargin : r0.yMax;
                            // The strip is longer than one square: past the empty one it ran into the next map's
                            // rectangle, drawn at the same order, and half that map failed its number at random
                            // (a black band when the map between was left). It stops at the next map.
                            var strip = new Box(x0 + 1f, y0 + 1f, x1 - 1f, y1 - 1f);
                            foreach (var o in rects)
                            {
                                if (!o.Overlaps(strip)) continue;
                                if (dx < 0) x0 = Math.Max(x0, o.xMax); else if (dx > 0) x1 = Math.Min(x1, o.xMin);
                                if (dy < 0) y0 = Math.Max(y0, o.yMax); else if (dy > 0) y1 = Math.Min(y1, o.yMin);
                            }
                            if (x1 - x0 < 1f || y1 - y0 < 1f) continue;
                            (dx != 0 && dy != 0 ? corners : sides).Add(new Box(x0, y0, x1, y1));
                        }
                    {
                        var sv = StSv; sv.Clear(); var si = StSi; si.Clear();
                        if (_seamWander) SeamBulges(i, maps, rects, seamOff, maps[i].origin.z, sv, si);
                        long seam = 23 + (long)(_seamAcross * 8) + (long)(_seamAlong * 64) + sv.Count;
                        foreach (var p in sv) seam = unchecked(seam * 31 + (long)(p.x * 4f) * 7 + (long)(p.y * 4f) * 13);
                        if (w.SeamShape != seam)
                        {
                            w.SeamShape = seam;
                            w.SeamGo.transform.localPosition = Vector3.zero;
                            FillSeam(w.SeamMesh, sv, si);
                        }
                    }
                    var bands = StBands; bands.Clear();
                    if (_stencilFeather) FeatherBands(i, rects, bands);
                    long shape = 17 + (long)_featherWidth;
                    foreach (var q in sides) shape = MixBox(shape, q);
                    foreach (var q in corners) shape = MixBox(shape, q);
                    foreach (var b in bands) shape = MixBox(shape, b.box);
                    if (w.Shape != shape)
                    {
                        w.Shape = shape;
                        foreach (var go in new[] { w.Go, w.CornerGo, w.FeatherGo }) go.transform.localPosition = Vector3.zero;
                        FillQuads(w.Mesh, sides, maps[i].origin.z);
                        FillQuads(w.CornerMesh, corners, maps[i].origin.z);
                        FillBands(w.FeatherMesh, bands, maps[i].origin.z);
                    }
                }
                // Loops, not lambdas: one over ids put the whole pass's locals on the heap at every cull.
                SyncGone.Clear();
                foreach (var id in StencilWriters.Keys) if (!ids.Contains(id)) SyncGone.Add(id);
                foreach (var gone in SyncGone)
                {
                    DropWriter(StencilWriters[gone]);
                    StencilWriters.Remove(gone);
                }
                BasesOn = 0;
                foreach (var x in StencilWriters.Values) if (x.BaseOn) BasesOn++;
                // The note is for the console's cull report: made at every cull it was a long string each frame.
                if (_frame % 30 == 0 || _trace) _stencilNote = $"{StencilWriters.Count} quads, {BasesOn} with the map's own colour under its ground (materials left as set {StencilKept}) at queue {(firstQueue == int.MaxValue ? -1 : firstQueue - 1)}, {StencilMaterials} ground materials, {StencilShared} left unclipped (shared)";
            }
            catch (Exception ex) { _stencilNote = "failed: " + ex.Message; }
        }

        /// <summary>
        /// The bands in which map i's number goes over its neighbours' ground: on each edge it shares with another
        /// drawn map, a strip of the neighbour's side. "across" is the axis that crosses the edge (0 = x, 1 = y).
        /// </summary>
        private static readonly List<Box> StSides = new List<Box>(), StCorners = new List<Box>();
        private static readonly List<Vector3> StSv = new List<Vector3>();
        private static readonly List<int> StSi = new List<int>();
        private static readonly List<(Box box, int across, float edge)> StBands = new List<(Box, int, float)>();
        private static long MixBox(long shape, Box q) =>
            unchecked(shape * 31 + (long)q.xMin * 7 + (long)q.yMin * 13 + (long)q.xMax * 17 + (long)q.yMax * 19);
        private static bool AnyOverlaps(List<Box> rects, Box b)
        {
            foreach (var o in rects) if (o.Overlaps(b)) return true;
            return false;
        }

        private static void FeatherBands(int i, List<Box> rects, List<(Box box, int across, float edge)> bands)
        {
            var me = rects[i];
            float h = _featherWidth;
            for (int j = 0; j < rects.Count; j++)
            {
                if (j == i) continue;
                var o = rects[j];
                float y0 = Math.Max(me.yMin, o.yMin), y1 = Math.Min(me.yMax, o.yMax);
                float x0 = Math.Max(me.xMin, o.xMin), x1 = Math.Min(me.xMax, o.xMax);
                if (y1 - y0 > 1f)
                {
                    if (Math.Abs(o.xMin - me.xMax) < 2f) bands.Add((new Box(me.xMax, y0, me.xMax + h, y1), 0, me.xMax));
                    else if (Math.Abs(o.xMax - me.xMin) < 2f) bands.Add((new Box(me.xMin - h, y0, me.xMin, y1), 0, me.xMin));
                }
                if (x1 - x0 > 1f)
                {
                    if (Math.Abs(o.yMin - me.yMax) < 2f) bands.Add((new Box(x0, me.yMax, x1, me.yMax + h), 1, me.yMax));
                    else if (Math.Abs(o.yMax - me.yMin) < 2f) bands.Add((new Box(x0, me.yMin - h, x1, me.yMin), 1, me.yMin));
                }
            }
        }

        /// <summary>The band quads: u runs from 0 at the edge to 1 at the band's inner side, v along the edge in world units.</summary>
        private static void FillBands(Mesh mesh, List<(Box box, int across, float edge)> bands, float z)
        {
            var verts = new Vector3[bands.Count * 4];
            var uv = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var idx = new int[bands.Count * 6];
            int[] t = { 0, 1, 2, 0, 2, 3 };
            float along = DitherTexel * DitherRows;
            for (int k = 0; k < bands.Count; k++)
            {
                var (q, across, edge) = bands[k];
                var corners = new[] { new Vector2(q.xMin, q.yMin), new Vector2(q.xMax, q.yMin), new Vector2(q.xMax, q.yMax), new Vector2(q.xMin, q.yMax) };
                for (int v = 0; v < 4; v++)
                {
                    var c = corners[v];
                    float u = across == 0 ? Math.Abs(c.x - edge) / _featherWidth : Math.Abs(c.y - edge) / _featherWidth;
                    float w = (across == 0 ? c.y : c.x) / along;
                    verts[k * 4 + v] = new Vector3(c.x, c.y, z);
                    uv[k * 4 + v] = new Vector2(u, w);
                    colors[k * 4 + v] = Color.white;
                }
                for (int v = 0; v < 6; v++) idx[k * 6 + v] = k * 4 + t[v];
            }
            mesh.Clear();
            mesh.vertices = verts; mesh.uv = uv; mesh.colors = colors;
            try { mesh.SetIndices(idx, MeshTopology.Triangles, 0); }
            catch (NotSupportedException) { mesh.SetTriangles(idx, 0); }
            try { mesh.RecalculateBounds(); } catch { }
        }

        private const int DitherRows = 8;

        /// <summary>
        /// An ordered (Bayer 8x8) dither whose share of solid texels falls from one half at u = 0 to none at u = 1,
        /// in texels of DitherTexel world units; the band is clipped where a texel is clear.
        /// </summary>
        private static Texture2D DitherTexture()
        {
            int cols = Math.Max(8, (int)Math.Round(_featherWidth / DitherTexel));
            if (_ditherTex != null && Alive(_ditherTex) && _ditherTex.width == cols) return _ditherTex;
            int[] bayer = { 0, 32, 8, 40, 2, 34, 10, 42, 48, 16, 56, 24, 50, 18, 58, 26, 12, 44, 4, 36, 14, 46, 6, 38, 60, 28, 52, 20, 62, 30, 54, 22,
                            3, 35, 11, 43, 1, 33, 9, 41, 51, 19, 59, 27, 49, 17, 57, 25, 15, 47, 7, 39, 13, 45, 5, 37, 63, 31, 55, 23, 61, 29, 53, 21 };
            var tex = new Texture2D(cols, DitherRows, TextureFormat.RGBA32, false) { name = "OpenWorld feather dither", filterMode = FilterMode.Point };
            tex.wrapModeU = TextureWrapMode.Clamp;
            tex.wrapModeV = TextureWrapMode.Repeat;
            var px = new Color32[cols * DitherRows];
            for (int y = 0; y < DitherRows; y++)
                for (int x = 0; x < cols; x++)
                {
                    float density = 0.5f * (1f - (x + 0.5f) / cols);
                    float threshold = (bayer[(y % 8) * 8 + (x % 8)] + 0.5f) / 64f;
                    px[y * cols + x] = threshold < density ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
                }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            _ditherTex = tex;
            return tex;
        }

        /// <summary>The world moves by one map when the player steps onto the next: the stencil quads move with it
        /// until the next cull fills them anew. Left where they were, the maps round the new centre failed their
        /// own number and drew black for the 50 frames before that cull.</summary>
        private static void ShiftStencil(Vector3 shift)
        {
            foreach (var w in StencilWriters.Values)
                foreach (var go in new[] { w.Go, w.CornerGo, w.FeatherGo, w.BaseGo, w.SeamGo })
                    if (Alive(go)) go.transform.position -= shift;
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
            mr.sharedMaterial = mat; _matVersion++;
            return (go, mesh);
        }

        private static void FillQuads(Mesh mesh, List<Box> quads, float z) => FillQuads(mesh, quads, z, Color.white);

        private static void FillQuads(Mesh mesh, List<Box> quads, float z, Color colour)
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
                for (int v = 0; v < 4; v++) colors[k * 4 + v] = colour;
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
            foreach (var o in new UnityEngine.Object[] { w.Go, w.CornerGo, w.FeatherGo, w.BaseGo, w.SeamGo, w.Mesh, w.CornerMesh, w.FeatherMesh, w.BaseMesh, w.SeamMesh, w.Mat, w.FeatherMat, w.BaseMat })
                if (Alive(o)) UnityEngine.Object.Destroy(o);
        }

        // Left to its own stencil, the water wrote its 32 over the clip's numbers and the shore drawn after it
        // was cut to the water tiles' squares; clipped or not, it draws each pixel once by depth instead.
        // The rest of the ground lies at other depths, some behind the water: it no longer tests the depth (it
        // writes none, and nothing else of the ground does).
        internal static bool _waterOnce = true;
        private static void DrawOnceByDepth(Material m, float comp)
        {
            if (!_waterOnce) return;
            if (comp == CompAlways) { if (m.HasProperty("_ZTestComp")) m.SetFloat("_ZTestComp", CompAlways); return; }
            if (m.HasProperty("_StencilOp")) m.SetFloat("_StencilOp", OpKeep);
            if (comp != CompEqual) m.SetFloat("_StencilComp", CompAlways);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 1f);
            if (m.HasProperty("_ZTestComp")) m.SetFloat("_ZTestComp", CompLess);
        }

        private static float Prop(Material m, string name) => m.HasProperty(name) ? m.GetFloat(name) : 0f;

        // A material's stencil and depth state as the game gave it.
        private static void RestoreStencil((Material m, float refValue, float comp, float op, float zWrite, float zTest) t, Material on = null)
        {
            var m = on ?? t.m;
            m.SetFloat("_StencilRef", t.refValue); m.SetFloat("_StencilComp", t.comp);
            if (m.HasProperty("_StencilOp")) m.SetFloat("_StencilOp", t.op);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", t.zWrite);
            if (m.HasProperty("_ZTestComp")) m.SetFloat("_ZTestComp", t.zTest);
        }

        private static void StencilOff()
        {
            foreach (var (_, t) in StencilTouched)
                if (Alive(t.m)) RestoreStencil(t);
            StencilTouched.Clear();
            StencilApplied.Clear();
            foreach (var w in StencilWriters.Values) DropWriter(w);
            StencilWriters.Clear();
            StencilRefOf.Clear();
            _stencilNote = "off";
        }

        /// <summary>Console "stencil [0|1]": the ground clipped to each map's rectangle.</summary>
        internal static void StencilCommand(string[] a, System.Text.StringBuilder sb)
        {
            if (a.Length > 2 && a[1] == "water")
            {
                // "stencil water 0|1": the water drawn once per pixel by depth under the clip.
                _waterOnce = a[2] == "1"; StencilOff(); _culledSignature = int.MinValue;
                sb.AppendLine($"water once {_waterOnce}");
                return;
            }
            if (a.Length > 2 && a[1] == "base")
            {
                // "stencil base 0|1": each map's own background colour under its ground.
                _ownBase = a[2] == "1"; StencilOff(); _culledSignature = int.MinValue;
                sb.AppendLine($"own colour under each map's ground {_ownBase}");
                return;
            }
            if (a.Length > 1 && a[1] == "share")
            {
                // "stencil share [0|1] [band]": the undrawn squares shared out among the maps beside them.
                if (a.Length > 2) _stencilShare = a[2] != "0";
                if (a.Length > 3) _shareNear = float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                foreach (var w in StencilWriters.Values) w.Shape = 0;
                _culledSignature = int.MinValue;
                sb.AppendLine($"undrawn squares shared out {_stencilShare}, band {_shareNear:0}; claims cut so far {SharesCut}");
                return;
            }
            if (a.Length > 1 && a[1] == "dump")
            {
                // "stencil dump": the ground materials the clip touched, with the stencil state they came with.
                var props = new[] { "_StencilOp", "_ZWrite", "_ZTestComp" };
                foreach (var t in StencilTouched.Values)
                {
                    if (!Alive(t.m)) continue;
                    var extra = string.Join(" ", props.Where(n => t.m.HasProperty(n)).Select(n => $"{n.Substring(1)} {t.m.GetFloat(n):0}"));
                    sb.AppendLine($"{t.m.name} q {t.m.renderQueue} ref {t.refValue:0} comp {t.comp:0} now {t.m.GetFloat("_StencilRef"):0}/{t.m.GetFloat("_StencilComp"):0} {extra} kw {string.Join(",", t.m.shaderKeywords)}");
                }
                // The depth of each ground submesh, water or not.
                foreach (var mr in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                {
                    var mf = mr.GetComponent<MeshFilter>(); var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null || !mesh.isReadable) continue;
                    var mats = mr.sharedMaterials; var verts = mesh.vertices; int nv = verts.Length;
                    for (int sm = 0; sm < mesh.subMeshCount && sm < mats.Length; sm++)
                    {
                        var m = mats[sm]; if (m == null || !StencilTouched.TryGetValue(m.Pointer, out var t)) continue;
                        var idx = mesh.GetIndices(sm); int ni = idx.Length; float lo = float.MaxValue, hi = float.MinValue;
                        for (int k = 0; k < ni; k++) { float z = verts[idx[k]].z; if (z < lo) lo = z; if (z > hi) hi = z; }
                        sb.AppendLine($"z {mr.name} sub {sm} {(t.comp != CompAlways ? "water" : "ground")} {lo:0.###}..{hi:0.###} root z {mr.transform.position.z:0.###}");
                    }
                }
                return;
            }
            if (a.Length > 2 && a[1] == "seam")
            {
                // "stencil seam <side width|0> [top width]": the wandering border between maps that are no neighbours.
                float across = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                _seamWander = across > 0;
                if (across > 0) { _seamAcross = across; if (a.Length > 3) _seamAlong = float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture); }
                _culledSignature = int.MinValue;
                sb.AppendLine($"seam {_seamWander} side {_seamAcross} top {_seamAlong}");
                return;
            }
            if (a.Length > 1 && a[1] == "seam")
            {
                sb.AppendLine($"seam {_seamWander} side {_seamAcross} top {_seamAlong}: {SeamsNamed.Count} edges wander");
                foreach (var line in SeamsNamed) sb.AppendLine("  " + line);
                return;
            }
            if (a.Length > 1 && a[1] != "feather") { _stencilClip = a[1] == "1"; _culledSignature = int.MinValue; if (!_stencilClip) StencilOff(); }
            if (a.Length > 2 && a[1] == "feather")
            {
                // "stencil feather <width|0>": the dithered band on each shared edge.
                float wdt = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                _stencilFeather = wdt > 0; if (wdt > 0) _featherWidth = wdt;
                _stencilClip = true; StencilOff(); _culledSignature = int.MinValue;
            }
            else if (a.Length > 2) _stencilOverlayAlpha = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
            sb.AppendLine($"feather {_stencilFeather} width {_featherWidth}; seam {_seamWander} side {_seamAcross} top {_seamAlong}, {SeamsWandering} edges; stencil clip {_stencilClip}, overlays under {_stencilOverlayAlpha} hidden: {_stencilNote}");
        }
    }
}
