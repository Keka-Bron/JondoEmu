using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Depth inside a neighbour. On its own map the client orders decor and actors in one sequence, by cell: every
    /// piece of the sortable layer and every entity gets the next render queue (MapRenderer LateUpdate). It does so
    /// for one map, the current one, and with every entity it knows: a neighbour's pieces are never ordered, and a
    /// neighbour's actors get a place among the current map's pieces.
    /// </summary>
    /// <remarks>
    /// So the mod orders each neighbour the same way, with what stands on it: the neighbour's actors (the aliases
    /// of Actors.cs), its animated elements and interactives, and the pieces of its sortable mesh. The cell of
    /// every piece, and its place among the things of that cell, is in the map's own data (CellsOf), with those of
    /// its interactive and animated things: a neighbour is ordered with the very numbers the client would use, so a
    /// map looks the same before and after the player steps off it. Before, a piece's cell was guessed from the
    /// bottom of its box, and a tower that the client draws behind the bushes at its foot came in front of them the
    /// moment its map became a neighbour. That guess is kept for a map whose data cannot be read. The map's sorting
    /// order (Scenery) keeps the maps apart, so the queues of one map never meet another's.
    /// </remarks>
    public partial class OpenWorldMod
    {
        private const int FirstQueue = 3011, LastQueue = 4900;      // the client starts its sequence at 3011
        private static bool _orderNeighbours = true;
        private static float _pieceUp = 10.75f;

        private sealed class MapOrder
        {
            public IntPtr Mesh;             // the sortable mesh the keys were read from
            public int Culled;              // and how many times the mod had written that mesh then
            public int[] Keys;              // per submesh, the cell of its first piece
            public int[] Last;              // by the map's data: the key of its last piece (null when the keys are guessed)
            public int[] Counts;            // and where its pieces start in the map's list (one more entry than submeshes)
            public CellTable Cells;         // the map's data the keys were read from, or null: guessed from the boxes
            public int Span = 64;           // how many keys a row of cells takes
            public int[] Rows;              // the same as rows that never go back (the pieces are stored back to front)
            public long Signature;
            public Material[] Mats;         // the sortable layer's materials as last set (read again when fresh)
            public readonly List<(Material m, int q)> Given = new List<(Material, int)>();   // the actors' materials
        }
        private static readonly Dictionary<long, MapOrder> Orders = new Dictionary<long, MapOrder>();
        private static int _orderTurn;
        private static long _orderCentre;
        internal static bool _scaleWatch = true;
        private const int ScaleWatchFrames = 12;
        private static long _scaleHash, _scaleVersion;
        public static int ScaleChanges, HeldOrderSkips;
        public static string ScaleNote = "-";
        private static int _orderCentreFrame;
        private static readonly List<long> OrderSoon = new List<long>();
        public static int OrdersSoon;

        /// <summary>
        /// What the map's own data tells of its order: the client draws a map cell after cell, and in a cell each
        /// thing in its turn (pieces, interactive and animated things), with whoever stands on the cell last.
        /// </summary>
        private sealed class CellTable
        {
            public int[] Start;             // where each sortable piece starts in the index buffer, in the order drawn
            public int[] Key;               // its cell and its turn in the cell (CellKey)
            public readonly Dictionary<long, int> ById = new Dictionary<long, int>();      // interactive things, by their id
            public readonly List<(int gfx, float x, float y, int key)> Animated = new List<(int, float, float, int)>();
        }
        private static readonly Dictionary<long, CellTable> CellTables = new Dictionary<long, CellTable>();
        private static readonly Dictionary<IntPtr, int> StaticKeys = new Dictionary<IntPtr, int>();
        internal static bool _orderByData = true;
        private const int CellSpan = 64, ActorTurn = CellSpan - 1, RowSpan = 14 * CellSpan;
        public static int CellTablesRead, CellTablesOdd, KeysFromCells, StaticsByData, StaticsGuessed, PlacedInside;

        private static int CellKey(int cell, int turn) => cell * CellSpan + Math.Max(0, Math.Min(ActorTurn - 1, turn));

        /// <summary>The cell of the map's grid a place stands on (40 rows of 14).</summary>
        private static int CellOnGrid(float x, float y)
        {
            int row = Math.Max(0, Math.Min(39, (int)Math.Round((483.75f - y) / 21.5f)));
            int col = Math.Max(0, Math.Min(13, (int)Math.Round((x + 580.5f - (row & 1) * 43f) / 86f)));
            return row * 14 + col;
        }

        private static CellTable CellsOf(long mapId, MapRenderer r)
        {
            if (!_orderByData) return null;
            if (CellTables.TryGetValue(mapId, out var t)) return t.Start != null ? t : null;
            try
            {
                var md = r.dfkd ?? r.dfke ?? r.dfkt;
                var els = md?.elementIndices;
                var data = md?.mapData;
                if (els == null || data == null) return null;       // not loaded yet: asked again
                int n = els.Count;
                t = new CellTable { Start = new int[n], Key = new int[n] };
                bool odd = n == 0;
                for (int i = 0; i < n; i++)
                {
                    var e = els[i];
                    t.Start[i] = e.ebcv; t.Key[i] = CellKey(e.ebct, e.ebcu);
                    if (i > 0 && (t.Start[i] < t.Start[i - 1] || t.Key[i] < t.Key[i - 1])) odd = true;
                }
                var inter = data.interactiveElements;
                if (inter != null)
                    for (int i = 0; i < inter.Count; i++)
                    {
                        var e = inter[i];
                        if (e == null) continue;
                        var still = e.TryCast<Il2CppEditor.AleCore.Data.ClientInteractiveElementTransform>();
                        if (still != null) { t.ById[still.interactionId] = CellKey(still.cellId, still.innerCellRenderOrder); continue; }
                        var moving = e.TryCast<Il2CppEditor.AleCore.Data.ClientInteractiveAnimatedElementTransform>();
                        if (moving != null) t.ById[moving.interactionId] = CellKey(moving.cellId, moving.innerCellRenderOrder);
                    }
                var boxes = data.boundingBoxes;
                if (boxes != null)
                    for (int i = 0; i < boxes.Count; i++)
                    {
                        var e = boxes[i];
                        if (e != null && !t.ById.ContainsKey(e.interactionId)) t.ById[e.interactionId] = CellKey(e.cellId, e.innerCellRenderOrder);
                    }
                var animated = data.animatedElements;
                if (animated != null)
                    for (int i = 0; i < animated.Count; i++)
                    {
                        var e = animated[i];
                        if (e != null) t.Animated.Add((e.gfxId, e.transform.m31, e.transform.m32, CellKey(e.cellId, e.innerCellRenderOrder)));
                    }
                // Not stored in the order it is drawn (never seen): the boxes tell instead.
                if (odd) { CellTablesOdd++; t.Start = null; t.Key = null; }
                CellTablesRead++;
                if (CellTables.Count > 96) CellTables.Clear();
                CellTables[mapId] = t;
                return t.Start != null ? t : null;
            }
            catch (Exception ex)
            {
                if (_frame % 300 == 0) MelonLoader.MelonLogger.Warning("[OpenWorld] order: the map's data of " + mapId + ": " + ex.Message);
                return null;
            }
        }

        internal static bool _splitCells = true;
        public static int LayersSplit, SubmeshesAdded, SplitsRefused;
        internal static string SplitNote = "none";
        private static readonly HashSet<int> SplitDone = new HashSet<int>();

        /// <summary>
        /// A neighbour's sortable layer, cut cell by cell. The game stores a layer's pieces in drawing order and
        /// draws each run of pieces that share a picture in one go; its own renderer cuts those runs wherever
        /// something stands between two pieces. A neighbour is not drawn by that renderer, and its runs stayed
        /// whole: a cart whose place fell inside one could only go before all of it or after all of it, and stood
        /// behind the bush it is in front of for as long as the pieces in view tipped the choice that way (it
        /// vanished at a crossing and came back seconds later). The runs are cut once, when the map is placed: at
        /// every change of cell (whoever stands on a cell is drawn after all of it) and, inside a cell, at the
        /// place of each thing of the map's data. Every thing then falls between two draws.
        /// </summary>
        private static bool SplitByCell(long mapId, MapRenderer r)
        {
            if (!_splitCells || !_orderByData || ReferenceEquals(r, null)) return false;
            try
            {
                var mesh = r.dfkj; var rend = r.dfkk;
                if (!Alive(mesh) || !Alive(rend) || !mesh.isReadable) return false;
                var t = CellsOf(mapId, r);
                if (t == null) return false;                       // its data not read yet, or not in drawing order
                if (!SplitDone.Add(mesh.GetInstanceID())) return false;
                if (SplitDone.Count > 512) { SplitDone.Clear(); SplitDone.Add(mesh.GetInstanceID()); }
                int subs = mesh.subMeshCount, n = t.Start.Length;
                var mats = WholeMaterials(rend);
                if (mats.Length != subs || n == 0) { SplitsRefused++; return false; }
                var things = new List<int>(t.ById.Values);
                foreach (var a in t.Animated) things.Add(a.key);
                things.Sort();
                var starts = new List<int>(n); var ends = new List<int>(n); var slot = new List<int>(n);
                var bases = new int[subs];
                int e = 0;
                for (int s = 0; s < subs; s++)
                {
                    var d = mesh.GetSubMesh(s);
                    int start = d.indexStart, end = d.indexStart + d.indexCount;
                    if (d.topology != MeshTopology.Triangles) { SplitsRefused++; return false; }
                    bases[s] = d.baseVertex;
                    starts.Add(start); slot.Add(s);
                    while (e < n && t.Start[e] < start) e++;
                    // A run that does not begin where a piece does is not one this reading understands.
                    if (end > start && (e >= n || t.Start[e] != start)) { SplitsRefused++; SplitNote = $"{mapId}: submesh {s} begins at {start}, no piece does"; return false; }
                    int prev = e < n ? t.Key[e] : 0;
                    for (e++; e < n && t.Start[e] < end; e++)
                    {
                        int key = t.Key[e];
                        bool cut = key / CellSpan != prev / CellSpan;
                        if (!cut)
                        {
                            int lo = 0, hi = things.Count;
                            while (lo < hi) { int mid = (lo + hi) / 2; if (things[mid] < prev) lo = mid + 1; else hi = mid; }
                            cut = lo < things.Count && things[lo] < key;
                        }
                        if (cut) { ends.Add(t.Start[e]); starts.Add(t.Start[e]); slot.Add(s); }
                        prev = key;
                    }
                    ends.Add(end);
                }
                int m = starts.Count;
                if (m == subs) return false;
                var bounds = mesh.bounds;
                mesh.subMeshCount = m;
                for (int i = 0; i < m; i++)
                {
                    var cutRun = new UnityEngine.Rendering.SubMeshDescriptor(starts[i], ends[i] - starts[i], MeshTopology.Triangles);
                    cutRun.baseVertex = bases[slot[i]];
                    mesh.SetSubMesh(i, cutRun);
                }
                mesh.bounds = bounds;
                var cutMats = new Material[m];
                for (int i = 0; i < m; i++) cutMats[i] = mats[slot[i]];
                rend.sharedMaterials = cutMats; _matVersion++;
                // Whatever was read of the layer as it was is read again.
                if (PieceCache.TryGetValue(mesh.Pointer, out var was)) { SubPieces.Remove(was); PieceCache.Remove(mesh.Pointer); }
                StencilMatsOf.Remove(rend.Pointer);
                if (Orders.TryGetValue(mapId, out var order)) { order.Keys = null; order.Mats = null; }
                LayersSplit++; SubmeshesAdded += m - subs;
                SplitNote = $"{mapId}: {subs} runs cut into {m} ({n} pieces, {things.Count} things)";
                return true;
            }
            catch (Exception ex)
            {
                SplitsRefused++; SplitNote = mapId + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>The key of an interactive or animated thing of the map, by its name (its id, or its picture and place).</summary>
        private static bool StaticKey(CellTable t, Transform o, string name, float x, float y, out int key)
        {
            if (StaticKeys.TryGetValue(o.Pointer, out key)) return key >= 0;
            bool found = false;
            key = -1;
            if (long.TryParse(name, out long id)) found = t.ById.TryGetValue(id, out key);
            else
            {
                // "entity_animated_element_<picture>_<id>": an id above zero is an interactive thing's.
                int u = name.LastIndexOf('_');
                if (u > 0 && long.TryParse(name.Substring(u + 1), out id) && id > 0) found = t.ById.TryGetValue(id, out key);
                int u2 = u > 0 ? name.LastIndexOf('_', u - 1) : -1;
                if (!found && u2 >= 0 && int.TryParse(name.Substring(u2 + 1, u - u2 - 1), out int gfx))
                {
                    float best = 4f;
                    foreach (var a in t.Animated)
                    {
                        float d = Math.Abs(a.x - x) + Math.Abs(a.y - y);
                        if (a.gfx == gfx && d < best) { best = d; key = a.key; found = true; }
                    }
                }
            }
            if (!found) key = -1;
            if (StaticKeys.Count > 8000) StaticKeys.Clear();
            StaticKeys[o.Pointer] = key;
            if (found) StaticsByData++; else StaticsGuessed++;
            return found;
        }

        /// <summary>Per submesh of a neighbour's sortable mesh, the key of the first piece it shows, by the map's data.</summary>
        private static bool KeysByCell(CellTable t, Mesh mesh, MapOrder order)
        {
            var pieces = PiecesOf(mesh);
            int subs = SubMeshCountOf(mesh);
            if (pieces.Comp == null || pieces.Tris == null || pieces.SubStart == null || pieces.IndexStart == null || pieces.SubStart.Length != subs + 1) return false;
            var verts = GetVerticesLent(mesh);
            try { return KeysByCell(t, mesh, order, pieces, subs, verts); }
            finally { GiveBack(ScratchV3, verts); }
        }

        private static bool KeysByCell(CellTable t, Mesh mesh, MapOrder order, MeshPieces pieces, int subs, Vector3[] verts)
        {
            if (verts.Length != pieces.Comp.Length) return false;
            // Which pieces show: one the cull hid is a single point.
            int nv = verts.Length;
            var comp = pieces.Comp;
            PieceBoxes(verts, nv, comp);
            var bx0 = _bx0; var by0 = _by0; var bx1 = _bx1; var by1 = _by1;
            var keys = new int[subs]; var last = new int[subs]; var counts = new int[subs + 1];
            int n = t.Start.Length, i = 0, prev = 0;
            for (int s = 0; s < subs; s++)
            {
                int start = pieces.IndexStart[s], end = start + pieces.SubStart[s + 1] - pieces.SubStart[s];
                while (i < n && t.Start[i] < start) i++;
                counts[s] = i;
                int first = int.MinValue, final = int.MinValue;
                for (; i < n && t.Start[i] < end; i++)
                {
                    int c = comp[pieces.Tris[pieces.SubStart[s] + t.Start[i] - start]];
                    if (bx1[c] - bx0[c] <= 0.01f && by1[c] - by0[c] <= 0.01f) continue;
                    if (first == int.MinValue) first = t.Key[i];
                    final = t.Key[i];
                }
                // A submesh that shows nothing takes the key before it: nothing is told apart by it.
                keys[s] = first != int.MinValue ? first : prev;
                last[s] = final != int.MinValue ? final : prev;
                prev = last[s];
            }
            counts[subs] = i;
            order.Keys = keys; order.Last = last; order.Counts = counts; order.Cells = t; order.Span = RowSpan;
            KeysFromCells++;
            return true;
        }

        /// <summary>
        /// Where a thing with that key goes among the submeshes, by the map's data: after every submesh that starts
        /// at or before it. One submesh can hold pieces on both sides of it (pieces that share a material are one
        /// draw): then it goes on the side that leaves fewer of them out of order.
        /// </summary>
        private static int PlaceByCell(MapOrder order, int key)
        {
            var keys = order.Keys;
            int lo = 0, hi = keys.Length;
            while (lo < hi) { int mid = (lo + hi) / 2; if (keys[mid] <= key) lo = mid + 1; else hi = mid; }
            if (lo > 0 && order.Last[lo - 1] > key)
            {
                PlacedInside++;
                var t = order.Cells;
                int before = 0, after = 0;
                for (int i = order.Counts[lo - 1]; i < order.Counts[lo]; i++) { if (t.Key[i] <= key) before++; else after++; }
                if (after > before) return lo - 1;
            }
            return lo;
        }

        // An actor's materials, listed again every few seconds (a look can change): listing them, their "!= null"
        // and the renderers' material arrays each leave arrays or boxes in the game's heap, and the order of a
        // neighbour is worked out again whenever one of its actors takes a step.
        private const int ActorMatsFrames = 300;
        private static readonly Dictionary<IntPtr, (int Frame, Material[] Mats)> ActorMats = new Dictionary<IntPtr, (int, Material[])>();
        private static Material[] MaterialsOf(Transform t)
        {
            if (ActorMats.TryGetValue(t.Pointer, out var c) && _frame - c.Frame < ActorMatsFrames) return c.Mats;
            var list = new List<Material>();
            foreach (var actor in t.GetComponentsInChildren<Renderer>(true))
                foreach (var m in actor.sharedMaterials)
                    if (m != null) list.Add(m);
            var mats = list.ToArray();
            if (ActorMats.Count > 4000) ActorMats.Clear();
            ActorMats[t.Pointer] = (_frame, mats);
            return mats;
        }
        public static int OrdersMade, QueuesGivenBack, PiecesUnshared, KeysFromReading, ScalesByData;

        /// <summary>Per submesh of a neighbour's sortable mesh, the cell its first piece stands on (map coordinates).</summary>
        private static int[] PieceKeys(Mesh mesh)
        {
            var verts = GetVerticesLent(mesh);
            try { return PieceKeys(mesh, verts); }
            finally { GiveBack(ScratchV3, verts); }
        }

        // Each piece's box, worked out into arrays kept from one call to the next: new ones each time were five
        // arrays as long as the mesh's vertices (a big layer's on the large object heap) at every reading of a
        // neighbour's order. Only the first nv entries are meant; met is cleared for them.
        private static float[] _bx0 = new float[0], _by0 = new float[0], _bx1 = new float[0], _by1 = new float[0];
        private static bool[] _met = new bool[0];
        private static int[] _seenIn = new int[0];
        private static void PieceBoxes(Vector3[] verts, int nv, int[] comp)
        {
            if (_bx0.Length < nv)
            {
                int n = Math.Max(nv, _bx0.Length * 2);
                _bx0 = new float[n]; _by0 = new float[n]; _bx1 = new float[n]; _by1 = new float[n];
                _met = new bool[n]; _seenIn = new int[n];
            }
            Array.Clear(_met, 0, nv);
            var bx0 = _bx0; var by0 = _by0; var bx1 = _bx1; var by1 = _by1; var met = _met;
            for (int v = 0; v < nv; v++)
            {
                var w = verts[v]; int c = comp[v];
                if (!met[c]) { met[c] = true; bx0[c] = w.x; by0[c] = w.y; bx1[c] = w.x; by1[c] = w.y; continue; }
                if (w.x < bx0[c]) bx0[c] = w.x; if (w.y < by0[c]) by0[c] = w.y;
                if (w.x > bx1[c]) bx1[c] = w.x; if (w.y > by1[c]) by1[c] = w.y;
            }
        }

        private static int[] PieceKeys(Mesh mesh, Vector3[] verts)
        {
            // The pieces the cull hid are one point each (a margin piece that stands on another map): not counted.
            var off = Baked.TryGetValue(mesh.Pointer, out var b) ? b.off : default(Vector3);
            // The cull read the mesh's pieces already (the same index buffer, so the same pieces).
            var pieces = PiecesOf(mesh);
            var comp = pieces.Comp != null && pieces.Comp.Length == verts.Length ? pieces.Comp : Components(verts.Length, Indices(mesh));
            var keys = new int[mesh.subMeshCount];
            // The cull's reading holds the index buffer too (the mod never rewrites a layer's indices): each piece's box
            // is taken once from the vertices as they are now, and each submesh looks at the pieces its triangles
            // reach. Asking the mesh for every submesh's indices and boxing each index in a table took 3-4 ms at
            // every cut of a neighbour.
            if (ReferenceEquals(comp, pieces.Comp) && pieces.Tris != null && pieces.SubStart != null && pieces.SubStart.Length == keys.Length + 1)
            {
                int nv = verts.Length;
                PieceBoxes(verts, nv, comp);
                var bx0 = _bx0; var by0 = _by0; var bx1 = _bx1; var by1 = _by1;
                var seenIn = _seenIn;
                Array.Clear(seenIn, 0, nv);
                var tris = pieces.Tris;
                for (int s = 0; s < keys.Length; s++)
                {
                    int key = int.MaxValue;
                    for (int i = pieces.SubStart[s]; i < pieces.SubStart[s + 1]; i++)
                    {
                        int c = comp[tris[i]];
                        if (seenIn[c] == s + 1) continue;
                        seenIn[c] = s + 1;
                        if (bx1[c] - bx0[c] > 0.01f || by1[c] - by0[c] > 0.01f)
                            key = Math.Min(key, SortKey((bx0[c] + bx1[c]) / 2 - off.x, by0[c] + _pieceUp - off.y));
                    }
                    keys[s] = key != int.MaxValue ? key : s > 0 ? keys[s - 1] : 0;
                }
                KeysFromReading++;
                if (_keysCheck)
                {
                    var slow = SlowKeys(mesh, verts, comp, off);
                    for (int s = 0; s < keys.Length; s++) if (slow[s] != keys[s]) { KeysDiffer++; break; }
                    KeysChecked++;
                }
                return keys;
            }
            return SlowKeys(mesh, verts, comp, off);
        }

        internal static bool _keysCheck;
        public static int KeysChecked, KeysDiffer;
        private static int[] SlowKeys(Mesh mesh, Vector3[] verts, int[] comp, Vector3 off)
        {
            var keys = new int[mesh.subMeshCount];
            var box = new Dictionary<int, (float x0, float y0, float x1, float y1)>();
            for (int s = 0; s < keys.Length; s++)
            {
                int[] idx;
                try { idx = Managed(mesh.GetIndices(s)); }
                catch (NotSupportedException) { idx = Managed(mesh.GetTriangles(s)); }
                box.Clear();
                foreach (int i in idx)
                {
                    var v = verts[i];
                    int c = comp[i];
                    box[c] = box.TryGetValue(c, out var x) ? (Math.Min(x.x0, v.x), Math.Min(x.y0, v.y), Math.Max(x.x1, v.x), Math.Max(x.y1, v.y)) : (v.x, v.y, v.x, v.y);
                }
                int key = int.MaxValue;
                foreach (var x in box.Values)
                    if (x.x1 - x.x0 > 0.01f || x.y1 - x.y0 > 0.01f)
                        key = Math.Min(key, SortKey((x.x0 + x.x1) / 2 - off.x, x.y0 + _pieceUp - off.y));
                keys[s] = key != int.MaxValue ? key : s > 0 ? keys[s - 1] : 0;
            }
            return keys;
        }

        /// <summary>Where an actor on a cell goes among the pieces: before the piece that leaves the fewest out of order.</summary>
        private static int PlaceAmong(int[] keys, int cell)
        {
            int cost = 0;
            for (int s = 0; s < keys.Length; s++) if (keys[s] <= cell) cost++;
            int best = cost, at = 0;
            for (int p = 0; p < keys.Length; p++)
            {
                cost += keys[p] > cell ? 1 : -1;
                if (cost < best) { best = cost; at = p + 1; }
            }
            return at;
        }

        private static readonly List<(Transform t, int cell)> OrderActors = new List<(Transform, int)>();

        private static readonly HashSet<IntPtr> GatheredRoots = new HashSet<IntPtr>(), GatheredThings = new HashSet<IntPtr>();
        private static void GatherActors(long mapId, MapRenderer r, Vector3 off, CellTable cells = null)
        {
            OrderActors.Clear();
            // Each thing once: a map's two roots can be the same object, and its other roots list them again. Met
            // three times, a thing took three queues and kept the lowest (the giving back goes through them backwards).
            GatheredRoots.Clear(); GatheredThings.Clear();
            foreach (var a in Aliased.Values)
                if (a.Map == mapId && !ReferenceEquals(a.T, null) && GatheredThings.Add(a.T.Pointer))
                {
                    Vector3 at; try { at = PositionOf(a.T); } catch { continue; }
                    // Whoever stands on a cell is drawn after everything of that cell.
                    OrderActors.Add((a.T, cells != null ? CellOnGrid(at.x - off.x, at.y - off.y) * CellSpan + ActorTurn : SortKey(at.x - off.x, at.y - off.y)));
                }
            void Roots(Transform root)
            {
                if (!Alive(root) || !GatheredRoots.Add(root.Pointer)) return;
                foreach (var c in ChildrenOf(root))
                {
                    string name;
                    try { name = NameCached(c); } catch { continue; }
                    if (name != "AnimatedObjectRoot" && name != "InteractiveRoot") continue;
                    foreach (var o in ChildrenOf(c, 0, true))
                    {
                        if (!GatheredThings.Add(o.Pointer)) continue;
                        Vector3 at;
                        try { at = PositionOf(o); } catch { continue; }
                        if (cells == null) { OrderActors.Add((o, SortKey(at.x - off.x, at.y - off.y))); continue; }
                        // Its cell is in the map's data (its place is where its picture starts, often rows away).
                        string oname;
                        try { oname = NameCached(o); } catch { continue; }
                        OrderActors.Add((o, StaticKey(cells, o, oname, at.x - off.x, at.y - off.y, out int key) ? key : CellOnGrid(at.x - off.x, at.y - off.y) * CellSpan + ActorTurn));
                    }
                }
            }
            var (ra, rb) = MapRoots(r);
            Roots(ra);
            Roots(rb);
            if (OtherRoots.TryGetValue(mapId, out var list))
                foreach (var t in list) Roots(t);
        }

        /// <summary>One neighbour's sequence: its pieces and what stands on it, each given the next queue.</summary>
        private static void OrderNeighbour(long mapId, MapRenderer r)
        {
            // Each frame for one neighbour: "== null", isReadable and subMeshCount come back boxed through the
            // bridge, so they are asked only when the mesh is another one.
            var mesh = r.dfkj;
            var rend = r.dfkk;
            if (!Alive(mesh) || !Alive(rend) || !Wanted.TryGetValue(mapId, out var off)) return;
            if (!Orders.TryGetValue(mapId, out var order)) Orders[mapId] = order = new MapOrder();
            if (order.Mesh != mesh.Pointer && !mesh.isReadable) return;
            var cells = CellsOf(mapId, r);
            bool fresh = order.Keys == null || order.Mesh != mesh.Pointer || order.Culled != WritesOf(mesh) || !ReferenceEquals(order.Cells, cells) || (_frame % 60 == 0 && order.Keys.Length != mesh.subMeshCount);
            long tk = Clock();
            if (fresh)
            {
                if (cells == null || !KeysByCell(cells, mesh, order))
                {
                    order.Keys = PieceKeys(mesh); order.Last = null; order.Counts = null; order.Cells = null; order.Span = 64;
                    cells = null;
                }
                int span = order.Span;
                order.Rows = NeverBack(order.Keys.Select(k => k / span).ToArray());
                order.Mesh = mesh.Pointer;
                order.Culled = WritesOf(mesh);
            }
            cells = order.Cells;
            Spend("order.keys", tk); tk = Clock();
            GatherActors(mapId, r, off, cells);
            Spend("order.gather", tk);
            // Maps side by side are told apart by queue alone, so every map of a row counts on one scale: by rows
            // of cells, 20 queues a row. The row of the current map counts on the client's own, read from where
            // its entities stand in its sequence (looked at again now and then: they move).
            bool beside = CellOf(off).y == 0;
            // A map beside the current one counts on that map's scale: another current map is another scale.
            long signature = order.Keys.Length * 2 + (beside ? 1 + (_frame / 240) * 4L + _centerId * 1_000_033L + _scaleVersion * 7_919L : 0);
            foreach (var (t, cell) in OrderActors) signature = signature * 1000003 + (long)t.Pointer * 31L + cell;
            if (!fresh && signature == order.Signature) return;
            order.Signature = signature;
            tk = Clock();
            var scale = beside ? MainScale() : null;
            Spend("order.scale", tk);
            int Floor(int row) => scale == null ? FirstQueue + Math.Max(0, row + 20) * 20 : OnScale(scale, row);

            var keys = order.Keys;
            int rowSpan = order.Span;
            var placed = OrderActors.Select((a, i) => (a.t, a.cell, at: cells != null ? PlaceByCell(order, a.cell) : PlaceAmong(keys, a.cell), i))
                .OrderBy(a => a.at).ThenBy(a => a.cell).ThenBy(a => a.i).ToList();
            if (fresh || order.Mats == null) order.Mats = rend.sharedMaterials;
            var mats = order.Mats;
            var seen = new HashSet<IntPtr>();
            bool changed = false;
            order.Given.Clear();
            int q = FirstQueue, next = 0;
            for (int p = 0; p <= keys.Length; p++)
            {
                for (; next < placed.Count && placed[next].at == p; next++)
                {
                    q = Math.Min(LastQueue, Math.Max(q, Floor(placed[next].cell / rowSpan)));
                    foreach (var m in MaterialsOf(placed[next].t))
                    {
                        // Written without reading: a read comes back boxed through the bridge.
                        try { m.renderQueue = q; } catch { continue; }
                        order.Given.Add((m, q));
                        if (_watchedName != null) WatchWrite($"the order of {mapId} (place {placed[next].at} of {keys.Length}, cell key {placed[next].cell})", m, q);
                        if (q < LastQueue) q++;
                    }
                }
                if (p >= keys.Length || p >= mats.Length || ReferenceEquals(mats[p], null)) continue;
                q = Math.Min(LastQueue, Math.Max(q, Floor(order.Rows[p])));
                // One material drawing two pieces has one queue: the second piece gets a copy of its own.
                if (!seen.Add(mats[p].Pointer))
                {
                    var copy = new Material(mats[p]) { name = mats[p].name };
                    if (PivotOriginal.TryGetValue(mats[p].Pointer, out var pivots)) PivotOriginal[copy.Pointer] = (copy, pivots.original);
                    if (BendOriginal.TryGetValue(mats[p].Pointer, out var bends)) BendOriginal[copy.Pointer] = (copy, bends.original);
                    mats[p] = copy;
                    seen.Add(copy.Pointer);
                    changed = true;
                    PiecesUnshared++;
                }
                try { mats[p].renderQueue = q; } catch { }
                if (q < LastQueue) q++;
            }
            if (changed) { rend.sharedMaterials = mats; _matVersion++; }
            OrdersMade++;
        }

        /// <summary>The nearest rows that never go back: pieces out of place (a roof's box ends above its cell) are evened out.</summary>
        private static int[] NeverBack(int[] rows)
        {
            var blocks = new List<(List<int> v, int median)>();
            foreach (int row in rows)
            {
                var cur = new List<int> { row };
                int median = row;
                while (blocks.Count > 0 && blocks[blocks.Count - 1].median > median)
                {
                    cur.AddRange(blocks[blocks.Count - 1].v);
                    blocks.RemoveAt(blocks.Count - 1);
                    var sorted = cur.OrderBy(x => x).ToList();
                    median = sorted[sorted.Count / 2];
                }
                blocks.Add((cur, median));
            }
            var result = new int[rows.Length];
            int i = 0;
            foreach (var (v, median) in blocks)
                for (int n = 0; n < v.Count; n++) result[i++] = median;
            return result;
        }

        /// <summary>The current map's own scale: for the rows its entities and objects stand on, the queue the client gave them.</summary>
        private static int _scaleFrame = -1;
        private static List<(int row, int q)> _scaleOfFrame;

        private static List<(int row, int q)> MainScale()
        {
            if (_scaleFrame == _frame && _scaleOfFrame != null) return _scaleOfFrame;
            _scaleOfFrame = ReadScale(); _scaleFrame = _frame;
            return _scaleOfFrame;
        }

        private static List<(int row, int q)> ReadScale()
        {
            var at = new SortedDictionary<int, int>();
            // The client's own list of what it sorts on the current map: each with its cell and the queue it got. (A
            // thing's place tells its cell only for whoever walks: a lamp's is where its picture starts, rows away,
            // and one such thing bent the whole scale.) The neighbours' actors are in that list too, with cells that
            // mean nothing here: they stand outside the map.
            try
            {
                var sorted = _orderByData ? Main()?.dflb : null;
                if (sorted != null && sorted.Count > 0)
                {
                    for (int i = 0; i < sorted.Count; i++)
                    {
                        var z = sorted[i];
                        if (z == null) continue;
                        var p = z.dfdw;
                        int q = z.dfdy;
                        if (q < FirstQueue || p.x < -660f || p.x > 660f || p.y < -400f || p.y > 530f) continue;
                        int row = z.dfdz / 14;
                        at[row] = at.TryGetValue(row, out int had) ? Math.Min(had, q) : q;
                    }
                    if (at.Count > 0)
                    {
                        var byData = new List<(int row, int q)>();
                        foreach (var (row, q) in at)
                            if (byData.Count == 0 || q > byData[byData.Count - 1].q) byData.Add((row, q));
                        ScalesByData++;
                        return byData;
                    }
                }
            }
            catch { at.Clear(); }
            void Take(Transform t)
            {
                var rend = t.GetComponent<Renderer>();
                if (rend == null || rend.sharedMaterial == null) return;
                int row = SortKey(t.position.x, t.position.y) / 64, q = rend.sharedMaterial.renderQueue;
                if (q < FirstQueue) return;
                at[row] = at.TryGetValue(row, out int had) ? Math.Min(had, q) : q;
            }
            if (_entitiesRoot != null)
                for (int i = 0; i < _entitiesRoot.childCount; i++)
                {
                    var c = _entitiesRoot.GetChild(i);
                    if (!Aliased.TryGetValue(c.Pointer, out var a) || a.Map == 0) Take(c);
                }
            var main = Main();
            foreach (var g in new[] { main?.dfkh, main?.dfkn })
                if (g != null)
                    for (int i = 0; i < g.transform.childCount; i++)
                    {
                        var c = g.transform.GetChild(i);
                        if (c.name != "AnimatedObjectRoot" && c.name != "InteractiveRoot") continue;
                        for (int k = 0; k < c.childCount; k++) Take(c.GetChild(k));
                    }
            // The sequence goes on by cell: a row further never has a lower queue.
            var scale = new List<(int row, int q)>();
            foreach (var (row, q) in at)
                if (scale.Count == 0 || q > scale[scale.Count - 1].q) scale.Add((row, q));
            return scale;
        }

        private static int OnScale(List<(int row, int q)> scale, int row)
        {
            const int perRow = 8;      // about what a map holds: some 450 pieces and entities over 55 rows with the margins
            if (scale.Count == 0) return FirstQueue + Math.Max(0, row + 8) * perRow;
            if (row <= scale[0].row) return Math.Max(FirstQueue, scale[0].q - (scale[0].row - row) * perRow);
            for (int i = 1; i < scale.Count; i++)
                if (row <= scale[i].row)
                    return scale[i - 1].q + (scale[i].q - scale[i - 1].q) * (row - scale[i - 1].row) / (scale[i].row - scale[i - 1].row);
            var last = scale[scale.Count - 1];
            return last.q + (row - last.row) * perRow;
        }

        /// <summary>
        /// While the stand-in draws the map just entered (the client's own layers held until it orders them), the
        /// stand-in keeps the queues it had as a neighbour, on the old map's scale, and so do the maps beside it:
        /// they all change scale in the frame the client's own layers are shown.
        /// </summary>
        private static bool StandInHeld() => _scaleWatch && _handoffId != 0 && _handoffId == _centerId && HeldLayers.Count > 0;

        /// <summary>The scale read again in a crossing; a change of it puts the maps beside first in line.</summary>
        private static bool ScaleCheck(List<long> maps, string when)
        {
            if (!_scaleWatch || _frame > _orderCentreFrame + ScaleWatchFrames || _frame <= _orderCentreFrame || StandInHeld()) return false;
            var sc = MainScale();
            long h = sc.Count;
            foreach (var (row, q) in sc) h = h * 1_000_003L + row * 8191L + q;
            if (h == _scaleHash) return false;
            _scaleHash = h; _scaleVersion++; ScaleChanges++;
            OrderSoon.Clear();
            OrderSoon.AddRange(maps.Where(id => Wanted.TryGetValue(id, out var o) && CellOf(o).y == 0)
                .OrderBy(id => Math.Abs(CellOf(Wanted[id]).x)));
            ScaleNote = $"t{_frame} (+{_frame - _orderCentreFrame}) {when}: {sc.Count} rows, first {(sc.Count > 0 ? sc[0].q : 0)}; beside {OrderSoon.Count}";
            return true;
        }

        /// <summary>Every frame: one neighbour is looked at again, in turn (an actor changed cell, one came or went).</summary>
        internal static void OrderTick()
        {
            if (!_orderNeighbours || _mode == 0 || ByMap.Count == 0) return;
            try
            {
                var maps = ByMap.Where(kv => Alive(kv.Value) && Placed.Contains(kv.Value.Pointer) && ((kv.Key != _centerId && kv.Key != _handoffId) || kv.Key == _orderFirst))
                    .Select(kv => kv.Key).OrderBy(id => id).ToList();
                // The stand-in's order is kept while it draws: without it the scenery pass gave its pieces the queues
                // they were loaded with (3011 and on, Bake.cs), and the tower of the map to the west of Astrub's clock
                // tower stood in front of it for two frames.
                bool held = StandInHeld();
                foreach (var gone in Orders.Keys.Where(id => !maps.Contains(id) && !(held && id == _handoffId)).ToList()) Orders.Remove(gone);
                if (maps.Count == 0) return;
                // The map being left: its copy is shown again with the map's own things moved onto it, which still
                // hold the queues the game gave them among its pieces. It is ordered in that frame and each frame
                // of the crossing, not when its turn comes round (a dozen frames later).
                if (_orderFirst != 0)
                {
                    if (_frame > _orderFirstUntil || !maps.Contains(_orderFirst)) _orderFirst = 0;
                    else { OrderNeighbour(_orderFirst, ByMap[_orderFirst]); OrdersAtOnce++; }
                }
                // A new current map is a new scale for the maps beside it (Floor): each kept the queues of the old
                // one until its turn came round, a dozen frames, and a tower of the map to the west stood in front of
                // the current map's own. The maps beside it are ordered first, nearest first, two a frame, once the
                // client has ordered its own (three frames).
                if (_centerId != _orderCentre)
                {
                    _orderCentre = _centerId; _orderCentreFrame = _frame;
                    OrderSoon.Clear();
                    OrderSoon.AddRange(maps.Where(id => Wanted.TryGetValue(id, out var o) && CellOf(o).y == 0)
                        .OrderBy(id => Math.Abs(CellOf(Wanted[id]).x)));
                }
                // The client orders the map just entered (its stand-in first, then its own layers) a frame or a few
                // after the crossing, and the maps beside it kept the old scale until their turn: the tower of the map
                // to the west of Astrub's clock tower stood in front of it for two frames. Through the crossing the
                // scale is read each frame, and a change of it orders the maps beside again at once.
                ScaleCheck(maps, "order tick");
                if (held) { HeldOrderSkips++; return; }
                if (OrderSoon.Count > 0 && _frame >= _orderCentreFrame + (_scaleWatch ? 1 : 3))
                    for (int n = 0; n < 2 && OrderSoon.Count > 0; n++)
                    {
                        long soon = OrderSoon[0]; OrderSoon.RemoveAt(0);
                        if (maps.Contains(soon) && soon != _orderFirst) { OrderNeighbour(soon, ByMap[soon]); OrdersSoon++; }
                    }
                long turn = maps[_orderTurn++ % maps.Count];
                OrderNeighbour(turn, ByMap[turn]);
            }
            catch (Exception ex) { if (_frame % 300 == 0) MelonLoader.MelonLogger.Warning("[OpenWorld] order: " + ex.Message); }
        }

        /// <summary>
        /// After the current map's LateUpdate: it gave every entity it knows a queue among its own pieces, the
        /// neighbours' actors too. Theirs are put back.
        /// </summary>
        internal static void GiveQueuesBack()
        {
            if (Orders.Count == 0) return;
            // Each frame, for every material of the neighbours' actors: a read (renderQueue, or even "m != null")
            // comes back through the IL2CPP bridge boxed, 32 bytes of the game's heap each, while a write leaves
            // nothing behind. So the queue is written without looking; a material destroyed since the order was
            // made (an actor that left) throws, and is dropped from the list.
            foreach (var (orderOf, order) in Orders)
            {
                var given = order.Given;
                for (int i = given.Count - 1; i >= 0; i--)
                {
                    try { given[i].m.renderQueue = given[i].q; }
                    catch { given.RemoveAt(i); continue; }
                    if (_watchedName != null) WatchWrite("the giving back of " + orderOf, given[i].m, given[i].q);
                }
                QueuesGivenBack += given.Count;
            }
        }

        internal static long _orderFirst;
        internal static int _orderFirstUntil;
        public static int OrdersAtOnce;

        internal static string OrderStats() =>
            $"neighbour order {_orderNeighbours}: {Orders.Count} maps, made {OrdersMade} ({OrdersSoon} beside a new current map at once), given back {QueuesGivenBack}, pieces unshared {PiecesUnshared}, keys from the cull's reading {KeysFromReading}; " +
            $"by the maps' data {_orderByData}: tables {CellTablesRead} (not in order {CellTablesOdd}), keys {KeysFromCells}, things placed by data {StaticsByData} by guess {StaticsGuessed}, placed inside a submesh {PlacedInside}, layers cut by cell {LayersSplit} (+{SubmeshesAdded} draws, refused {SplitsRefused}, last {SplitNote}), ordered at once {OrdersAtOnce}, scales {ScalesByData}; " +
            $"scale watch {_scaleWatch}: {ScaleChanges} changes, beside maps kept while the stand-in draws {HeldOrderSkips}, last {ScaleNote}\n" +
            string.Join(" ", Orders.Select(kv => $"{kv.Key}:{kv.Value.Keys?.Length ?? 0}p+{kv.Value.Given.Count}m"));

        /// <summary>A place's rank in the client's order of cells, row after row; it holds beyond the map's own cells too.</summary>
        private static int SortKey(float x, float y)
        {
            int row = (int)Math.Round((483.75f - y) / 21.5f);
            int col = (int)Math.Round((x + 580.5f - (row & 1) * 43f) / 86f);
            return row * 64 + Math.Max(0, Math.Min(63, col + 24));
        }

        private static int GameCellAt(float x, float y)
        {
            int row = (int)Math.Round((483.75f - y) / 21.5f);
            int col = (int)Math.Round((x + 580.5f - (row & 1) * 43f) / 86f);
            return row * 14 + col;
        }

        /// <summary>The pieces of a sortable mesh: for each connected piece its box and the submesh that draws it.</summary>
        private static List<(int sub, float x0, float y0, float x1, float y1)> PieceBoxes(Mesh mesh)
        {
            var verts = Managed(mesh.vertices);
            var comp = Components(verts.Length, Indices(mesh));
            var box = new Dictionary<int, (int sub, float x0, float y0, float x1, float y1)>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int[] idx;
                try { idx = Managed(mesh.GetIndices(s)); }
                catch (NotSupportedException) { idx = Managed(mesh.GetTriangles(s)); }
                foreach (int i in idx)
                {
                    var v = verts[i];
                    int c = comp[i];
                    box[c] = box.TryGetValue(c, out var b)
                        ? (s, Math.Min(b.x0, v.x), Math.Min(b.y0, v.y), Math.Max(b.x1, v.x), Math.Max(b.y1, v.y))
                        : (s, v.x, v.y, v.x, v.y);
                }
            }
            return box.Values.ToList();
        }

        /// <summary>
        /// depthcheck: on the current map, where the client's own order is known, how well a piece's box tells its
        /// place among the entities. For each rule (which point of the box stands for the piece's cell) the pairs
        /// piece/entity the rule orders unlike the client.
        /// </summary>
        internal static void DepthCheck(StringBuilder sb)
        {
            var main = Main();
            var mesh = main?.dfkj;
            var rend = main?.dfkk;
            if (mesh == null || rend == null || _entitiesRoot == null) { sb.AppendLine("no sortable mesh"); return; }
            var mats = rend.sharedMaterials;
            var pieces = PieceBoxes(mesh).Where(p => p.sub < mats.Length && mats[p.sub] != null)
                .Select(p => (q: mats[p.sub].renderQueue, p.x0, p.y0, p.x1, p.y1)).ToList();
            var ents = new List<(int cell, int q, float x, float y)>();
            for (int i = 0; i < _entitiesRoot.childCount; i++)
            {
                var c = _entitiesRoot.GetChild(i);
                var r = c.GetComponent<Renderer>();
                if (r == null || r.sharedMaterial == null || AliasMapOf(c.name) != 0) continue;
                ents.Add((GameCellAt(c.position.x, c.position.y), r.sharedMaterial.renderQueue, c.position.x, c.position.y));
            }
            sb.AppendLine($"{pieces.Count} pieces in {mesh.subMeshCount} submeshes, {ents.Count} entities, {pieces.Count * ents.Count} pairs");
            foreach (float flat in new[] { 0f, 45f, 90f })
                foreach (float up in new[] { 0f, 10.75f, 16.1f, 21.5f, 32.25f })
                {
                    int wrong = 0, over = 0, overWrong = 0;
                    foreach (var p in pieces)
                    {
                        // A flat piece (a rug, a flower bed) lies around its cell; a standing one rises from it.
                        float y = p.y1 - p.y0 < flat ? (p.y0 + p.y1) / 2 : p.y0 + up;
                        int cell = GameCellAt((p.x0 + p.x1) / 2, y);
                        foreach (var e in ents)
                        {
                            bool bad = (p.q > e.q) != (cell > e.cell);
                            // The pairs that show: the piece's box over the entity's (about 80 wide, 120 tall).
                            bool shows = p.x0 < e.x + 40 && p.x1 > e.x - 40 && p.y0 < e.y + 110 && p.y1 > e.y - 10;
                            if (bad) wrong++;
                            if (shows) { over++; if (bad) overWrong++; }
                        }
                    }
                    sb.AppendLine($"  flat under {flat:0} by centre, others bottom +{up:0.##}: {wrong} wrong, of {over} that overlap {overWrong} wrong");
                }
        }
    }
}
