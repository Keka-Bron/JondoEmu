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
            r.gameObject.transform.position = own ? Vector3.zero : p;
        }

        /// <summary>One root named map_&lt;id&gt;: decor by its vertices, every separate object one by one.</summary>
        private static void PlaceRoot(Transform root, Vector3 p)
        {
            var at = _bake ? Vector3.zero : p;
            if (root.parent == null && (root.position - at).sqrMagnitude > 0.0001f) root.position = at;
            var inside = _bake ? p : Vector3.zero;
            for (int i = 0; i < root.childCount; i++)
            {
                var c = root.GetChild(i);
                if (IsDecor(c.name))
                {
                    var mf = c.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh != null && mesh.isReadable)
                    {
                        if (c.localPosition.sqrMagnitude > 0.0001f) c.localPosition = Vector3.zero;
                        ShiftMesh(mesh, inside);
                    }
                    else if ((c.localPosition - inside).sqrMagnitude > 0.0001f) c.localPosition = inside;
                    continue;
                }
                if (c.localPosition.sqrMagnitude > 0.0001f) c.localPosition = Vector3.zero;
                PlaceObjects(c, inside);
            }
        }

        // The client puts an animated element, an interactive or a particle effect at its place on the map in world
        // coordinates, some of them a while after the map is drawn. A container moved to the neighbour's offset
        // leaves the late ones one map away (a container cannot tell which came before). So a container never
        // moves: each of its objects is found at its map coordinates and gets the offset itself, once.
        private static readonly Dictionary<int, (Transform t, Vector3 off, Vector3 at)> Moved = new Dictionary<int, (Transform, Vector3, Vector3)>();

        private static void PlaceObjects(Transform container, Vector3 p)
        {
            for (int i = 0; i < container.childCount; i++)
            {
                var k = container.GetChild(i);
                var here = k.localPosition;
                var off = Vector3.zero;
                int key = k.GetInstanceID();
                if (Moved.TryGetValue(key, out var m))
                {
                    off = m.off;
                    // Not where it was left: either the client set its place again (map coordinates: nearer to
                    // its place without the offset) or it moves on its own (it carries the offset already).
                    if ((here - m.at).sqrMagnitude > 0.01f && (here - (m.at - m.off)).sqrMagnitude < (here - m.at).sqrMagnitude)
                        off = Vector3.zero;
                    else if ((here - m.at).sqrMagnitude <= 0.01f && (p - off).sqrMagnitude < 0.0001f) continue;
                }
                var delta = p - off;
                if (delta.sqrMagnitude > 0.0001f) k.localPosition = here = here + delta;
                Moved[key] = (k, p, here);
            }
        }

        /// <summary>Every frame: the separate objects of the drawn neighbours, so a late one never shows out of place.</summary>
        internal static void PlaceLateObjects()
        {
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || !Placed.Contains(r.Pointer) || mapId == _centerId || !Wanted.TryGetValue(mapId, out var p)) continue;
                if (!_bake) continue;
                foreach (var g in new[] { r.dfkh, r.dfkn })
                    if (g != null) PlaceContainers(g.transform, p);
                if (OtherRoots.TryGetValue(mapId, out var list))
                    foreach (var t in list)
                        if (t != null) PlaceContainers(t, p);
            }
        }

        private static void PlaceContainers(Transform root, Vector3 p)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                var c = root.GetChild(i);
                if (!IsDecor(c.name) && c.childCount > 0) PlaceObjects(c, p);
            }
        }

        private static void ForgetMoved()
        {
            foreach (var key in Moved.Where(kv => kv.Value.t == null).Select(kv => kv.Key).ToList()) Moved.Remove(key);
        }

        private static void ShiftMesh(Mesh mesh, Vector3 p)
        {
            Baked.TryGetValue(mesh.Pointer, out var b);
            var delta = p - b.off;
            if (delta.sqrMagnitude < 0.0001f) return;
            var verts = (Vector3[])mesh.vertices;
            for (int i = 0; i < verts.Length; i++) verts[i] += delta;
            mesh.vertices = verts;
            // A culled mesh holds collapsed pieces: it stays culled (the picture must not change while the world
            // moves by one map); the vertices it gets back at the next cull move with it, and so do the cut copies.
            if (Original.TryGetValue(mesh.Pointer, out var whole))
                for (int i = 0; i < whole.Length; i++) whole[i] += delta;
            ShiftCrops(mesh, delta);
            try { mesh.RecalculateBounds(); } catch { }
            if (p.sqrMagnitude < 0.0001f) Baked.Remove(mesh.Pointer); else Baked[mesh.Pointer] = (mesh, p);
        }

        /// <summary>A map that goes away: its meshes are forgotten (their addresses can be used again).</summary>
        private static void ForgetBaked(MapRenderer r)
        {
            if (r != null && r.dfkh != null)
                foreach (var mf in r.dfkh.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null) Baked.Remove(mf.sharedMesh.Pointer);
            foreach (var k in Baked.Where(kv => kv.Value.mesh == null).Select(kv => kv.Key).ToList()) Baked.Remove(k);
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
