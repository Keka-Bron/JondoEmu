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
        private const float FeatherSolid = 0.9f;
        private const float FaintOverlaySize = 500f;
        private const float FaintShape = 0.1f;          // a shaped overlay this faint is cut at the edge, not hidden   // a faint piece past its own map is hidden from this size
        private static float _lightWidth = 1000f;    // a foreground piece wider than this is a light overlay
        private static float _veilWidth = 1500f;     // a standing piece wider than this is a veil over the whole map
        private static float _quadSize = 600f;       // a foreground piece that is one plain quad this long is a light layer
        private static bool _lightOnCentre = true;          // also hide the centre map's own light overlays
        internal static bool _hideFrames = true;
        internal static float _frameReach = 60f;     // a foreground piece reaching this far past its map frames the screen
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
            public readonly Dictionary<int, float> Cover = new Dictionary<int, float>();    // per piece, the share of its box that is painted at all
            public readonly Dictionary<int, float> Alpha = new Dictionary<int, float>();    // per piece, how solid (measured when asked)
            public Vector2[] Uv;                // the whole mesh's, never the collapsed ones
            public Color[] Cols;
            public bool ColsRead;
            public HashSet<int> Hidden;         // the pieces collapsed in the mesh now
            public Dictionary<int, (float x0, float y0, float x1, float y1)> Trims;    // the ground pieces cut to their map now
            public long RuleSig;                // what the rules saw around this layer the last time they ran on it
            public long[] SigParts;             // the signature's running hash after its head, near maps, faint pieces, stretches below
            public long WhySig;
            public long[] PartsNow;
            public List<(long id, long code)> NearNow, NearPrev;   // console "nearwhy": the near maps at the last ruling
            public bool RuleDone;
            // The boxes' extent, kept while the boxes stand where they were read (same offset, same count).
            public bool ExtentSet;
            public float Ex0, Ey0, Ex1, Ey1, ExOffX, ExOffY;
            public int ExCount;
        }
        private static readonly Dictionary<IntPtr, MeshPieces> PieceCache = new Dictionary<IntPtr, MeshPieces>();
        public static int PiecesRead;
        public static double ReadMs;
        public static (double ms, int subs, int verts, int idx) SlowestRead;

        internal static readonly List<string> PieceMisses = new List<string>();
        internal static int _maxSubs;
        private static MeshPieces PiecesOf(Mesh mesh)
        {
            IntPtr key = mesh.Pointer;
            int id = mesh.GetInstanceID(), count = mesh.vertexCount;
            if (PieceCache.TryGetValue(key, out var p))
            {
                if (p.Id == id && p.VertexCount == count) return p;
                Touched.Remove(key); Original.Remove(key); OriginalUv.Remove(key);     // another mesh at a used address
            }
            long tRead = Clock();
            PieceMisses.Add($"{(PieceCache.TryGetValue(key, out var was) ? $"changed (id {was.Id}->{id}, vertices {was.VertexCount}->{count})" : "new")} {count}v");
            if (PieceMisses.Count > 12) PieceMisses.RemoveAt(0);
            p = new MeshPieces { Id = id, VertexCount = count };
            var verts = Original.TryGetValue(key, out var whole) ? whole : GetVertices(mesh);
            Spend("pieces.verts", tRead); long tIdx = Clock();
            p.Off = Baked.TryGetValue(key, out var baked) ? baked.off : default(Vector3);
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
            Spend("pieces.io", tRead); Spend("pieces.idx", tIdx); long tCalc = Clock();
            if (subs > _maxSubs) _maxSubs = subs;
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
            Spend("pieces.calc", tCalc);
            PieceCache[key] = p;
            PiecesRead++;
            double ms = (Clock() - tRead) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ReadMs += ms;
            if (ms > SlowestRead.ms) SlowestRead = (ms, subs, verts.Length, p.Tris.Length);
            return p;
        }

        // The map the player steps onto was drawn a moment ago as a neighbour, read already: the client's own load
        // of it brings the same meshes again, and reading them (some 18 ms in the step's frame) is skipped by
        // taking the neighbour's reading, moved by the difference of their baked offsets.
        private static readonly Dictionary<(long map, string layer, int verts), MeshPieces> Twins = new Dictionary<(long, string, int), MeshPieces>();
        public static int TwinsUsed;

        /// <summary>
        /// The client's own load of a map keeps its decor in other ranges than the copy that stood for it (the mod
        /// splits the copy's by cell), so the copy's reading cannot be taken whole. The vertices are the same ones
        /// in the same order, though, and what was measured of each piece's picture holds for the same piece: without
        /// it the map's big translucent pieces (a forest's shade over the ground) were measured again, and drawn
        /// whole for the three frames the reading took - a flash of shade at every step into the map.
        /// </summary>
        public static int MeasuresCarried;
        private static void CarryMeasures(MeshPieces t, MeshPieces p)
        {
            if (t.Comp == null || p.Comp == null || t.VertexCount != p.VertexCount || t.Comp.Length != p.Comp.Length) return;
            if (t.Alpha.Count == 0 && t.Cover.Count == 0) return;
            var seen = new HashSet<int>();
            for (int v = 0; v < p.Comp.Length; v++)
            {
                int c = p.Comp[v];
                if (!seen.Add(c)) continue;
                int tc = t.Comp[v];
                if (!p.Sizes.TryGetValue(c, out int n) || !t.Sizes.TryGetValue(tc, out int tn) || n != tn) continue;
                if (!p.Boxes.TryGetValue(c, out var b) || !t.Boxes.TryGetValue(tc, out var tb)) continue;
                if (Math.Abs((b.x1 - b.x0) - (tb.x1 - tb.x0)) > 1f || Math.Abs((b.y1 - b.y0) - (tb.y1 - tb.y0)) > 1f) continue;
                if (t.Alpha.TryGetValue(tc, out float solid)) { p.Alpha[c] = solid; MeasuresCarried++; }
                if (t.Cover.TryGetValue(tc, out float cover)) p.Cover[c] = cover;
            }
        }

        /// <summary>The readings of maps that are not drawn now go; all of them only if that is not enough.</summary>
        public static int TwinsTrimmed;
        private static void TrimTwins()
        {
            var gone = Twins.Keys.Where(k => k.map != _centerId && k.map != _handoffId && k.map != _shadowId && !ByMap.ContainsKey(k.map)).ToList();
            foreach (var k in gone) Twins.Remove(k);
            TwinsTrimmed += gone.Count;
            if (Twins.Count > 2000) Twins.Clear();
        }

        private static bool SameShape(MeshPieces t, Mesh mesh)
        {
            int subs = mesh.subMeshCount;
            if (t.IndexStart == null || subs != t.IndexStart.Length) return false;
            for (int k = 0; k < subs; k++)
            {
                var d = mesh.GetSubMesh(k);
                if (d.indexStart != t.IndexStart[k] || d.indexCount != t.SubStart[k + 1] - t.SubStart[k]) return false;
            }
            return true;
        }

        private static MeshPieces TwinFor(MeshPieces t, Mesh mesh)
        {
            IntPtr key = mesh.Pointer;
            Touched.Remove(key); Original.Remove(key); OriginalUv.Remove(key);
            var p = new MeshPieces { Id = mesh.GetInstanceID(), VertexCount = t.VertexCount, Tris = t.Tris, SubStart = t.SubStart, IndexStart = t.IndexStart,
                                     Comp = t.Comp, Uv = t.Uv, Cols = t.Cols, ColsRead = t.ColsRead };
            p.Off = Baked.TryGetValue(key, out var baked) ? baked.off : default(Vector3);
            float dx = p.Off.x - t.Off.x, dy = p.Off.y - t.Off.y;
            foreach (var (c, b) in t.Boxes) p.Boxes[c] = (b.x0 + dx, b.y0 + dy, b.x1 + dx, b.y1 + dy);
            foreach (var (c, n) in t.Sizes) p.Sizes[c] = n;
            foreach (var (c, n) in t.First) p.First[c] = n;
            foreach (var (c, v) in t.Cover) p.Cover[c] = v;
            foreach (var (c, v) in t.Alpha) p.Alpha[c] = v;
            PieceCache[key] = p;
            return p;
        }

        private sealed class LayerPieces
        {
            public int Map;
            public MeshFilter Mf;
            public Mesh Mesh;
            public MeshPieces P;
            public bool Sortable, Foreground, Background;
            public Dictionary<int, (float x0, float y0, float x1, float y1)> Groups;     // the pieces' boxes in the world
            public float AtX, AtY;          // where the layer's object stands: Groups are the boxes moved by it
            public readonly Dictionary<int, float> Cuts = new Dictionary<int, float>();     // tall pieces that end at a height
        }

        /// <summary>Whether the stencil leaves this piece's material unclipped (its submesh's material).</summary>
        private static bool UnclippedPiece(LayerPieces l, int c, ref Material[] mats)
        {
            if (StencilUnclipped.Count == 0 || !l.P.First.TryGetValue(c, out int first) || l.P.SubStart == null) return false;
            if (mats == null) { var rend = l.Mf.GetComponent<MeshRenderer>(); mats = rend != null ? WholeMaterials(rend) : new Material[0]; }
            int sub = 0;
            while (sub + 1 < l.P.SubStart.Length && l.P.SubStart[sub + 1] <= first) sub++;
            return sub < mats.Length && mats[sub] != null && StencilUnclipped.Contains(mats[sub].Pointer);
        }

        private static bool SameBox((float x0, float y0, float x1, float y1) a, (float x0, float y0, float x1, float y1) b) =>
            Math.Abs(a.x0 - b.x0) <= 8f && Math.Abs(a.x1 - b.x1) <= 8f && Math.Abs(a.y1 - b.y1) <= 8f;

        /// <summary>
        /// Boxes of many maps by their left edge, 16 units a bucket: a box the same as another (SameBox: left edges
        /// within 8) is in one of two buckets. The rules asked "does another map draw this very piece" of every
        /// standing piece against every other map's pieces (O(n^2), the 4-8 ms passes).
        /// </summary>
        private sealed class BoxIndex
        {
            private readonly Dictionary<int, List<(int map, (float x0, float y0, float x1, float y1) b)>> _by =
                new Dictionary<int, List<(int, (float, float, float, float))>>();
            private static int Key(float x) => (int)Math.Floor(x / 16f);
            /// <summary>Emptied for the next build, its lists kept (no garbage); all of it goes past a size.</summary>
            public void Reset()
            {
                if (_by.Count > 20000) { _by.Clear(); return; }
                foreach (var l in _by.Values) l.Clear();
            }
            public void Add(int map, (float x0, float y0, float x1, float y1) b)
            {
                int k = Key(b.x0);
                if (!_by.TryGetValue(k, out var l)) _by[k] = l = new List<(int, (float, float, float, float))>();
                l.Add((map, b));
            }
            /// <summary>A box of the given map the same as b.</summary>
            public bool Any(int map, (float x0, float y0, float x1, float y1) b)
            {
                for (int k = Key(b.x0 - 8f), k1 = Key(b.x0 + 8f); k <= k1; k++)
                    if (_by.TryGetValue(k, out var l))
                        foreach (var (m, s) in l) if (m == map && SameBox(s, b)) return true;
                return false;
            }
            /// <summary>A box of another map the same as b (and within that map's rectangle, when given).</summary>
            public bool AnyOther(int map, (float x0, float y0, float x1, float y1) b, List<Box> rects)
            {
                for (int k = Key(b.x0 - 8f), k1 = Key(b.x0 + 8f); k <= k1; k++)
                    if (_by.TryGetValue(k, out var l))
                        foreach (var (m, s) in l)
                            if (m != map && SameBox(s, b) && (rects == null || rects[m].Overlaps(new Box(b.x0, b.y0, b.x1, b.y1)))) return true;
                return false;
            }
        }
        private static BoxIndex SketchIndex(List<List<(float x0, float y0, float x1, float y1)>> sketches)
        {
            var x = new BoxIndex();
            for (int i = 0; i < sketches.Count; i++) foreach (var b in sketches[i]) x.Add(i, b);
            return x;
        }
        private static BoxIndex StandingIndex(List<LayerPieces> standing)
        {
            var x = new BoxIndex();
            foreach (var o in standing) foreach (var b in o.Groups.Values) x.Add(o.Map, b);
            return x;
        }
        // One ground index, emptied and filled again: a new one at each cull put every ground piece of every drawn map
        // (tens of thousands) into new lists, garbage and time in the frame after each step (2-6 ms).
        private static readonly BoxIndex SharedGroundIndex = new BoxIndex();
        private static BoxIndex GroundIndex(List<LayerPieces> layers)
        {
            long t = Clock();
            var x = SharedGroundIndex;
            x.Reset();
            foreach (var o in layers) if (o.Background) foreach (var b in o.Groups.Values) x.Add(o.Map, b);
            Spend("ovl.groundidx", t);
            return x;
        }

        /// <summary>What a cull read, kept for the pass that goes on with what it put off.</summary>
        private sealed class CullRead
        {
            public int Ring; public IntPtr Main; public bool CentreOnly;
            public List<(MapRenderer r, Vector3 origin, bool centre)> Maps; public List<Box> Rects; public List<LayerPieces> Layers;
            public List<List<(float x0, float y0, float x1, float y1)>> Sketches; public List<List<(float x0, float x1)>> Below;
            public bool[] FullGround; public BoxIndex Standing, Ground;
        }
        private static CullRead _lastRead;
        public static int ReadsReused;
        internal static bool _tallNotesWanted;

        private static Box OwnRect(Vector3 origin) =>
            new Box(origin.x - 602f, origin.y + GridCentreY - 430f, origin.x + 602f, origin.y + GridCentreY + 430f);

        /// <summary>A map's rectangle in plain managed code: UnityEngine.Rect's members go through the IL2CPP
        /// bridge on every call, and the rules ask hundreds of thousands of them at each new neighbour.</summary>
        internal readonly struct Box
        {
            public readonly float xMin, yMin, xMax, yMax;
            public Box(float x0, float y0, float x1, float y1) { xMin = x0; yMin = y0; xMax = x1; yMax = y1; }
            public float x => xMin;
            public float y => yMin;
            public bool Contains(float px, float py) => px >= xMin && px < xMax && py >= yMin && py < yMax;
            public bool Contains(Vector2 v) => Contains(v.x, v.y);
            public bool Overlaps(Box o) => o.xMax > xMin && o.xMin < xMax && o.yMax > yMin && o.yMin < yMax;
        }

        /// <summary>Re-applies the rules when the set of drawn maps changed (a neighbour was placed).</summary>
        private static void CullIfChanged(MapRenderer main)
        {
            // The same map loaded again (a teleport to it, the end of a fight) brings new meshes under the same id.
            if (ShowLater.Count > 0 && _frame - _placedFrame > 20) { ShowsForced++; ShowPlacedLater(); }     // never kept out of sight for long
            var centre = CullCentre(main);
            int sig = unchecked(((_ringVersion * 31 + (int)(main.dfkf & 0xFFFF)) * 7919 + _mainResetFrame) * 3 + (centre == main ? 0 : 1));
            if (sig == _culledSignature && !_cullAgain) return;
            // A recentre keeps every map's pieces as they were, moved by one map: the picture holds, and the cull
            // waits for the next frame instead of adding its time to the recentre's.
            // The client's new map, shown in place of its stand-in this very frame, comes in neither cut to its
            // rectangle nor set for the stencil: drawn so, its margins took the stencil over the neighbours (their
            // ground black for a frame) and its overlays showed whole for two more. It is culled whole at once.
            bool handoff = _handoffFrame == _frame;
            if (_recentredFrame == _frame && !handoff) return;
            // A neighbour placed this frame is cut, and shown, in the next one.
            if (_placedFrame == _frame && !handoff) return;
            if (_cutWaitsForPreload && _clientHeavyFrame == _frame && !handoff) { CutsAfterPreload++; return; }
            if (_heavyMs > 0 && (_frameEarlyMs > _heavyMs || _walkOnFrame == _frame) && !handoff && _cullUrgentFrame != _frame && _cullWaited < _cullWaitMost) { _cullWaited++; CullsWaitedHeavy++; return; }
            _cullWaited = 0;
            _cullReason = sig != _culledSignature ? (_ringVersion != _histRing ? "ring" : "sig") : "again";
            _histRing = _ringVersion;
            _culledSignature = sig;
            long t0 = Clock();
            // The new centre map is cut whole at once (its layers never wait for the budget); the maps round it,
            // whose answers changed only because the map left is gone for a while, go on in the next frames:
            // culling all of them in the step's frame took some 33 ms on top of the recentre.
            float budget = _cullBudgetMs;
            if (handoff) _cullBudgetMs = 2f;
            if (centre != main) { ShadowCentreCuts++; if (_trace) TraceMain("cut the shadow as the current map"); }
            _cullCentreOnly = centre != main;
            // While the client's new map is kept out of sight (the stand-in draws it until the client has ordered
            // its decor, two or three frames), its layers take the budget like the others': ruled whole in the frame
            // after the step, they made it 25-48 ms. The handoff's cull rules whatever is left, whole, as before.
            _centreMayWait = _centreWaits && !handoff && HeldLayers.Count > 0 && centre == main;
            if (_centreMayWait) CentreCullsSpread++;
            try { Cull(centre, null); } finally { _cullBudgetMs = budget; _cullCentreOnly = false; _centreMayWait = false; }
            // A map placed comes into sight with its rules, when the cull that takes it in has ruled every layer.
            // Shown before the cull, a cull cut short by its budget left the map drawn whole for the frames it
            // took to finish: its lights and shades over the houses, its margins over the maps round it.
            if (!_cullAgain) ShowPlacedLater(); else if (ShowLater.Count > 0) ShowsHeld++;
            Spend("cull", t0);
            t0 = Clock();
            Scenery(main);
            OverlayOrders();
            Spend("scenery", t0);
        }

        // Pieces a map hides as haze (measured clear on its own picture), by map, relative to the map: a map beside it
        // that drew the very same piece hid its own copy as margin ("its base stands in another drawn map") and the
        // piece was drawn nowhere. Grobe's cliffs are clear in the map they stand in and solid in the maps beside it.
        // Kept by map id, not by renderer: the client's own map and the mod's copy of it draw the same picture, and
        // a list that started empty at each step into the next map changed the signature of every layer round it.
        private static readonly Dictionary<long, List<(float x0, float y0, float x1, float y1)>> FaintPieces =
            new Dictionary<long, List<(float, float, float, float)>>();
        public static int MarginsKept, FaintNoted, OrphanMargins;
        internal static bool _orphanMargins = true, _phantomMargins = true;

        /// <summary>The standing pieces of the drawn maps by squares of 128 units (veils, wider than a map, left out).</summary>
        private sealed class AreaGrid
        {
            private const float Cell = 128f, Biggest = 1200f;
            private readonly Dictionary<long, List<(int map, (float x0, float y0, float x1, float y1) b)>> _at =
                new Dictionary<long, List<(int, (float, float, float, float))>>();
            private static long Key(int gx, int gy) => ((long)gx << 32) ^ (uint)gy;
            public void Reset()
            {
                if (_at.Count > 50000) { _at.Clear(); return; }
                foreach (var l in _at.Values) l.Clear();
            }
            public void Add(int map, (float x0, float y0, float x1, float y1) b)
            {
                if (b.x1 - b.x0 > Biggest || b.y1 - b.y0 > Biggest) return;
                for (int gx = (int)Math.Floor(b.x0 / Cell); gx <= (int)Math.Floor(b.x1 / Cell); gx++)
                    for (int gy = (int)Math.Floor(b.y0 / Cell); gy <= (int)Math.Floor(b.y1 / Cell); gy++)
                    {
                        long k = Key(gx, gy);
                        if (!_at.TryGetValue(k, out var l)) _at[k] = l = new List<(int, (float, float, float, float))>();
                        l.Add((map, b));
                    }
            }
            /// <summary>Does a piece of the map cover most of b, or does a fair-sized piece of it lie mostly within b?</summary>
            public bool Covered(int map, (float x0, float y0, float x1, float y1) b)
            {
                float area = Math.Max(1f, (b.x1 - b.x0) * (b.y1 - b.y0));
                for (int gx = (int)Math.Floor(b.x0 / Cell); gx <= (int)Math.Floor(b.x1 / Cell); gx++)
                    for (int gy = (int)Math.Floor(b.y0 / Cell); gy <= (int)Math.Floor(b.y1 / Cell); gy++)
                        if (_at.TryGetValue(Key(gx, gy), out var l))
                            foreach (var (m, o) in l)
                            {
                                if (m != map) continue;
                                float w = Math.Min(b.x1, o.x1) - Math.Max(b.x0, o.x0), h = Math.Min(b.y1, o.y1) - Math.Max(b.y0, o.y0);
                                if (w <= 0f || h <= 0f) continue;
                                float inter = w * h, oa = Math.Max(1f, (o.x1 - o.x0) * (o.y1 - o.y0));
                                if (inter >= 0.5f * area || (inter >= 0.5f * oa && oa >= 0.3f * area)) return true;
                            }
                return false;
            }
        }
        private static (float x0, float y0, float x1, float y1) b0OfGroup(Dictionary<int, (float x0, float y0, float x1, float y1)> groups, int c) => groups[c];

        private static void NoteFaint((MapRenderer r, Vector3 origin, bool centre) m, (float x0, float y0, float x1, float y1) b)
        {
            if (m.r.dfkf == 0) return;
            var rel = (b.x0 - m.origin.x, b.y0 - m.origin.y, b.x1 - m.origin.x, b.y1 - m.origin.y);
            if (!FaintPieces.TryGetValue(m.r.dfkf, out var list)) FaintPieces[m.r.dfkf] = list = new List<(float, float, float, float)>();
            foreach (var x in list) if (SameBox(x, rel)) return;
            list.Add(rel); FaintNoted++;
        }

        private static bool IsFaint((MapRenderer r, Vector3 origin, bool centre) m, (float x0, float y0, float x1, float y1) b)
        {
            if (!FaintPieces.TryGetValue(m.r.dfkf, out var list)) return false;
            var rel = (b.x0 - m.origin.x, b.y0 - m.origin.y, b.x1 - m.origin.x, b.y1 - m.origin.y);
            foreach (var x in list) if (SameBox(x, rel)) return true;
            return false;
        }

        /// <summary>
        /// A piece of map i based in map baseMap, which has the very same piece but clear: does map i draw it? The
        /// first map (the current one first) that has it solid draws it; the others hide theirs as before.
        /// </summary>
        // The two indexes of every standing and overlay piece drawn, for the margin rule. Built anew at each cull, and
        // a cull runs at nearly every frame of a walk, they made 5 GB of garbage in 40 s of walking (125 MB a second,
        // collected in stops of the main thread). Kept while the layers are the same, emptied and refilled otherwise.
        private static BoxIndex _marginAll;
        private static AreaGrid _marginGrid;
        private static long _marginAllSig = long.MinValue, _marginGridSig = long.MinValue;
        public static int MarginIndexBuilt, MarginIndexKept;
        internal static bool _marginReuse = true;     // console "marginidx 0" builds them at each cull, as before
        // The layers by their meshes, boxes and places: a box moves only with its layer (baked offset, object place),
        // and a layer read anew comes with a new box table.
        private static long LayersSignature(List<LayerPieces> layers)
        {
            unchecked
            {
                long h = -3750763034362895579L;
                foreach (var o in layers)
                {
                    if (o.Background) continue;
                    h = (h ^ o.Map) * 1099511628211L;
                    h = (h ^ (long)o.Mesh.Pointer) * 1099511628211L;
                    h = (h ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o.Groups)) * 1099511628211L;
                    h = (h ^ o.Groups.Count) * 1099511628211L;
                    h = (h ^ (long)Math.Round(o.AtX * 16f)) * 1099511628211L;
                    h = (h ^ (long)Math.Round(o.AtY * 16f)) * 1099511628211L;
                    h = (h ^ (long)Math.Round(o.P.Off.x * 16f)) * 1099511628211L;
                    h = (h ^ (long)Math.Round(o.P.Off.y * 16f)) * 1099511628211L;
                }
                return h;
            }
        }
        private static BoxIndex MarginAll(List<LayerPieces> layers)
        {
            long sig = LayersSignature(layers);
            if (_marginAll != null && sig == _marginAllSig && _marginReuse) { MarginIndexKept++; return _marginAll; }
            if (_marginAll == null || !_marginReuse) _marginAll = new BoxIndex(); else _marginAll.Reset();
            foreach (var o in layers) if (!o.Background) foreach (var g in o.Groups.Values) _marginAll.Add(o.Map, g);
            _marginAllSig = sig; MarginIndexBuilt++;
            return _marginAll;
        }
        private static AreaGrid MarginGrid(List<LayerPieces> layers)
        {
            long sig = LayersSignature(layers);
            if (_marginGrid != null && sig == _marginGridSig && _marginReuse) { MarginIndexKept++; return _marginGrid; }
            if (_marginGrid == null || !_marginReuse) _marginGrid = new AreaGrid(); else _marginGrid.Reset();
            foreach (var o in layers) if (!o.Background) foreach (var g in o.Groups.Values) _marginGrid.Add(o.Map, g);
            _marginGridSig = sig; MarginIndexBuilt++;
            return _marginGrid;
        }

        private static bool DrawnByNoOther(int i, int baseMap, int c, (float x0, float y0, float x1, float y1) b,
            List<(MapRenderer r, Vector3 origin, bool centre)> maps, List<LayerPieces> layers, ref BoxIndex all, ref AreaGrid grid)
        {
            if (all == null) all = MarginAll(layers);
            if (!IsFaint(maps[baseMap], b))
            {
                // Nothing of the map where its base stands is there at all (no copy, no sketch of its own): hidden
                // here, the piece was drawn by no map. A tree of Astrub stood in front of a house while its map was
                // the current one and went at the step into the next map, whose picture does not have it.
                if (!_orphanMargins || all.Any(baseMap, b)) return false;
                if (grid == null) grid = MarginGrid(layers);
                if (grid.Covered(baseMap, b)) return false;
                OrphanMargins++;
            }
            for (int m = 0; m < i; m++)
                if (m != baseMap && all.Any(m, b) && !IsFaint(maps[m], b)) return false;
            return true;
        }

        // RuleSignature runs for every layer at each cull: its lists are kept, and nothing in it is a lambda (a lambda
        // over its locals put them, and the hash, on the heap at each call: 400 MB of garbage in 40 s of walking).
        private static readonly List<long> SigNear = new List<long>(), SigBelow = new List<long>();
        private static readonly List<(long id, long code)> SigNearIds = new List<(long, long)>();
        internal static bool _nearWhy;
        // Console "nearwhy": a near-maps change, by kind: a map came, a map went, a map stands elsewhere, its whole
        // ground flipped, the main map's own entry (any kind), nothing seen (the list was equal).
        internal static readonly int[] NearWhy = new int[6];
        internal static readonly Dictionary<string, int> NearWhyMaps = new Dictionary<string, int>();
        private static readonly List<(int c, float at)> SigCuts = new List<(int, float)>();
        private static readonly Comparison<(int c, float at)> ByPiece = (a, b) => a.c.CompareTo(b.c);
        private static readonly List<int> FirstPiece = new List<int>(1);
        // A stretch cut under the map that shares at least `least` of [x0, x1].
        private static bool UnderCut(List<(float x0, float x1)> stretches, float x0, float x1, float least)
        {
            foreach (var st in stretches) if (Math.Min(x1, st.x1) - Math.Max(x0, st.x0) >= least) return true;
            return false;
        }
        private static long RuleSignature(LayerPieces l, int i, List<(MapRenderer r, Vector3 origin, bool centre)> maps, List<Box> rects,
                                          List<List<(float x0, float x1)>> below, bool centre, bool[] fullGround)
        {
            unchecked
            {
                long h = 17;
                void Add(long v) => h = h * 1000003 + v;
                var o = maps[i].origin;
                Add(_cropTall ? 1 : 0); Add(_trimGround ? 1 : 0); Add(_stencilClip ? 1 : 0); Add(_featherBackdrops ? 1 : 0); Add((long)_featherBand); Add((long)Math.Round(_stencilOverlayAlpha * 100)); Add(_fadeTall ? 1 : 0); Add(_lightOnCentre ? 1 : 0); Add(centre ? 1 : 0);
                Add((long)Math.Round(_tallRise)); Add((long)Math.Round(_overlayAlpha * 100)); Add((long)Math.Round(_overlaySize)); Add(_fadeTall && _behindAlpha >= 0.999f ? 1 : 0); Add(_whyEpoch);
                Add(_orphanMargins ? 1 : 0); Add(_groundFade ? (long)Math.Round(_groundFadeBand) : 0); Add(_groundFadeOpaque ? 1 : 0); Add((long)Math.Round(WholeMapPiece * 100)); Add(_fadeUnder ? 1 : 0); Add((long)Math.Round(_lightWidth)); Add((long)Math.Round(_veilWidth)); Add((long)Math.Round(_quadSize)); Add(StencilUnclippedVersion);
                Add(_featherOverlays ? 1 : 0); Add(_hideFrames ? (long)_frameReach : -1); Add((long)Math.Round(_overlayBand)); Add((long)Math.Round(_overlayFeatherMax * 100)); Add((long)Math.Round(_overlayFeatherSize)); Add((long)Math.Round(_tallLightAlpha * 100));
                // The maps this layer's pieces reach, where they stand from this one (sorted: the order of the
                // list changes). A map farther away than every piece of the layer cannot change its answer.
                // The extent of every piece, read once per placing of the boxes: the loop over each piece of
                // every layer at each cull took up to 4 ms.
                SigParts[0] = h;
                var p = l.P;
                if (!p.ExtentSet || p.ExOffX != p.Off.x || p.ExOffY != p.Off.y || p.ExCount != p.Boxes.Count)
                {
                    float a0 = float.MaxValue, b0 = float.MaxValue, a1 = float.MinValue, b1 = float.MinValue;
                    foreach (var b in p.Boxes.Values)
                    {
                        if (b.x0 < a0) a0 = b.x0; if (b.y0 < b0) b0 = b.y0;
                        if (b.x1 > a1) a1 = b.x1; if (b.y1 > b1) b1 = b.y1;
                    }
                    p.Ex0 = a0; p.Ey0 = b0; p.Ex1 = a1; p.Ey1 = b1; p.ExOffX = p.Off.x; p.ExOffY = p.Off.y; p.ExCount = p.Boxes.Count; p.ExtentSet = true;
                }
                float x0 = p.Ex0 + l.AtX, y0 = p.Ey0 + l.AtY, x1 = p.Ex1 + l.AtX, y1 = p.Ey1 + l.AtY;
                var reach = new Box(Math.Min(x0, rects[i].xMin) - 16f, Math.Min(y0, rects[i].yMin) - 16f,
                                            Math.Max(x1, rects[i].xMax) + 16f, Math.Max(y1, rects[i].yMax) + 16f);
                var near = SigNear;
                near.Clear();
                SigNearIds.Clear();
                for (int j = 0; j < rects.Count; j++)
                {
                    if (j == i || !rects[j].Overlaps(reach)) continue;
                    float dx = rects[j].x - rects[i].x, dy = rects[j].y - rects[i].y;
                    near.Add((((long)Math.Round(dx / 4f) << 20) ^ (long)Math.Round(dy / 4f)) * 2 + (fullGround[j] ? 1 : 0));
                    if (_nearWhy) SigNearIds.Add((maps[j].r.dfkf, near[near.Count - 1]));
                }
                // The map just left, drawn by its ghost, counts as the drawn map it was: the layers round it keep
                // their answer while it is away and when its copy comes.
                if (_phantom && _phantomRect.Overlaps(reach))
                {
                    float dx = _phantomRect.x - rects[i].x, dy = _phantomRect.y - rects[i].y;
                    near.Add((((long)Math.Round(dx / 4f) << 20) ^ (long)Math.Round(dy / 4f)) * 2 + (_phantomFull ? 1 : 0));
                    if (_nearWhy) SigNearIds.Add((-1, near[near.Count - 1]));
                }
                near.Sort();
                foreach (var n in near) Add(n);
                SigParts[1] = h;
                // The faint pieces of the maps round it that lie in the layer's reach (IsFaint matches a piece's very
                // box): a map's list grows while its own layers are ruled, a few each frame, and its whole count here
                // ruled every layer round it again at each new one (3138 of 6545 signature changes over four steps).
                // Summed, so the maps' order in the list does not count.
                long faintSum = 0;
                for (int j = 0; j < rects.Count; j++)
                {
                    if (j == i || !rects[j].Overlaps(reach) || !FaintPieces.TryGetValue(maps[j].r.dfkf, out var faint)) continue;
                    float ox = maps[j].origin.x, oy = maps[j].origin.y;
                    int n = 0;
                    foreach (var f in faint)
                        if (f.x1 + ox > reach.xMin && f.x0 + ox < reach.xMax && f.y1 + oy > reach.yMin && f.y0 + oy < reach.yMax) n++;
                    if (n == 0) continue;
                    float dx = rects[j].x - rects[i].x, dy = rects[j].y - rects[i].y;
                    faintSum += ((((long)Math.Round(dx / 4f) << 20) ^ (long)Math.Round(dy / 4f)) * 1000003 + n) * 2654435761L;
                }
                Add(faintSum);
                Add(-1);
                SigParts[2] = h;
                SigBelow.Clear();
                foreach (var st in below[i]) SigBelow.Add(((long)Math.Round((st.x0 - o.x) / 4f) << 20) ^ (long)Math.Round((st.x1 - o.x) / 4f));
                SigBelow.Sort();
                foreach (var v in SigBelow) Add(v);
                Add(-2);
                SigParts[3] = h;
                SigCuts.Clear();
                foreach (var (c, at) in l.Cuts) SigCuts.Add((c, at));
                SigCuts.Sort(ByPiece);
                foreach (var (c, at) in SigCuts) { Add(c); Add((long)Math.Round((at - o.y) / 4f)); }
                return h;
            }
        }

        /// <summary>
        /// Cuts plain rectangles of ground back to a box (world): each corner is moved inside it and its texture
        /// coordinate follows, read from the rectangle's own corners. A piece that is not a plain rectangle is
        /// left as it is.
        /// </summary>
        private static bool _trimGround = true;
        internal static readonly List<string> TrimNotes = new List<string>();
        internal static int TrimsDone;

        private static void TrimPieces(Vector3[] verts, Vector2[] uvs, int[] comp, Dictionary<int, (float x0, float y0, float x1, float y1)> trims, Vector3 at)
        {
            var of = new Dictionary<int, List<int>>();
            for (int v = 0; v < verts.Length; v++)
                if (trims.ContainsKey(comp[v])) { if (!of.TryGetValue(comp[v], out var list)) of[comp[v]] = list = new List<int>(6); list.Add(v); }
            foreach (var (c, vs) in of)
            {
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                foreach (int v in vs) { var q = verts[v]; x0 = Math.Min(x0, q.x); x1 = Math.Max(x1, q.x); y0 = Math.Min(y0, q.y); y1 = Math.Max(y1, q.y); }
                if (x1 - x0 < 1f || y1 - y0 < 1f) continue;
                // The ground's two triangles are often a couple of units apart at their corners.
                float tol = Math.Max(3f, 0.005f * Math.Max(x1 - x0, y1 - y0));
                int a = -1, bx = -1, by = -1;
                bool plain = true;
                foreach (int v in vs)
                {
                    var q = verts[v];
                    bool left = Math.Abs(q.x - x0) < tol, right = Math.Abs(q.x - x1) < tol, low = Math.Abs(q.y - y0) < tol, high = Math.Abs(q.y - y1) < tol;
                    if (!(left || right) || !(low || high)) { plain = false; break; }
                    if (left && low) a = v; else if (right && low) bx = v; else if (left && high) by = v;
                }
                if (!plain || a < 0 || bx < 0 || by < 0)
                {
                    if (TrimNotes.Count < 20) TrimNotes.Add($"not plain: {vs.Count} verts " + string.Join(" ", vs.Select(v => $"{verts[v].x + at.x:0},{verts[v].y + at.y:0}")));
                    continue;
                }
                TrimsDone++;
                Vector2 u0 = uvs[a], du = uvs[bx], dv = uvs[by];
                float dux = du.x - u0.x, duy = du.y - u0.y, dvx = dv.x - u0.x, dvy = dv.y - u0.y;
                var t = trims[c];
                float tx0 = t.x0 - at.x, tx1 = t.x1 - at.x, ty0 = t.y0 - at.y, ty1 = t.y1 - at.y;
                foreach (int v in vs)
                {
                    var q = verts[v];
                    q.x = Math.Min(Math.Max(q.x, tx0), tx1); q.y = Math.Min(Math.Max(q.y, ty0), ty1);
                    float fx = (q.x - x0) / (x1 - x0), fy = (q.y - y0) / (y1 - y0);
                    var uv = uvs[v]; uv.x = u0.x + fx * dux + fy * dvx; uv.y = u0.y + fx * duy + fy * dvy;
                    verts[v] = q; uvs[v] = uv;
                }
            }
        }

        /// <summary>The area a piece's box shares with a map's rectangle.</summary>
        private static float Shared((float x0, float y0, float x1, float y1) b, Box r) =>
            Math.Max(0f, Math.Min(b.x1, r.xMax) - Math.Max(b.x0, r.xMin)) * Math.Max(0f, Math.Min(b.y1, r.yMax) - Math.Max(b.y0, r.yMin));

        private sealed class KnownLayer
        {
            public MeshFilter Mf; public Mesh Mesh; public Transform T; public MeshPieces P;
            public bool Sortable, Foreground, Background;
            public Dictionary<int, (float x0, float y0, float x1, float y1)> Groups;
            public Vector3 GroupsAt, GroupsOff; public int GroupsCount;
        }
        // Per map root, its readable mesh layers: listing them asks the engine for every filter, mesh, name and
        // flag, so a cull that only goes on with what the last one put off reuses the list.
        private static readonly Dictionary<IntPtr, List<KnownLayer>> LayersOfRoot = new Dictionary<IntPtr, List<KnownLayer>>();
        private static int _layersRing = -1;
        public static int LayerListsMade;

        private static List<KnownLayer> KnownLayers(GameObject root, bool rerun, StringBuilder sb)
        {
            IntPtr key = root.Pointer;
            if (rerun && sb == null && LayersOfRoot.TryGetValue(key, out var list))
            {
                bool fine = true;
                foreach (var k in list) if (!Alive(k.Mf) || !Alive(k.Mesh)) { fine = false; break; }
                if (fine)
                {
                    if (StaleMeshes.Count > 0)
                        foreach (var k in list) if (StaleMeshes.Remove(k.Mesh.Pointer)) { k.P = null; k.Groups = null; }
                    if (RedrawnMeshes.Count > 0) list.RemoveAll(k => Redrawn(k.Mesh));
                    return list;
                }
            }
            LayersOfRoot.TryGetValue(key, out var old);
            list = new List<KnownLayer>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                if (RedrawnMeshes.Count > 0 && Redrawn(mesh)) continue;
                var was = old?.Find(k => k.Mf.Pointer == mf.Pointer && k.Mesh.Pointer == mesh.Pointer);
                if (StaleMeshes.Count > 0) StaleMeshes.Remove(mesh.Pointer);
                if (was != null)
                {
                    // The same mesh object: its pieces still hold unless it was rebuilt with other vertices.
                    if (was.P != null && !(PieceCache.TryGetValue(mesh.Pointer, out var cached) && ReferenceEquals(cached, was.P))) was.P = null;
                    if (was.P != null && was.P.VertexCount != mesh.vertexCount) was.P = null;
                    list.Add(was);
                    continue;
                }
                string name = mf.gameObject.name;
                list.Add(new KnownLayer { Mf = mf, Mesh = mesh, T = mf.transform, Sortable = name.StartsWith("Layer_"), Foreground = name.StartsWith("MergedForeground"), Background = name.StartsWith("MergedBackground"),
                                          P = PieceCache.TryGetValue(mesh.Pointer, out var known) && known.Id == mesh.GetInstanceID() && known.VertexCount == mesh.vertexCount ? known : null });
            }
            LayersOfRoot[key] = list;
            LayerListsMade++;
            if (LayersOfRoot.Count > 200)
                foreach (var dead in LayersOfRoot.Where(e => e.Value.Count == 0 || !Alive(e.Value[0].Mf)).Select(e => e.Key).ToList()) LayersOfRoot.Remove(dead);
            return list;
        }

        private static int _cullStamp;
        // A new row of maps brings dozens of layers to read and rule on: a cull stops taking new ones after this
        // many milliseconds and goes on in the next frame (the layers done keep their answer and are skipped).
        // A neighbour's cut goes on over several frames; at 6 ms a frame (plus the fixed part of each pass) its
        // frames came to 15-20 ms, at 3 ms they stay near 12 ms while the neighbour is cut in a frame or two more.
        private static float _cullBudgetMs = 3f;
        // How many of the current map's layers the last cull put off (its layers wait for the budget only while the
        // client's new map is held out of sight), and in which frame.
        private static int _centreLeft, _centreLeftFrame = -1;
        // The frame the client was asked to preload a neighbour: its own work then (bundles, 5-7 ms) and a cut
        // added up to 17-21 ms. The cut waits a frame.
        private static int _clientHeavyFrame = -1;
        // The time from the end of the mod's last LateUpdate to its Update now: the last frame's drawing and what
        // the client ran since (its load steps, the server's messages, the actors it builds). Past _heavyMs the
        // frame is long already, and what the mod can do a frame or two later waits (a cut that goes on, a cut
        // for a map just placed and not shown yet, the walk that goes on after a map change): the client's
        // 20-30 ms and the mod's 5-13 came together in the two frames after each step (32 and 43 ms).
        internal static float _frameEarlyMs, _heavyMs = 12f;
        private static int _cullWaited, _cullUrgentFrame = -1, _walkOnFrame = -1;
        // How many frames in a row a cut may wait for a lighter frame (console "cullbudget" fifth value).
        internal static int _cullWaitMost = 2;
        internal static bool _centreWaits = true;
        private static bool _centreMayWait;
        public static int CentreCullsSpread;
        internal static readonly long[] SigParts = new long[4];

        private static void NoteNearWhy(List<(long id, long code)> before, List<(long id, long code)> now, long main, long own)
        {
            bool any = false;
            void Note(int kind, long id, string what)
            {
                any = true;
                NearWhy[kind]++;
                if (id == main && id != 0) NearWhy[4]++;
                string key = $"{what} {(id == main ? "main" : id == -1 ? "phantom" : id.ToString())}";
                NearWhyMaps[key] = NearWhyMaps.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            foreach (var a in now)
            {
                int k = before.FindIndex(b => b.id == a.id);
                if (k < 0) { Note(0, a.id, "came"); continue; }
                var b = before[k];
                if (b.code == a.code) continue;
                if ((b.code >> 1) != (a.code >> 1)) Note(2, a.id, "moved");
                else Note(3, a.id, (a.code & 1) == 1 ? "ground whole" : "ground part");
            }
            foreach (var b in before)
                if (!now.Exists(a => a.id == b.id)) Note(1, b.id, "went");
            if (!any) NearWhy[5]++;
        }
        internal static readonly int[] SigWhy = new int[6];     // head, near maps, faint pieces, below, cuts, never ruled

        // Console "cullhist": each cull's frame, why it ran (ring: the drawn maps changed; sig: the centre or the
        // client's map; again: the last one was cut short) and how many layers it kept, put off or ruled.
        internal static readonly List<string> CullHist = new List<string>();
        private static string _cullReason = "";
        private static int _histRing;
        public static int CullsWaitedHeavy, WalksWaitedHeavy;
        internal static bool _cutWaitsForPreload = true;
        private static long _cullStart;
        private static bool _cullCentreOnly;
        public static int CullsCut, LayersPutOff, CutsAfterPreload, ShowsHeld, ShowsForced, GhostSwaps;
        internal static bool _whyOn;
        internal static Vector2 _whyAt;
        internal static float _whyMin = 100f;
        internal static int _whyEpoch;
        internal static readonly List<string> WhyNotes = new List<string>();

        private static bool CullOverBudget(StringBuilder sb) =>
            sb == null && _cullBudgetMs > 0 && (Clock() - _cullStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency > _cullBudgetMs;

        public static int StaleLayers, RedrawnLeftOut;
        private static bool _staleNoted;
        private static readonly HashSet<IntPtr> StaleMeshes = new HashSet<IntPtr>();
        // Animated things' sprites, drawn anew at each picture: mesh -> its instance (an address is used again).
        private static readonly Dictionary<IntPtr, int> RedrawnMeshes = new Dictionary<IntPtr, int>();
        private static bool Redrawn(Mesh mesh) => RedrawnMeshes.TryGetValue(mesh.Pointer, out int id) && id == mesh.GetInstanceID();

        /// <summary>Whether a layer's mesh still has the vertices its pieces (and the copy kept to restore it) were
        /// read from; when not, what was read of it is dropped.</summary>
        private static bool LayerStillFits(MeshPieces p, Mesh mesh, IntPtr key, MeshFilter mf, long map, out bool redrawn)
        {
            redrawn = false;
            int count;
            try { count = mesh.vertexCount; } catch { count = -1; }
            int kept = Original.TryGetValue(key, out var o) ? o.Length : count;
            if (count == p.VertexCount && p.Comp != null && p.Comp.Length == count && kept == count) return true;
            string name = "?";
            try { name = mf.gameObject.name; } catch { }
            redrawn = name.StartsWith(AnimatedPrefix);
            if (!_staleNoted)
            {
                _staleNoted = true;
                MelonLogger.Msg($"[OpenWorld] layer {name} of {map} changed since it was read: {p.VertexCount} vertices read, {p.Comp?.Length} pieces' points, {count} now, {kept} kept to restore");
            }
            Touched.Remove(key); Original.Remove(key); OriginalUv.Remove(key); PieceCache.Remove(key);
            return false;
        }

        internal static void Cull(MapRenderer main, StringBuilder sb)
        {
            _cullStamp++;
            _cullStart = Clock();
            int putOff = 0, centrePutOff = 0;
            bool staleHere = false;
            if (StaleMeshes.Count > 500) StaleMeshes.Clear();     // of maps dropped before their next cull
            if (RedrawnMeshes.Count > 4000) RedrawnMeshes.Clear();
            // A cull that goes on with what the last one put off keeps the layers that one listed.
            bool rerun = _cullAgain && _ringVersion == _layersRing;
            _layersRing = _ringVersion;
            _cullAgain = false;
            int skipped = 0;
            int feathered = 0, pieces = 0, margin = 0, sharedKept = 0, softFeathered = 0, groundFaded = 0, light = 0, frames = 0, meshes = 0, haze = 0, beyond = 0, cropped = 0, sketched = 0, changed = 0, made = 0;
            long t0 = Clock();
            List<(MapRenderer r, Vector3 origin, bool centre)> maps;
            List<Box> rects;
            List<LayerPieces> layers;
            List<List<(float x0, float y0, float x1, float y1)>> sketches;
            List<List<(float x0, float x1)>> below;
            bool[] fullGround;
            CullRead keep = null;
            BoxIndex sketchIdx = null, standingIdx = null, groundIdx = null, faintIdx = null; AreaGrid coverIdx = null;
            // A cull that goes on with the layers the last one put off reads nothing again: the maps, their pieces
            // and boxes are as they were (same ring: nothing placed, dropped or moved since). Each continuation read
            // every drawn map again (3-4 ms), and a cut cull came back three frames in a row.
            var cached = _lastRead;
            _lastRead = null;
            bool reuse = rerun && sb == null && StaleMeshes.Count == 0 && cached != null && cached.Ring == _ringVersion && cached.Main == main.Pointer && cached.CentreOnly == _cullCentreOnly;
            if (reuse)
            {
                maps = cached.Maps; rects = cached.Rects; layers = cached.Layers; sketches = cached.Sketches; below = cached.Below; fullGround = cached.FullGround;
                keep = cached;
                ReadsReused++;
            }
            else
            {
            long tg = Clock();
            GateCullStart();
            Spend("cull.gate", tg);
            TallNotes.Clear();
            maps = new List<(MapRenderer r, Vector3 origin, bool centre)> { (main, main.gameObject.transform.position, true) };
            foreach (var (mapId, r) in ByMap)
                if (r != null && Placed.Contains(r.Pointer) && mapId != main.dfkf) maps.Add((r, Wanted[mapId], false));
            rects = maps.Select(m => OwnRect(m.origin)).ToList();
            // First every layer's pieces, then the rules: a tall piece is measured against the map above.
            layers = new List<LayerPieces>();
            sketches = maps.Select(_ => new List<(float x0, float y0, float x1, float y1)>()).ToList();
            for (int i = 0; i < maps.Count; i++)
            {
                var root = maps[i].r.dfkh;
                if (!Alive(root)) continue;
                long tk = Clock();
                var knownLayers = KnownLayers(root, rerun, sb);
                Spend("read.layers", tk);
                foreach (var known in knownLayers)
                {
                    var mf = known.Mf; var mesh = known.Mesh;
                    // A mesh not read yet waits for the next frame when this one has had its share.
                    if (known.P == null && (i > 0 || _centreMayWait) && CullOverBudget(sb)) { putOff++; if (i == 0) centrePutOff++; continue; }
                    long tpo = Clock();
                    if (known.P == null)
                    {
                        var twinKey = (maps[i].r.dfkf, known.Mf.gameObject.name, mesh.vertexCount);
                        if (Twins.TryGetValue(twinKey, out var twin) && SameShape(twin, mesh)) { known.P = TwinFor(twin, mesh); TwinsUsed++; }
                        else
                        {
                            bool fresh = !PieceCache.ContainsKey(mesh.Pointer);
                            known.P = PiecesOf(mesh);
                            if (twin != null && known.P.Alpha.Count == 0) CarryMeasures(twin, known.P);
                            if (_trace && fresh) TraceMain($"layer {known.Mf.gameObject.name} of {maps[i].r.dfkf} read anew ({mesh.vertexCount} vertices, {mesh.subMeshCount} ranges; {(twin == null ? "never read before" : $"read before with {twin.IndexStart?.Length ?? 0} ranges, {twin.Alpha.Count} pieces measured, {known.P.Alpha.Count} taken")})");
                            // A map's plain animated decor has another name on each copy of the map: never found
                            // again, its readings only filled the table, which was emptied whole at 600 - and the
                            // reading of the map being entered went with it (every piece of its ground measured anew,
                            // drawn uncut meanwhile, on islands with many animated things).
                            if (KindOf(twinKey.Item2) == null) { Twins[twinKey] = known.P; if (Twins.Count > 600) TrimTwins(); }
                        }
                    }
                    var p = known.P;
                    Spend("read.pieces", tpo);
                    if (p.VertexCount == 0 || p.Tris.Length == 0) continue;
                    var l = new LayerPieces { Map = i, Mf = mf, Mesh = mesh, P = p, Sortable = known.Sortable, Foreground = known.Foreground, Background = known.Background };
                    // The boxes follow the mesh: where it was baked since they were read, and where its object stands.
                    var now = Baked.TryGetValue(mesh.Pointer, out var baked) ? baked.off : default(Vector3);
                    var moved = new Vector3(now.x - p.Off.x, now.y - p.Off.y, now.z - p.Off.z);
                    long tm = Clock();
                    if (Vec.Sq(moved) > 0.0001f)
                    {
                        foreach (int c in p.Boxes.Keys.ToList())
                        {
                            var b = p.Boxes[c];
                            p.Boxes[c] = (b.x0 + moved.x, b.y0 + moved.y, b.x1 + moved.x, b.y1 + moved.y);
                        }
                        p.Off = now;
                    }
                    Spend("read.move", tm); tm = Clock();
                    var at = PositionOf(known.T);
                    l.AtX = at.x; l.AtY = at.y;
                    if (Vec.Sq(at) < 0.0001f) { l.Groups = p.Boxes; l.AtX = 0f; l.AtY = 0f; }
                    else if (known.Groups != null && known.GroupsAt == at && known.GroupsOff == p.Off && known.GroupsCount == p.Boxes.Count) l.Groups = known.Groups;
                    else
                    {
                        l.Groups = new Dictionary<int, (float, float, float, float)>(p.Boxes.Count);
                        foreach (var (c, b) in p.Boxes) l.Groups[c] = (b.x0 + at.x, b.y0 + at.y, b.x1 + at.x, b.y1 + at.y);
                        known.Groups = l.Groups; known.GroupsAt = at; known.GroupsOff = p.Off; known.GroupsCount = p.Boxes.Count;
                    }
                    Spend("read.groups", tm); tm = Clock();
                    layers.Add(l);
                    if (!maps[i].centre && (l.Sortable || l.Foreground || l.Background)) GateSee(mf, p, maps[i].r.dfkf, at);
                    Spend("read.gate", tm);
                    // What a map draws of the row under it: standing pieces whose base is below its own rectangle.
                    if (l.Sortable)
                        foreach (var b in l.Groups.Values)
                            if (b.y0 < rects[i].yMin && b.y1 > rects[i].yMin) sketches[i].Add(b);
                }
            }
            Spend("cull.read", t0);
            // Every mesh still drawn has been through KnownLayers just now, which takes the stale ones out of the set:
            // what is left belongs to maps dropped before their next cull. Left there, it kept every later cull from
            // going on with the last one's read (each read every drawn map again): after a walk through a few zones
            // the cull took twice as long, and made twice the garbage, for the rest of the session.
            if (StaleMeshes.Count > 0) StaleMeshes.Clear();
            t0 = Clock();
            // A tall piece rises into the map above only when that map draws the same thing: one of its sketches of
            // the row below with the same box (where the maps were painted to match, the sketch is the very sprite).
            // Otherwise the map above was painted without it: the piece ends at its own map's edge, and over its
            // stretch the map above keeps its own sketches, from the edge up (Crop). Each side shows the game's
            // own picture and the two fade into each other at the edge.
            below = maps.Select(_ => new List<(float x0, float x1)>()).ToList();     // per map, the stretches cut under it
            long tTall = Clock();
            if (_cropTall)
                foreach (var l in layers)
                {
                    if (!l.Sortable) continue;
                    int i = l.Map;
                    float line = rects[i].yMax;
                    foreach (var (c, b) in l.Groups)
                    {
                        float rise = b.y1 - line, width = b.x1 - b.x0;
                        if (rise < _tallRise || width > _veilWidth || !rects[i].Contains((b.x0 + b.x1) / 2, b.y0)) continue;
                        // A faint one is light (a band of sun over a corner of Astrub, 27% solid), not a house: drawn
                        // whole it crossed the next map's houses and ended there in a straight line. The overlay rules
                        // below hide it or fade it out inside its own map instead.
                        if (l.P.Alpha.TryGetValue(c, out float tallAlpha) && tallAlpha < _tallLightAlpha)
                        {
                            if (_trace || _tallNotesWanted) TallNotes.Add($"map {maps[i].r.dfkf} x {b.x0 - maps[i].origin.x:0}..{b.x1 - maps[i].origin.x:0} rises {rise:0} taken as light ({tallAlpha:0.00} solid)");
                            continue;
                        }
                        int up = -1;
                        for (int j = 0; j < rects.Count && up < 0; j++)
                            if (j != i && rects[j].Contains((b.x0 + b.x1) / 2, line + 10f)) up = j;
                        if (up < 0) continue;
                        bool drawn = (sketchIdx ??= SketchIndex(sketches)).Any(up, b);
                        // Kept whole and never faded (the default), the piece needs no copy: it stays in its layer,
                        // drawn by the client in its own place among the pieces round it. A copy is another renderer,
                        // drawn before or after every piece that shares its material: the tower that stands in front
                        // of a tall house was covered by the house's copy while its map was the current one, and
                        // came back when the player walked off the map.
                        bool inLayer = _fadeTall && _behindAlpha >= 0.999f;
                        if (!drawn && !inLayer)
                        {
                            l.Cuts[c] = _fadeTall ? WholeCut : line;
                            if (!_fadeTall) below[up].Add((b.x0, b.x1));
                        }
                        var o = maps[i].origin;
                        if (_trace || _tallNotesWanted) TallNotes.Add($"map {maps[i].r.dfkf} x {b.x0 - o.x:0}..{b.x1 - o.x:0} rises {rise:0} {(drawn ? "whole" : inLayer ? "whole, in its layer" : _fadeTall ? "fades behind" : "cut")}");
                    }
                }
            Spend("cull.tall", tTall);
            // Which maps paint their whole rectangle with ground of their own: only towards those may a
            // neighbour's ground be cut back, or the cut leaves holes where the margin was the only ground.
            // A ground sheet counts only if it is painted all over and solid (a city's ground of isometric tiles
            // ends in a zigzag at the edge and leaves the rest to the next map's margin).
            long tGround = Clock();
            fullGround = new bool[maps.Count];
            foreach (var l in layers)
                if (l.Background && !fullGround[l.Map])
                {
                    var own = rects[l.Map];
                    foreach (var (c, b) in l.Groups)
                    {
                        if (b.x0 > own.xMin + 2f || b.x1 < own.xMax - 2f || b.y0 > own.yMin + 2f || b.y1 < own.yMax - 2f) continue;
                        if ((_trimGround || (_stencilClip && _featherBackdrops)) && !l.P.Cover.ContainsKey(c))
                        {
                            var uv = l.P.Uv ?? (OriginalUv.TryGetValue(l.Mesh.Pointer, out var ou) ? ou : null);
                            if (uv == null) try { uv = Managed(l.Mesh.uv); } catch { }
                            if (uv != null && uv.Length == l.P.VertexCount) l.P.Alpha.Remove(c);
                            if (uv == null || uv.Length != l.P.VertexCount ||
                                !MeasureAlpha(l.P, l.Mf.GetComponent<MeshRenderer>(), uv, new HashSet<int> { c })) continue;
                        }
                        if (!l.P.Cover.TryGetValue(c, out float cover) || !l.P.Alpha.TryGetValue(c, out float solid)) continue;
                        if (cover >= 0.97f && solid >= 0.9f) { fullGround[l.Map] = true; break; }
                    }
                }
            Spend("rules.ground", tGround);
            if (putOff == 0)
                keep = new CullRead { Ring = _ringVersion, Main = main.Pointer, CentreOnly = _cullCentreOnly, Maps = maps, Rects = rects,
                                      Layers = layers, Sketches = sketches, Below = below, FullGround = fullGround };
            }
            if (_allocTrack) AllocMark("read.tail");      // the garbage of what follows the last read mark
            var standing = layers.Where(l => l.Sortable).ToList();
            long tStand = Clock();
            BackdropStandIns(maps, layers, fullGround);
            Spend("rules.standins", tStand);
            var featherDone = new bool[maps.Count];       // one backdrop per map
            if (_allocTrack) AllocMark("cull.prep");
            foreach (var l in layers)
            {
                int i = l.Map;
                bool centre = maps[i].centre, sortable = l.Sortable, foreground = l.Foreground;
                var mf = l.Mf; var mesh = l.Mesh; var p = l.P; var comp = p.Comp; var groups = l.Groups; var sizes = p.Sizes;
                IntPtr key = mesh.Pointer;
                meshes++;
                // The rules read only this map's own rectangle, the maps next to it, the stretches cut under it
                // and its tall pieces: when none of that changed (another map was placed farther away, or the
                // world was recentred, which moves everything together), last time's answer stands. Running
                // them on every layer of every drawn map at each new neighbour made the hitches.
                long tSig = Clock();
                long sig = RuleSignature(l, i, maps, rects, below, centre, fullGround);
                p.PartsNow ??= new long[4];
                Array.Copy(SigParts, p.PartsNow, 4);
                if (_nearWhy) { p.NearNow ??= new List<(long, long)>(); p.NearNow.Clear(); p.NearNow.AddRange(SigNearIds); }
                Spend("sig.calc", tSig);
                // The old map's shadow cut as the current map: the maps round it were cut against the same rectangle
                // (the client's own map stood there) and keep that cut; only the shadow's own layers are cut anew.
                if (p.RuleDone && p.RuleSig != sig && p.WhySig != sig && p.SigParts != null)
                {
                    // Console "sigwhy": which part of a layer's signature changed first since it was last ruled.
                    p.WhySig = sig;
                    int part = 0;
                    while (part < 4 && p.SigParts[part] == SigParts[part]) part++;
                    SigWhy[part]++;
                    if (part == 1 && _nearWhy && p.NearPrev != null && p.NearNow != null) NoteNearWhy(p.NearPrev, p.NearNow, maps[0].r.dfkf, maps[i].r.dfkf);
                }
                else if (!p.RuleDone && p.WhySig != sig) { p.WhySig = sig; SigWhy[5]++; }
                if ((p.RuleDone && p.RuleSig == sig) || (_cullCentreOnly && i != 0))
                {
                    foreach (var kept in Crops) if (kept.MeshPtr == key) kept.Stamp = _cullStamp;
                    StampOverlays(key);
                    if (StampBackdrops(key)) featherDone[i] = true;
                    skipped++;
                    Spend("cull.sig", tSig);
                    continue;
                }
                Spend("cull.sig", tSig);
                if ((!centre || _centreMayWait) && CullOverBudget(sb))
                {
                    foreach (var kept in Crops) if (kept.MeshPtr == key) kept.Stamp = _cullStamp;
                    StampOverlays(key);
                    if (StampBackdrops(key)) featherDone[i] = true;
                    putOff++;
                    if (centre) centrePutOff++;
                    continue;
                }
                // A mesh the client filled again since it was read has other vertices than its pieces: ruled so, an
                // index ran past their arrays and the whole world tick failed. An animated thing's sprite takes
                // another number of points from one picture to the next and is drawn anew in each: what a cut wrote
                // in it did not last, and each new count asked for a cull more (0.20 ms of cull a frame became 0.35
                // over the Astrub crossings). It is left out of the cut from then on. Another layer is read anew.
                if (!LayerStillFits(p, mesh, key, mf, maps[i].r.dfkf, out bool redrawn))
                {
                    StaleLayers++;
                    if (redrawn) { RedrawnMeshes[key] = mesh.GetInstanceID(); RedrawnLeftOut++; }
                    else { StaleMeshes.Add(key); staleHere = true; }
                    continue;
                }
                long tPieces = Clock();
                p.RuleSig = sig; p.RuleDone = true;
                if (p.PartsNow != null) { p.SigParts ??= new long[4]; Array.Copy(p.PartsNow, p.SigParts, 4); }
                if (_nearWhy && p.NearNow != null) { p.NearPrev ??= new List<(long, long)>(); p.NearPrev.Clear(); p.NearPrev.AddRange(p.NearNow); }
                var hide = new HashSet<int>();
                // Console "why x y": which rule hides each piece that covers that point.
                Dictionary<int, string> why = _whyOn ? new Dictionary<int, string>() : null;
                void Why(int piece, string rule) { if (why != null) why[piece] = rule; }
                var cuts = new List<(int piece, float at, bool above)>();
                var croppedHere = new HashSet<int>();      // hidden because a cut copy stands in its place
                Material[] layerMats = null;
                foreach (var (c, b) in groups)
                {
                    pieces++;
                    // A standing piece belongs where its base stands; ground and overlays where their middle is.
                    float ax = (b.x0 + b.x1) / 2, ay = sortable ? b.y0 : (b.y0 + b.y1) / 2;
                    bool outside = !rects[i].Contains(ax, ay);
                    bool overOther = false;
                    int baseMap = -1;
                    if (outside)
                        for (int j = 0; j < rects.Count && !overOther; j++)
                            if (j != i && rects[j].Contains(ax, ay)) { overOther = true; baseMap = j; }
                    // Based in the map just left, which only its ghost draws until its copy is loaded: the map
                    // entered drew its own sketch of that map's edge over the ghost (a clump of firs that the map
                    // itself does not have, for a second and a half, outside Brakmar).
                    if (outside && !overOther && _phantomMargins && _phantom && _phantomRect.Contains(ax, ay)) overOther = true;
                    // Under the stencil a map's ground keeps its margin: the clip cuts it at the map's edge, to the
                    // pixel. Hidden piece by piece, the next map's own pieces left a row of tile points along the
                    // edge, with a dark outline or bare earth between them.
                    // A piece whose material the clip leaves alone (two maps share it) is not cut there: past its map
                    // it drew over the next map's ground (a backdrop of the map two squares left reaching over the one
                    // in between: a light haze ending in a straight line).
                    bool clipped = l.Background && _stencilClip && !(outside && UnclippedPiece(l, c, ref layerMats));
                    bool marginKept = false;
                    if (overOther && !clipped)
                    {
                        // Over a stretch where the piece from below was cut, the sketch is this map's picture:
                        // kept from the edge up, unless the row below draws the very same piece whole.
                        float wide = b.x1 - b.x0;
                        if (sortable && b.y0 < rects[i].yMin && b.y1 > rects[i].yMin + 20f &&
                            UnderCut(below[i], b.x0, b.x1, 0.5f * wide) &&
                            !(keep?.Standing ?? (standingIdx ??= StandingIndex(standing))).AnyOther(i, b, null))
                            cuts.Add((c, rects[i].yMin, true));
                        else if (baseMap >= 0 && DrawnByNoOther(i, baseMap, c, b, maps, layers, ref faintIdx, ref coverIdx))
                        {
                            marginKept = true;
                            // Its own map has it clear: the copy here is the one that shows (Grobe's cliffs, hidden by
                            // the maps beside the one they stand in, left black holes where the plain map has none).
                            MarginsKept++; Why(c, "margin, but the map where its base stands does not draw it: drawn here");
                        }
                        else { hide.Add(c); margin++; Why(c, "margin: its base stands in another drawn map"); }
                        if (!marginKept) continue;
                    }
                    // Anchored where no drawn map is: a map's own sketch of what stands beyond the drawn maps,
                    // and no two maps sketch it alike (a tower of the row below rose twice over one square, at
                    // two heights). It may fill its own map's margin, never another drawn map's picture.
                    if (outside && !clipped)
                    {
                        float own = Shared(b, rects[i]), others = 0f;
                        for (int j = 0; j < rects.Count; j++) if (j != i) others += Shared(b, rects[j]);
                        if (_phantom) others += Shared(b, _phantomRect);
                        if (others > own) { hide.Add(c); beyond++; Why(c, "beyond: based where no map is drawn, mostly over other maps"); continue; }
                    }
                    // A veil of light or haze covers its whole map: wider (or taller: the dark frame some maps lay over
                    // their edges reaches down over the next row) than the foreground limit, or, among the
                    // standing decor, wider than a map with its margins.
                    // A light layer can also be narrow and long: a plain quad (a full-rectangle sprite, as the
                    // translucent overlays are) that crosses into the next map and ends there in a straight edge.
                    float width = b.x1 - b.x0, height = b.y1 - b.y0;
                    bool quad = foreground && sizes[c] == 4 && Math.Max(width, height) > _quadSize;
                    // Among the standing decor too: a plain quad wider than the light limit and nearly clear (the
                    // sun's rays over a divine dimension, 4% solid) is light, clipped at its map in a straight line.
                    bool faint = sortable && sizes[c] == 4 && Math.Max(width, height) > _lightWidth &&
                                 p.Alpha.TryGetValue(c, out float faintAlpha) && faintAlpha < 0.15f;
                    bool veil = (foreground && Math.Max(width, height) > _lightWidth) || (sortable && width > _veilWidth) || quad || faint;
                    if (veil && (!centre || _lightOnCentre)) { hide.Add(c); light++; Why(c, "a veil of light or haze over its whole map"); continue; }
                    // A foreground piece that runs well past its own map frames the client's one-map screen (palm
                    // fronds hanging in from the edges of Moon's beaches). In the open view that edge is in the middle
                    // of the screen, and the fronds floated over the sea and the next maps.
                    if (foreground && _hideFrames)
                    {
                        var own = rects[i];
                        float past = Math.Max(Math.Max(own.xMin - b.x0, b.x1 - own.xMax), Math.Max(own.yMin - b.y0, b.y1 - own.yMax));
                        if (past > _frameReach) { hide.Add(c); frames++; Why(c, "a foreground frame past its map"); continue; }
                    }
                    if (l.Cuts.TryGetValue(c, out float cutAt)) cuts.Add((c, cutAt, false));
                }
                Spend("cull.pieces", tPieces);
                Vector3[] whole = null;
                Vector3[] Whole() => whole ??= Original.TryGetValue(key, out var w) ? w : GetVertices(mesh);
                Vector2[] WholeUv()
                {
                    if (p.Uv != null) return p.Uv;
                    try { p.Uv = OriginalUv.TryGetValue(key, out var u) ? u : Managed(mesh.uv); } catch { }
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
                        Crop crop = null;
                        foreach (var x in Crops)
                            if (x.MeshPtr == key && x.Piece == c && x.Above == above && Math.Abs(x.CutMap - atMap) < 0.5f) { crop = x; break; }
                        if (crop == null)
                        {
                            if (!p.ColsRead) { p.ColsRead = true; p.Cols = Colors(mesh, p.VertexCount); }
                            crop = MakeCrop(l, Whole(), WholeUv(), c, at, above);
                            if (crop != null)
                            {
                                crop.CutMap = atMap; made++;
                                if (at >= WholeCut) { crop.Tall = true; crop.Base = crop.Mesh.colors; }
                            }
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
                            hide.Add(c); Why(c, crop != null ? "a sketch of the row below, kept from the edge up by a copy" : "a sketch of the row below that cannot be cut");
                        }
                        else if (crop != null) { hide.Add(c); cropped++; croppedHere.Add(c); Why(c, "drawn by a copy (cut or whole)"); }
                    }
                    Spend("cull.crops", t1);
                }
                // Translucent pieces that reach into another drawn map: blended twice in the shared band.
                // Under the stencil a ground overlay is cut in a straight line at its map's edge: a faint one
                // (a shadow over a whole corner) goes rather than end in a dark rectangle.
                // A soft light on the ground (a glow under the Dark Treechnid forest's trees, no pixel solid) that can be
                // drawn by a copy fading out before the shared edges is: hidden as haze, the current map lost its glows
                // and stood as a darker rectangle among neighbours whose glows (half solid) were drawn.
                long tOver = Clock();
                float overlayLimit = l.Background && _stencilClip ? _stencilOverlayAlpha : _overlayAlpha;
                HashSet<int> unknown = null;
                // A big faint one that only runs past its own map (into the void, the sun's rays over a divine
                // dimension) is cut there in a straight line all the same: it goes too, under the stricter limit.
                HashSet<int> faintOnly = null;
                var hazed = new HashSet<int>();
                HashSet<int> faintKept = null;      // faint shaped lights kept and cut at the edge: they fade past it
                // A translucent ground piece that runs into another drawn map is drawn by a copy that fades out before
                // that edge (Overlays.cs) instead of ending at the clip in a straight line.
                bool Feathered(int c, float alpha)
                {
                    var gb = groups[c];
                    // On the ground under the clip, or a faint standing piece (light) that would cross the next map.
                    bool light = l.Sortable && alpha < _tallLightAlpha;
                    if (!_featherOverlays || !(light || (_stencilClip && l.Background && alpha < _overlayFeatherMax)) ||
                        Math.Max(gb.x1 - gb.x0, gb.y1 - gb.y0) < _overlayFeatherSize || !ReachesOther(gb, rects, i)) return false;
                    // The next map paints the same piece on its side (a house both maps draw, painted to match): cut
                    // at the edge, the two halves meet. Faded, it showed as a ghost of the house.
                    if ((keep?.Ground ?? (groundIdx ??= GroundIndex(layers))).AnyOther(i, gb, rects)) return false;
                    long tf = Clock();
                    if (!p.ColsRead) { p.ColsRead = true; p.Cols = Colors(mesh, p.VertexCount); }
                    var w = Whole(); var wu = WholeUv();
                    Spend("ovl.arrays", tf); tf = Clock();
                    bool done = FeatherOverlay(l, c, i, rects, w, wu, p.Cols);
                    Spend("ovl.feather", tf);
                    return done;
                }
                foreach (var (c, b) in groups)
                {
                    if ((hide.Contains(c) && !croppedHere.Contains(c)) || Math.Max(b.x1 - b.x0, b.y1 - b.y0) < _overlaySize) continue;
                    // Under the stencil a shaped overlay (the wet sand along a shore, ~140 points) faint enough that
                    // its cut at the edge does not show is kept: hidden, the shore lost its gradient and the sea's tiles
                    // showed in steps (Animatopia, 6% solid). A stronger one (the light on the Astrub lake, 13%) would end
                    // in a box where the next map draws its own a little apart: it goes, as does a plain rectangle.
                    if (_stencilClip && l.Background && sizes.TryGetValue(c, out int shapePoints) && shapePoints > 6 &&
                        p.Alpha.TryGetValue(c, out float shapeAlpha) && shapeAlpha < FaintShape && ReachesOther(b, rects, i)) { (faintKept ??= new HashSet<int>()).Add(c); continue; }
                    // Under the clip each map draws its own side of a piece both paint: cut at the edge, the halves
                    // meet. Grobe's ground is translucent tiles (37% solid) laid over each other across the edge;
                    // hidden as haze on both sides, the ground went black in patches.
                    if (_stencilClip && l.Background && (keep?.Ground ?? (groundIdx ??= GroundIndex(layers))).AnyOther(i, b, rects)) { sharedKept++; continue; }
                    float limit = overlayLimit;
                    if (!ReachesOther(b, rects, i))
                    {
                        var own = rects[i];
                        bool crosses = b.x0 < own.xMin - 40f || b.x1 > own.xMax + 40f || b.y0 < own.yMin - 40f || b.y1 > own.yMax + 40f;
                        if (!_stencilClip || !crosses || Math.Max(b.x1 - b.x0, b.y1 - b.y0) < FaintOverlaySize) continue;
                        limit = Math.Min(limit, _overlayAlpha);
                        (faintOnly ??= new HashSet<int>()).Add(c);
                    }
                    // A standing layer's faint piece is a tree's shadow as often as a haze: "solid" counts the
                    // opaque pixels, and a shadow (some 40% dark all over) counts none. Hidden as haze, the shadow of a
                    // tree by an edge went from both maps (the neighbour's own copy of it is a margin) and came back
                    // with the next step (Astrub 191105026, the tree west of the portal). Like the ground's, it is
                    // drawn by a copy that fades out before the edges another drawn map lies against.
                    if (p.Alpha.TryGetValue(c, out float alpha)) { bool soft = alpha < limit && (l.Background || l.Sortable) && _stencilClip && Feathered(c, alpha); if (alpha < limit && !soft) { hide.Add(c); haze++; hazed.Add(c); NoteFaint(maps[i], b0OfGroup(groups, c)); Why(c, $"haze: {alpha:0.00} solid, under {limit:0.00}"); } else if (soft || Feathered(c, alpha)) { hide.Add(c); softFeathered += soft ? 1 : 0; Why(c, $"a light or shade ({alpha:0.00} solid) drawn by a feathered copy"); } }
                    else (unknown ??= new HashSet<int>()).Add(c);
                }
                Spend("rules.overlays", tOver);
                if (unknown != null)
                {
                    long t1 = Clock();
                    // A layer whose textures have to wait is ruled again in a later cull, its overlays whole meanwhile.
                    if (!MeasureAlpha(p, mf.GetComponent<MeshRenderer>(), WholeUv(), unknown))
                    {
                        p.RuleDone = false; AlphaWaits++;
                        if (_trace) TraceMain($"layer {mf.gameObject.name} of {maps[i].r.dfkf} waits for its textures' solidity: {unknown.Count} big pieces drawn whole meanwhile ({AlphaPending.Count} reads waiting)");
                    }
                    foreach (int c in unknown)
                    {
                        float limit = faintOnly != null && faintOnly.Contains(c) ? Math.Min(overlayLimit, _overlayAlpha) : overlayLimit;
                        if (p.Alpha.TryGetValue(c, out float alpha)) { bool soft = alpha < limit && (l.Background || l.Sortable) && _stencilClip && Feathered(c, alpha); if (alpha < limit && !soft) { hide.Add(c); haze++; hazed.Add(c); NoteFaint(maps[i], b0OfGroup(groups, c)); Why(c, $"haze: {alpha:0.00} solid, under {limit:0.00}"); } else if (soft || Feathered(c, alpha)) { hide.Add(c); softFeathered += soft ? 1 : 0; Why(c, $"a light or shade ({alpha:0.00} solid) drawn by a feathered copy"); } }
                    }
                    Spend("cull.alpha", t1);
                }
                // A piece hidden as haze has no whole copy either (made above before its translucency was known).
                if (hazed.Count > 0)
                    foreach (var cr in Crops) if (cr.MeshPtr == key && hazed.Contains(cr.Piece)) cr.Stamp = -1;
                // Under the clip, a map's backdrop (a plain rectangle under all its ground) fades into the next one's.
                long tBack = Clock();
                if (l.Background && _stencilClip && _featherBackdrops && !featherDone[i])
                {
                    // Only the first thing the layer draws. A second full rectangle painted on it (a dimension's
                    // islands, Canopea's clouds) was tried as a second copy: it lost Canopea's clouds and kept the
                    // dimension's seams, so it stays clipped (FeatherBackdrop's slot is kept for that trial).
                    var own = rects[i];
                    // The piece drawn first (a loop: a lambda over this layer's locals put them on the heap for every
                    // layer at every cull, even the layers whose answer stands).
                    var firsts = FirstPiece;
                    firsts.Clear();
                    { int fc = 0, fAt = int.MaxValue; foreach (int c in groups.Keys) if (p.First.TryGetValue(c, out int f) && f < fAt) { fAt = f; fc = c; } if (fAt != int.MaxValue) firsts.Add(fc); }
                    for (int slot = 0; slot < firsts.Count; slot++)
                    {
                        int under = firsts[slot];
                        if (hide.Contains(under) || !groups.TryGetValue(under, out var fb) ||
                            !sizes.TryGetValue(under, out int nv) || (nv != 4 && nv != 6) ||
                            Math.Min(fb.x1, own.xMax) - Math.Max(fb.x0, own.xMin) < 0.9f * MapW ||
                            Math.Min(fb.y1, own.yMax) - Math.Max(fb.y0, own.yMin) < 0.9f * MapH ||
                            !p.Alpha.TryGetValue(under, out float solid) || solid < 0.9f) break;
                        if (!p.ColsRead) { p.ColsRead = true; p.Cols = Colors(mesh, p.VertexCount); }
                        // Not opaque enough to fade: still the picture the void around the current map takes its colour from.
                        if (solid < FeatherSolid) { if (maps[i].centre && slot == 0) FeatherBackdrop(l, under, i, maps, rects, fullGround, Whole(), WholeUv(), p.Cols, true); break; }
                        if (!FeatherBackdrop(l, under, i, maps, rects, fullGround, Whole(), WholeUv(), p.Cols, false, slot)) break;
                        hide.Add(under); feathered++; featherDone[i] = true;
                        if (FeatherSolids.Count > 64) FeatherSolids.Clear();
                        FeatherSolids[maps[i].r.dfkf] = solid;
                    }
                }
                // The ground that runs into a map drawn before this one fades out over it instead of ending in a
                // line at the clip (Overlays.cs, FadeGroundLayer). A piece both maps paint meets its other half there.
                Spend("rules.backdrop", tBack); tBack = Clock();
                if (_groundFade && _stencilClip && l.Background)
                {
                    if (!p.ColsRead) { p.ColsRead = true; p.Cols = Colors(mesh, p.VertexCount); }
                    var gi = keep?.Ground ?? (groundIdx ??= GroundIndex(layers));
                    Whole(); WholeUv();
                    Spend("gf.arrays", tBack); tBack = Clock();
                    if (_groundFadeOpaque)
                        groundFaded += FadeGroundLayer(l, i, maps, rects, hide, gi, Whole(), WholeUv(), p.Cols);
                    if (faintKept != null)
                        groundFaded += FadeGroundLayer(l, i, maps, rects, hide, gi, Whole(), WholeUv(), p.Cols, faintKept, true);
                }
                // The ground runs a little past its map on every side, and the next map paints its own ground there:
                // where both are drawn, a translucent patch (water, shade) was blended twice and the strip showed
                // the other map's version. A plain rectangle of ground is cut back to its own map on each side
                // where a drawn map lies; elsewhere it keeps its margin.
                Spend("rules.groundfade", tBack); tBack = Clock();
                var trims = new Dictionary<int, (float x0, float y0, float x1, float y1)>();
                if (l.Background && _trimGround && !_stencilClip)
                    foreach (var (c, b) in groups)
                    {
                        if (hide.Contains(c) || !sizes.TryGetValue(c, out int nv) || (nv != 4 && nv != 6)) continue;
                        // A translucent overlay (light, shade) is not ground: cut at the map's edge it ends in a
                        // straight line over the next map's ground.
                        if (p.Alpha.TryGetValue(c, out float seen) && seen < _overlayAlpha) continue;
                        var own = rects[i];
                        float t0x = b.x0, t0y = b.y0, t1x = b.x1, t1y = b.y1;
                        for (int j = 0; j < rects.Count; j++)
                        {
                            if (j == i || !fullGround[j]) continue;
                            var o = rects[j];
                            bool rowsMeet = o.yMax > Math.Max(b.y0, own.yMin) + 1f && o.yMin < Math.Min(b.y1, own.yMax) - 1f;
                            bool colsMeet = o.xMax > Math.Max(b.x0, own.xMin) + 1f && o.xMin < Math.Min(b.x1, own.xMax) - 1f;
                            if (rowsMeet && b.x0 < own.xMin && o.xMax <= own.xMin + 1f && o.xMax > b.x0) t0x = Math.Max(t0x, own.xMin);
                            if (rowsMeet && b.x1 > own.xMax && o.xMin >= own.xMax - 1f && o.xMin < b.x1) t1x = Math.Min(t1x, own.xMax);
                            if (colsMeet && b.y0 < own.yMin && o.yMax <= own.yMin + 1f && o.yMax > b.y0) t0y = Math.Max(t0y, own.yMin);
                            if (colsMeet && b.y1 > own.yMax && o.yMin >= own.yMax - 1f && o.yMin < b.y1) t1y = Math.Min(t1y, own.yMax);
                        }
                        if (t0x != b.x0 || t0y != b.y0 || t1x != b.x1 || t1y != b.y1) trims[c] = (t0x, t0y, t1x, t1y);
                    }
                if (_whyOn)
                    foreach (var (c, b) in groups)
                    {
                        if (_whyAt.x < b.x0 || _whyAt.x > b.x1 || _whyAt.y < b.y0 || _whyAt.y > b.y1 || (b.x1 - b.x0 < _whyMin && b.y1 - b.y0 < _whyMin)) continue;
                        string solid = p.Alpha.TryGetValue(c, out float sa) ? sa.ToString("0.00") : "not measured";
                        string note = $"map {maps[i].r.dfkf}{(centre ? " (current)" : "")} {mf.gameObject.name} piece {c} x {b.x0:0}..{b.x1:0} y {b.y0:0}..{b.y1:0} solid {solid}: " +
                                      (hide.Contains(c) ? "HIDDEN, " + (why != null && why.TryGetValue(c, out var w) ? w : "rule not named") : "drawn") +
                                      (l.Cuts.ContainsKey(c) ? ", cut asked" : "");
                        if (WhyNotes.Count < 4000) WhyNotes.Add(note);
                        if (_trace) TraceMain("why: " + note);
                    }
                // A submesh with every piece hidden is still one draw call each frame: the gate takes its material.
                if (!centre && (l.Sortable || l.Foreground || l.Background)) GateCut(mf, p, hide);
                Spend("rules.gate", tBack);
                bool sameTrims = (p.Trims?.Count ?? 0) == trims.Count;
                if (sameTrims) foreach (var kv in trims) if (!p.Trims.TryGetValue(kv.Key, out var w) || w != kv.Value) { sameTrims = false; break; }
                if ((p.Hidden == null ? hide.Count == 0 : p.Hidden.SetEquals(hide)) && sameTrims) continue;
                // Only a mesh whose hidden pieces changed is written again, from its whole vertices.
                long t2 = Clock();
                changed++;
                var from = Whole();
                var fromUv = WholeUv();
                if (hide.Count == 0 && (trims.Count == 0 || fromUv == null))
                {
                    p.Trims = null;
                    SetVertices(mesh, from);
                    Wrote(mesh);
                    try { mesh.RecalculateBounds(); } catch { }
                    if (fromUv != null) SetUv(mesh, fromUv);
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
                var verts = LentCopy(ScratchV3, from);
                var uvs = LentCopy(ScratchV2, fromUv);
                // The point is the middle of the map's own rectangle, not the piece's own corner: a hidden piece
                // beyond the map would stretch the mesh's bounds over the next maps, and Unity would draw the
                // whole layer whenever any of that was on screen.
                var first = new Dictionary<int, int>();
                var layerAt = mf.transform.position;
                float px = (rects[i].xMin + rects[i].xMax) / 2 - layerAt.x, py = (rects[i].yMin + rects[i].yMax) / 2 - layerAt.y;
                for (int v = 0; v < verts.Length; v++)
                {
                    int c = comp[v];
                    if (!hide.Contains(c)) continue;
                    if (!first.TryGetValue(c, out var f)) first[c] = f = v;
                    var pt = verts[f]; pt.x = px; pt.y = py;
                    verts[v] = pt;
                    if (uvs != null) uvs[v] = uvs[f];
                }
                if (uvs != null && trims.Count > 0) TrimPieces(verts, uvs, comp, trims, layerAt);
                p.Trims = uvs != null && trims.Count > 0 ? trims : null;
                SetVertices(mesh, verts);
                Wrote(mesh);
                // Unity does not recompute the bounds for new vertices; stale ones keep the layer drawn off screen.
                try { mesh.RecalculateBounds(); } catch { }
                if (uvs != null) SetUv(mesh, uvs);
                GiveBack(ScratchV3, verts); GiveBack(ScratchV2, uvs);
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
            LastCull = $"maps {maps.Count} meshes {meshes} pieces {pieces} margin hidden {margin} (kept {MarginsKept}: {FaintNoted} clear pieces, {OrphanMargins} drawn by no other map) ground both maps paint {sharedKept} soft lights feathered {softFeathered} ground faded {groundFaded} beyond hidden {beyond} tall cut {cropped} sketches kept {sketched} light hidden {light} frames hidden {frames} translucent hidden {haze} backdrops feathered {feathered} (solid {string.Join(",", FeatherSolids.Values.Select(v => v.ToString("0.000")))}) objects hidden {objects}; meshes written {changed} copies made {made} of {Crops.Count}; layers unchanged {skipped}";
            t0 = Clock();
            if (_trace || sb != null) MelonLogger.Msg("[OpenWorld] cull: " + LastCull);
            sb?.AppendLine(LastCull);
            Spend("cull.log", t0); t0 = Clock();
            GateCullEnd();
            Spend("cull.gate", t0); t0 = Clock();
            StencilSync(maps, rects, layers, fullGround);
            Spend("cull.stencil", t0); t0 = Clock();
            BackdropCullEnd(maps);
            Spend("cull.backdrops", t0); t0 = Clock();
            OverlayCullEnd();
            Spend("cull.overlays", t0); t0 = Clock();
            try { VeilCullEnd(maps); } catch (Exception ex) { VeilNote = "failed: " + ex.Message; }
            Spend("cull.veils", t0);
            if (sb != null) sb.AppendLine("stencil: " + _stencilNote);
            if (putOff > 0) { _cullAgain = true; CullsCut++; LayersPutOff += putOff; }
            if (sb == null) { _centreLeft = centrePutOff; _centreLeftFrame = _frame; }
            if (staleHere) _cullAgain = true;
            if (sb == null && CullHist.Count < 4000)
                CullHist.Add($"{_frame} {_cullReason} maps {maps.Count} layers {meshes} kept {skipped} putoff {putOff} ruled {meshes - skipped - putOff}{(staleHere ? " stale" : "")}");
            if (putOff > 0 && keep != null && sb == null)
            {
                keep.Standing ??= standingIdx; keep.Ground ??= groundIdx;
                _lastRead = keep;
            }
            if (sb != null) { sb.AppendLine($"culls cut short {CullsCut}, layers put off {LayersPutOff}; alpha reads asked {AlphaReadsAsked}, failed {AlphaReadsFailed}, waiting {AlphaPending.Count}; layers changed since read {StaleLayers} ({RedrawnLeftOut} animated left out), {StaleMeshes.Count} waiting to be read again; reads reused {ReadsReused}; layer lists made {LayerListsMade}; meshes read {PiecesRead} in {ReadMs:0} ms, slowest {SlowestRead.ms:0.0} ms ({SlowestRead.subs} submeshes, {SlowestRead.verts} vertices, {SlowestRead.idx} indices)"); sb.AppendLine(GateReport()); sb.AppendLine($"ground trimmed {TrimsDone}"); foreach (var n in TrimNotes) sb.AppendLine(n); }
        }

        internal static void Uncull()
        {
            ClearCrops();
            ClearBackdrops();
            ClearOverlays();
            ClearVeils();
            if (StencilWriters.Count > 0 || StencilTouched.Count > 0) StencilOff();
            foreach (var (ptr, mesh) in Touched)
            {
                if (mesh == null) continue;
                if (Original.TryGetValue(ptr, out var v)) { SetVertices(mesh, v); Wrote(mesh); }
                if (OriginalUv.TryGetValue(ptr, out var u)) SetUv(mesh, u);
            }
            foreach (var p in PieceCache.Values) { p.Hidden = null; p.Trims = null; p.RuleDone = false; }
            GiveSubmeshesBack();
            ShowOwnLayers();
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
                try { part = Managed(mesh.GetIndices(s)); }
                catch (NotSupportedException) { part = Managed(mesh.GetTriangles(s)); }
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
                var verts = Managed(mesh.vertices);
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

        /// <summary>matshare: materials drawn by more than one map (a queue given in one map reaches the other).</summary>
        internal static void SharedMaterials(StringBuilder sb)
        {
            var main = Main();
            var all = new List<(long id, MapRenderer r)> { (main.dfkf, main) };
            all.AddRange(ByMap.Where(kv => kv.Value != null && kv.Key != main.dfkf).Select(kv => (kv.Key, kv.Value)));
            var users = new Dictionary<IntPtr, (Material m, List<string> where)>();
            foreach (var (id, r) in all)
            {
                if (r.dfkh == null) continue;
                foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats = rend.sharedMaterials;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        var m = mats[s];
                        if (m == null) continue;
                        if (!users.TryGetValue(m.Pointer, out var u)) users[m.Pointer] = u = (m, new List<string>());
                        u.where.Add($"{id}:{rend.gameObject.name}#{s}");
                    }
                }
            }
            int shared = 0;
            foreach (var (m, where) in users.Values)
            {
                var maps = where.Select(w => w.Split(':')[0]).Distinct().ToList();
                if (maps.Count < 2) continue;
                shared++;
                if (shared <= 25) sb.AppendLine($"{m.name} q {m.renderQueue}: {string.Join(" ", where.Take(6))}{(where.Count > 6 ? " ..." : "")}");
            }
            sb.AppendLine($"materials {users.Count}, drawn by more than one map {shared}");
        }

        /// <summary>at &lt;x&gt; &lt;y&gt; [minSize]: everything drawn over a world point: decor pieces of every map, then renderers.</summary>
        private static string[] _atWatchArgs;
        private static int _atWatchFrames;
        private static long _atWatchFrom;
        private static readonly List<string> AtWatchLines = new List<string>();

        /// <summary>Console "atwatch": what covers a point, frame after frame from a change of the current map.</summary>
        private static void AtWatchTick()
        {
            if (_atWatchFrames <= 0 || _centerId == _atWatchFrom || Main() == null) return;
            var sb = new StringBuilder();
            try { PiecesAt(_atWatchArgs, sb); } catch (Exception ex) { sb.AppendLine("error " + ex.Message); }
            foreach (var line in sb.ToString().Split('\n'))
                if (line.Trim().Length > 0 && !line.Contains("'OpenWorld stencil")) AtWatchLines.Add($"t{_frame} {line.Trim()}");
            _atWatchFrames--;
        }

        internal static void PiecesAt(string[] a, StringBuilder sb)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            float x = float.Parse(a[1], inv), y = float.Parse(a[2], inv), min = a.Length > 3 ? float.Parse(a[3], inv) : 300f;
            var main = Main();
            var all = new List<(string id, GameObject root)> { (main.dfkf.ToString(), main.dfkh) };
            all.AddRange(ByMap.Where(kv => kv.Value != null && kv.Key != main.dfkf).Select(kv => (kv.Key.ToString(), kv.Value.dfkh)));
            // The ghost's layers too (the map just left, drawn on its own meshes with copies of its materials).
            if (_ghost != null) all.Add(("ghost " + _ghostId, _ghost));
            // And whatever else is drawn under a root of the mod's naming (the shadow of the map left, the shield of the
            // one being entered): during a crossing they are in neither list.
            try
            {
                var known = new HashSet<IntPtr>(all.Where(x => x.root != null).Select(x => x.root.transform.Pointer));
                foreach (var t in SceneRoots())
                    if (t != null && (t.name.StartsWith("shadow_") || t.name.StartsWith("map_")) && !known.Contains(t.Pointer) && t.gameObject.activeInHierarchy)
                        all.Add(("root " + t.name, t.gameObject));
            }
            catch { }
            foreach (var (id, root) in all)
            {
                if (root == null) continue;
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null || !mesh.isReadable) continue;
                    var verts = Managed(mesh.vertices);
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
                    // The render queue of the submesh each listed piece is drawn in (the client sorts standing pieces by it).
                    var queueOf = new Dictionary<int, string>();
                    try
                    {
                        var smats = rend != null ? rend.sharedMaterials : null;
                        for (int sm = 0; sm < mesh.subMeshCount; sm++)
                        {
                            var ids = mesh.GetIndices(sm);
                            string q = smats != null && sm < smats.Length && smats[sm] != null ? smats[sm].renderQueue.ToString() : "-";
                            // A material clipped to a map's number (Stencil.cs) says so: a decor piece must not be.
                            if (q != "-")
                                try
                                {
                                    float comp8 = smats[sm].HasProperty("_StencilComp") ? smats[sm].GetFloat("_StencilComp") : 8f;
                                    if (comp8 != 8f && comp8 != 0f) q += $" CLIPPED to {smats[sm].GetFloat("_StencilRef"):0} (test {comp8:0}) #{smats[sm].GetInstanceID() & 0xfffff}";
                                }
                                catch { }
                            // In the ghost: which texture the slot's copy draws with (a copy out of date drew another page).
                            if (q != "-")
                                try { var tx = smats[sm].mainTexture; q += "/" + (tx != null ? $"{tx.name}:{tx.GetInstanceID()}:{tx.width}" : "no texture"); } catch { q += "/?"; }
                            for (int k = 0; k + 2 < ids.Length; k += 3)
                            {
                                int a0 = ids[k], a1 = ids[k + 1];
                                if (a0 == a1) continue;
                                int cc = comp[a0];
                                if (listed.Contains(cc) && !queueOf.ContainsKey(cc)) queueOf[cc] = $"{q}@{sm}";
                            }
                        }
                    }
                    catch { }
                    foreach (var (c, b) in g)
                        if (listed.Contains(c))
                            sb.AppendLine($"map {id} {mf.gameObject.name} piece {c} solid {(alphas.TryGetValue(c, out var al) ? al.ToString("0.00") : "?")} verts {b.n} x {b.x0:0}..{b.x1:0} y {b.y0:0}..{b.y1:0} order {(rend != null ? rend.sortingOrder : 0)} queue {(queueOf.TryGetValue(c, out var qq) ? qq : "hidden")} on {mf.gameObject.activeInHierarchy}{(rend != null && !rend.enabled ? " RENDERER OFF" : "")}{(rend != null && rend.forceRenderingOff ? " forced off" : "")}");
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
                sb.AppendLine($"renderer {rend.GetIl2CppType().Name} '{n}' root '{rend.transform.root.name}' parent '{(rend.transform.parent != null ? rend.transform.parent.name : "-")}' x {bd.min.x:0}..{bd.max.x:0} y {bd.min.y:0}..{bd.max.y:0} order {rend.sortingOrder} slayer {rend.sortingLayerID} z {rend.transform.position.z:0.##} layer {rend.gameObject.layer} shader {(m != null && m.shader != null ? m.shader.name : "-")} queue {(m != null ? m.renderQueue : 0)}");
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
