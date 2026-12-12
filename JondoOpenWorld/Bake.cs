using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Where a neighbour stands. The map shader animates decor in world space around points it works out from the
    /// vertices as the mesh holds them (the wind bends every wind-sensitive piece around its own base) and around
    /// points kept in the materials. It is written for a mesh that stands at the origin, the only way the client
    /// draws a map. A neighbour moved by its transform has those points one map away from its decor: a kamas bag
    /// on the ground floats 250 units up a post, plants stretch like gum, leaves fly across the screen.
    /// So a neighbour is never moved. Its roots stay at the origin and the vertices of its decor are shifted by
    /// its offset, like the points in its materials (Scenery): mesh space and world space are the same again, as on
    /// the current map. Its separate objects (animated elements, interactives, particles) live in containers,
    /// which are moved.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _bake = true;
        private static readonly Dictionary<IntPtr, (Mesh mesh, Vector3 off)> Baked = new Dictionary<IntPtr, (Mesh, Vector3)>();

        private static bool IsDecor(string name) => name.StartsWith("Merged") || name.StartsWith("Layer_");

        private static void Place(MapRenderer r, Vector3 p)
        {
            bool own = false;
            foreach (var g in new[] { r.dfkh, r.dfkn })
            {
                if (g == null) continue;
                if (g.transform.IsChildOf(r.gameObject.transform)) own = true;
                PlaceRoot(g.transform, p);
            }
            // Nothing is drawn under the renderer's own object: its position only tells where the map is.
            r.gameObject.transform.position = own ? default(Vector3) : p;
        }

        /// <summary>One root named map_&lt;id&gt;: decor by its vertices, every separate object one by one.</summary>
        private static void PlaceRoot(Transform root, Vector3 p)
        {
            var at = _bake ? default(Vector3) : p;
            if (root.parent == null && (root.position - at).sqrMagnitude > 0.0001f) root.position = at;
            var inside = _bake ? p : default(Vector3);
            for (int i = 0; i < root.childCount; i++)
            {
                var c = root.GetChild(i);
                if (IsDecor(c.name))
                {
                    var mf = c.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh != null && mesh.isReadable)
                    {
                        if (c.localPosition.sqrMagnitude > 0.0001f) c.localPosition = default(Vector3);
                        ShiftMesh(mesh, inside);
                    }
                    else if ((c.localPosition - inside).sqrMagnitude > 0.0001f) c.localPosition = inside;
                    continue;
                }
                if (c.localPosition.sqrMagnitude > 0.0001f) c.localPosition = default(Vector3);
                long to = Clock();
                PlaceObjects(c, inside);
                Spend("place.objects", to);
            }
        }

        // The client puts an animated element, an interactive or a particle effect at its place on the map in world
        // coordinates, some of them a while after the map is drawn. A container moved to the neighbour's offset
        // leaves the late ones one map away (a container cannot tell which came before). So a container never
        // moves: each of its objects is found at its map coordinates and gets the offset itself, once.
        private static readonly Dictionary<IntPtr, (Transform t, Vector3 off, Vector3 at)> Moved = new Dictionary<IntPtr, (Transform, Vector3, Vector3)>();

        /// <returns>How many objects already placed had to be placed again (the client set them or they move).</returns>
        private static int PlaceObjects(Transform container, Vector3 p)
        {
            int again = 0;
            // Each read through the IL2CPP bridge (even "k == null" or GetInstanceID) leaves a boxed value in the
            // game's heap: an object here costs one read, its place. The cached children are read again when
            // their count changes; one destroyed in between throws and is skipped.
            foreach (var k in ChildrenOf(container, 0, true))
            {
                Vector3 here;
                try { here = LocalPositionOf(k); } catch { continue; }
                var off = default(Vector3);
                var key = k.Pointer;
                if (Moved.TryGetValue(key, out var m))
                {
                    off = m.off;
                    // Not where it was left: either the client set its place again (map coordinates: nearer to
                    // its place without the offset) or it moves on its own (it carries the offset already).
                    float moved = Dist2(here, m.at);
                    if (moved > 0.01f && Dist2(here, m.at.x - m.off.x, m.at.y - m.off.y, m.at.z - m.off.z) < moved)
                        off = default(Vector3);
                    else if (moved <= 0.01f && Dist2(p, off) < 0.0001f) continue;
                    again++;
                }
                float dx = p.x - off.x, dy = p.y - off.y, dz = p.z - off.z;
                if (dx * dx + dy * dy + dz * dz > 0.0001f) { here.x += dx; here.y += dy; here.z += dz; k.localPosition = here; }
                Moved[key] = (k, p, here);
            }
            return again;
        }

        // Per container: how many objects it held, where its map stood, and whether its objects move (the client
        // sets their place again). Only a container that changed, or whose objects move, is gone through in
        // each frame; the rest are checked a few times a second.
        private static readonly Dictionary<IntPtr, (int count, Vector3 at, bool lively)> Containers =
            new Dictionary<IntPtr, (int, Vector3, bool)>();

        /// <summary>Every frame: the separate objects of the drawn neighbours, so a late one never shows out of place.</summary>
        internal static void PlaceLateObjects()
        {
            foreach (var (mapId, r) in ByMap)
            {
                if (!Alive(r) || !Placed.Contains(r.Pointer) || mapId == _centerId || !Wanted.TryGetValue(mapId, out var p)) continue;
                if (!_bake) continue;
                var (ra, rb) = MapRoots(r);
                if (Alive(ra)) PlaceContainers(ra, p);
                if (Alive(rb)) PlaceContainers(rb, p);
                if (OtherRoots.TryGetValue(mapId, out var list))
                    foreach (var t in list)
                        if (Alive(t)) PlaceContainers(t, p);
            }
        }

        private static void PlaceContainers(Transform root, Vector3 p)
        {
            foreach (var c in ChildrenOf(root))
            {
                int n;
                try { n = ChildCountOf(c); } catch { continue; }
                if (n == 0 || DecorCached(c)) continue;
                var ptr = c.Pointer;
                if (Containers.TryGetValue(ptr, out var was) && was.count == n && !was.lively &&
                    was.at.x == p.x && was.at.y == p.y && (_frame + (int)((long)ptr >> 4)) % 6 != 0) continue;
                if (Containers.Count > 8192) Containers.Clear();
                bool lively = PlaceObjects(c, p) > 0;
                if (lively && !NameOf.ContainsKey(ptr)) NameCached(c);
                Containers[ptr] = (n, p, lively);
            }
        }

        // Vector3's operators and a Transform's name cross the IL2CPP bridge on each call; this runs on every
        // object of every drawn neighbour in every frame.
        private static float Dist2(Vector3 a, Vector3 b) => Dist2(a, b.x, b.y, b.z);
        private static float Dist2(Vector3 a, float x, float y, float z)
        {
            float dx = a.x - x, dy = a.y - y, dz = a.z - z;
            return dx * dx + dy * dy + dz * dz;
        }

        private static readonly Dictionary<IntPtr, bool> DecorOf = new Dictionary<IntPtr, bool>();
        private static bool DecorCached(Transform c)
        {
            if (DecorOf.TryGetValue(c.Pointer, out var d)) return d;
            if (DecorOf.Count > 4096) DecorOf.Clear();
            return DecorOf[c.Pointer] = IsDecor(c.name);
        }

        private static void ForgetMoved()
        {
            foreach (var key in Moved.Where(kv => kv.Value.t == null).Select(kv => kv.Key).ToList()) Moved.Remove(key);
        }

        /// <summary>Moves every point by delta, field by field: Vector3's operators cross the IL2CPP bridge on
        /// each call, which made a recentre (every vertex of every drawn map) take hundreds of milliseconds.</summary>
        internal static void Add(Vector3[] v, Vector3 delta)
        {
            float dx = delta.x, dy = delta.y, dz = delta.z;
            for (int i = 0; i < v.Length; i++) { var a = v[i]; a.x += dx; a.y += dy; a.z += dz; v[i] = a; }
        }

        /// <summary>How many times the mod rewrote each mesh's vertices: what was worked out from a mesh (the
        /// neighbours' draw order) is worked out again only when this changed, not after every cull.</summary>
        private static readonly Dictionary<IntPtr, int> MeshWrites = new Dictionary<IntPtr, int>();
        private static void Wrote(Mesh mesh) => MeshWrites[mesh.Pointer] = WritesOf(mesh) + 1;
        private static int WritesOf(Mesh mesh) => MeshWrites.TryGetValue(mesh.Pointer, out var n) ? n : 0;

        private static void ShiftMesh(Mesh mesh, Vector3 p)
        {
            Baked.TryGetValue(mesh.Pointer, out var b);
            var delta = p - b.off;
            if (delta.sqrMagnitude < 0.0001f) return;
            long tv = Clock();
            Bounds before = default; bool haveBounds = true;
            try { before = mesh.bounds; } catch { haveBounds = false; }
            ShiftVertices(mesh, delta);
            Spend("shift.verts", tv);
            // Not counted as a write: the pieces move with the offset they are measured from, so the order worked
            // out from them holds (reading the vertices again cost megabytes of the game's heap at each map change).
            // A culled mesh holds collapsed pieces: it stays culled (the picture must not change while the world
            // moves by one map); the vertices it gets back at the next cull move with it, and so do the cut copies.
            if (Original.TryGetValue(mesh.Pointer, out var whole))
                Add(whole, delta);
            tv = Clock();
            ShiftCrops(mesh, delta);
            ShiftOverlays(mesh, delta);
            ShiftBackdrops(mesh, delta);
            Spend("shift.crops", tv);
            // The vertices moved as one: so do the bounds (measuring them again read every vertex).
            if (haveBounds) try { before.center += delta; mesh.bounds = before; } catch { }
            if (p.sqrMagnitude < 0.0001f) Baked.Remove(mesh.Pointer); else Baked[mesh.Pointer] = (mesh, p);
        }

        /// <summary>A map that goes away: its meshes are forgotten (their addresses can be used again).</summary>
        private static void ForgetBaked(MapRenderer r)
        {
            if (r != null && r.dfkh != null)
                foreach (var mf in r.dfkh.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null) Baked.Remove(mf.sharedMesh.Pointer);
            // The dead ones (meshes the client destroyed) go later, a slice a frame away from the crossings
            // (SweepBakedSlice): the sweep over every baked mesh cost up to 4 ms at each map dropped, three or four
            // times in the frame of a crossing. Until then an entry holds its mesh's wrapper, and with it the
            // object, so no new mesh is given that address.
            _bakedSweep = true;
        }

        private static bool _bakedSweep;
        private static readonly List<IntPtr> BakedSweepKeys = new List<IntPtr>();
        private static int _bakedSweepAt;
        public static int BakedSwept;

        /// <summary>A slice of the dead baked meshes' sweep, a second after the last crossing.</summary>
        private static void SweepBakedSlice()
        {
            if (BakedSweepKeys.Count == 0)
            {
                if (!_bakedSweep || _frame - _recentredFrame < 60) return;
                _bakedSweep = false; _bakedSweepAt = 0;
                BakedSweepKeys.AddRange(Baked.Keys);
            }
            int end = Math.Min(BakedSweepKeys.Count, _bakedSweepAt + 1500);
            for (; _bakedSweepAt < end; _bakedSweepAt++)
            {
                var k = BakedSweepKeys[_bakedSweepAt];
                if (Baked.TryGetValue(k, out var b) && !Alive(b.mesh)) { Baked.Remove(k); BakedSwept++; }
            }
            if (_bakedSweepAt >= BakedSweepKeys.Count) BakedSweepKeys.Clear();
        }

        /// <summary>
        /// A neighbour's sortable decor keeps the queue it was loaded with, the same for every piece: the client
        /// orders the pieces in its LateUpdate, which a neighbour never runs. The pieces are stored back to front.
        /// </summary>
        private static void OrderPieces(long mapId, MapRenderer r)
        {
            // The sortable layer of a map the mod orders with its actors (Depth.cs) keeps that order.
            var ordered = _orderNeighbours && Orders.TryGetValue(mapId, out var order) && order.Keys != null ? r.dfkk : null;
            foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!rend.gameObject.name.StartsWith("Layer_")) continue;
                if (ordered != null && rend.Pointer == ordered.Pointer) continue;
                var mats = rend.sharedMaterials;
                for (int s = 0; s < mats.Length; s++)
                {
                    int q = Math.Min(3011 + s, 3139);
                    if (mats[s] != null && mats[s].renderQueue != q) mats[s].renderQueue = q;
                }
            }
        }
    }
}
