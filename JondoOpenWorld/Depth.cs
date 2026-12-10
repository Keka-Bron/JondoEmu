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
    /// of Actors.cs), its animated elements and interactives, and the pieces of its sortable mesh. A piece's cell
    /// is not in reach, so it is read from where the piece touches the ground: the bottom of its box (checked
    /// against the client's own order on the current map with "depthcheck"). The map's sorting order (Scenery)
    /// keeps the maps apart, so the queues of one map never meet another's.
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
            public int[] Rows;              // the same as rows that never go back (the pieces are stored back to front)
            public long Signature;
            public Material[] Mats;         // the sortable layer's materials as last set (read again when fresh)
            public readonly List<(Material m, int q)> Given = new List<(Material, int)>();   // the actors' materials
        }
        private static readonly Dictionary<long, MapOrder> Orders = new Dictionary<long, MapOrder>();
        private static int _orderTurn;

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
        public static int OrdersMade, QueuesGivenBack, PiecesUnshared, KeysFromReading;

        /// <summary>Per submesh of a neighbour's sortable mesh, the cell its first piece stands on (map coordinates).</summary>
        private static int[] PieceKeys(Mesh mesh)
        {
            // The pieces the cull hid are one point each (a margin piece that stands on another map): not counted.
            var verts = GetVertices(mesh);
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
                var bx0 = new float[nv]; var by0 = new float[nv]; var bx1 = new float[nv]; var by1 = new float[nv];
                var met = new bool[nv];
                for (int v = 0; v < nv; v++)
                {
                    var w = verts[v]; int c = comp[v];
                    if (!met[c]) { met[c] = true; bx0[c] = w.x; by0[c] = w.y; bx1[c] = w.x; by1[c] = w.y; continue; }
                    if (w.x < bx0[c]) bx0[c] = w.x; if (w.y < by0[c]) by0[c] = w.y;
                    if (w.x > bx1[c]) bx1[c] = w.x; if (w.y > by1[c]) by1[c] = w.y;
                }
                var seenIn = new int[nv];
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

        private static void GatherActors(long mapId, MapRenderer r, Vector3 off)
        {
            OrderActors.Clear();
            foreach (var a in Aliased.Values)
                if (a.Map == mapId && !ReferenceEquals(a.T, null)) { Vector3 at; try { at = PositionOf(a.T); } catch { continue; } OrderActors.Add((a.T, SortKey(at.x - off.x, at.y - off.y))); }
            void Roots(Transform root)
            {
                if (!Alive(root)) return;
                foreach (var c in ChildrenOf(root))
                {
                    string name;
                    try { name = NameCached(c); } catch { continue; }
                    if (name != "AnimatedObjectRoot" && name != "InteractiveRoot") continue;
                    foreach (var o in ChildrenOf(c))
                    {
                        Vector3 at;
                        try { at = PositionOf(o); } catch { continue; }
                        OrderActors.Add((o, SortKey(at.x - off.x, at.y - off.y)));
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
            bool fresh = order.Keys == null || order.Mesh != mesh.Pointer || order.Culled != WritesOf(mesh) || (_frame % 60 == 0 && order.Keys.Length != mesh.subMeshCount);
            long tk = Clock();
            if (fresh)
            {
                order.Keys = PieceKeys(mesh);
                order.Rows = NeverBack(order.Keys.Select(k => k / 64).ToArray());
                order.Mesh = mesh.Pointer;
                order.Culled = WritesOf(mesh);
            }
            Spend("order.keys", tk); tk = Clock();
            GatherActors(mapId, r, off);
            Spend("order.gather", tk);
            // Maps side by side are told apart by queue alone, so every map of a row counts on one scale: by rows
            // of cells, 20 queues a row. The row of the current map counts on the client's own, read from where
            // its entities stand in its sequence (looked at again now and then: they move).
            bool beside = CellOf(off).y == 0;
            long signature = order.Keys.Length + (beside ? _frame / 240 : 0);
            foreach (var (t, cell) in OrderActors) signature = signature * 1000003 + (long)t.Pointer * 31L + cell;
            if (!fresh && signature == order.Signature) return;
            order.Signature = signature;
            tk = Clock();
            var scale = beside ? MainScale() : null;
            Spend("order.scale", tk);
            int Floor(int row) => scale == null ? FirstQueue + Math.Max(0, row + 20) * 20 : OnScale(scale, row);

            var keys = order.Keys;
            var placed = OrderActors.Select((a, i) => (a.t, a.cell, at: PlaceAmong(keys, a.cell), i))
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
                    q = Math.Min(LastQueue, Math.Max(q, Floor(placed[next].cell / 64)));
                    foreach (var m in MaterialsOf(placed[next].t))
                    {
                        // Written without reading: a read comes back boxed through the bridge.
                        try { m.renderQueue = q; } catch { continue; }
                        order.Given.Add((m, q));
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
        private static List<(int row, int q)> MainScale()
        {
            var at = new SortedDictionary<int, int>();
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

        /// <summary>Every frame: one neighbour is looked at again, in turn (an actor changed cell, one came or went).</summary>
        internal static void OrderTick()
        {
            if (!_orderNeighbours || _mode == 0 || ByMap.Count == 0) return;
            try
            {
                var maps = ByMap.Where(kv => Alive(kv.Value) && Placed.Contains(kv.Value.Pointer) && kv.Key != _centerId && kv.Key != _handoffId)
                    .Select(kv => kv.Key).OrderBy(id => id).ToList();
                foreach (var gone in Orders.Keys.Where(id => !maps.Contains(id)).ToList()) Orders.Remove(gone);
                if (maps.Count == 0) return;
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
            foreach (var order in Orders.Values)
            {
                var given = order.Given;
                for (int i = given.Count - 1; i >= 0; i--)
                {
                    try { given[i].m.renderQueue = given[i].q; }
                    catch { given.RemoveAt(i); }
                }
                QueuesGivenBack += given.Count;
            }
        }

        internal static string OrderStats() =>
            $"neighbour order {_orderNeighbours}: {Orders.Count} maps, made {OrdersMade}, given back {QueuesGivenBack}, pieces unshared {PiecesUnshared}, keys from the cull's reading {KeysFromReading}; " +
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
