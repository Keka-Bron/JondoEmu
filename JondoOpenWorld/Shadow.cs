using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// The map the player leaves. The client draws the current map itself and, at a map change, destroys it and
    /// builds the next one: the map just left would be a hole until a neighbour copy of it has loaded. So the
    /// current map always has a copy of its own, hidden: the neighbour copy that stood in for it while the client
    /// built it is not dropped at the end of the handoff, it is put out of sight (the shadow). When the client
    /// starts loading the next map, the shadow is shown in the same frame, before the client's reset, and it takes
    /// over the old map's animated elements and interactives, which the reset would destroy with the client's
    /// roots (they stay as any kept neighbour's do). The shadow keeps the state the cull left it in, pieces cut
    /// included, so it comes back as it was drawn.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _keepShadow = true, _adoptObjects = true;
        private static MapRenderer _shadow;
        private static long _shadowId, _preparedFor;
        private static List<Transform> _shadowRoots = new List<Transform>();
        private static readonly Dictionary<IntPtr, (Mesh mesh, Vector3[] verts, Vector2[] uv)> ShadowCulled =
            new Dictionary<IntPtr, (Mesh, Vector3[], Vector2[])>();
        private static readonly List<Crop> ShadowCrops = new List<Crop>();
        public static int ShadowsMade, ShadowsShown, ObjectsAdopted;
        public static string LastShadowError = "", ShadowNote = "";

        // Trace: the decor meshes of the last shadow, to see when and how they change.
        private static readonly List<(string name, MeshFilter mf, IntPtr ptr, int verts)> WatchedMeshes = new List<(string, MeshFilter, IntPtr, int)>();
        private static string _watchedState = "";
        private static string DecorMeshes(GameObject root)
        {
            if (root == null) return "no root";
            var parts = new List<string>();
            for (int i = 0; i < root.transform.childCount; i++)
            {
                var c = root.transform.GetChild(i);
                var mf = c.GetComponent<MeshFilter>();
                if (mf == null) continue;
                var m = mf.sharedMesh;
                parts.Add(c.name + ":" + (m == null ? "none" : m.name + "@" + m.Pointer.ToString("X") + " v" + m.vertexCount + (m.isReadable ? "" : " unreadable")));
            }
            return string.Join(" ", parts);
        }
        internal static string TexturesOf(GameObject root)
        {
            if (root == null) return "no root";
            var parts = new List<string>();
            for (int i = 0; i < root.transform.childCount; i++)
            {
                var c = root.transform.GetChild(i);
                var rend = c.GetComponent<MeshRenderer>();
                if (rend == null) continue;
                var mats = rend.sharedMaterials;
                int dead = 0, noTex = 0; var names = new HashSet<string>();
                foreach (var m in mats)
                {
                    if (m == null) { dead++; continue; }
                    Texture t = null;
                    try { t = m.mainTexture; } catch { }
                    if (t == null) noTex++; else names.Add(t.name + "#" + t.GetInstanceID());
                }
                parts.Add($"{c.name}: materials {mats.Length} dead {dead} without texture {noTex} textures {names.Count} [{string.Join(",", names.Take(4))}]");
            }
            return string.Join("; ", parts);
        }

        private static void WatchMeshes(MapRenderer r)
        {
            WatchedMeshes.Clear(); _watchedState = "";
            if (r == null || r.dfkh == null) return;
            foreach (var mf in r.dfkh.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null) WatchedMeshes.Add((mf.name, mf, mf.sharedMesh.Pointer, mf.sharedMesh.vertexCount));
        }
        internal static void WatchTick()
        {
            if (!_trace || WatchedMeshes.Count == 0) return;
            string st = string.Join(" ", WatchedMeshes.Select(w => w.name + ":" + (w.mf == null ? "filter gone" : w.mf.sharedMesh == null ? "mesh gone"
                : w.mf.sharedMesh.Pointer != w.ptr ? "other mesh" : "v" + w.mf.sharedMesh.vertexCount)));
            if (st == _watchedState) return;
            _watchedState = st;
            TraceMain("shadow meshes: " + st);
        }
        private static string RootState(MapRenderer r) =>
            r == null ? "no renderer" : $"dfkh {(r.dfkh == null ? "gone" : r.dfkh.activeSelf ? "on" : "off")} dfkn {(r.dfkn == null ? "gone" : r.dfkn.activeSelf ? "on" : "off")} layers {LayerMeshes(r).Count}";

        private static HashSet<IntPtr> LayerMeshes(MapRenderer r)
        {
            var set = new HashSet<IntPtr>();
            if (r != null && r.dfkh != null)
                foreach (var mf in r.dfkh.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null) set.Add(mf.sharedMesh.Pointer);
            return set;
        }

        /// <summary>A map that goes away: what the cull holds of its meshes is forgotten, its cut copies go.</summary>
        private static void ForgetCulled(MapRenderer r)
        {
            var gone = LayerMeshes(r);
            foreach (var p in gone) { Touched.Remove(p); Original.Remove(p); OriginalUv.Remove(p); PieceCache.Remove(p); }
            for (int i = Crops.Count - 1; i >= 0; i--)
            {
                var c = Crops[i];
                if (c.LayerMesh != null && !gone.Contains(c.LayerMesh.Pointer)) continue;
                if (c.Go != null) UnityEngine.Object.Destroy(c.Go);
                if (c.Mesh != null) UnityEngine.Object.Destroy(c.Mesh);
                Crops.RemoveAt(i);
            }
        }

        /// <summary>The cut copies of a mesh's pieces move with it.</summary>
        private static void ShiftCrops(Mesh mesh, Vector3 delta)
        {
            foreach (var c in Crops)
            {
                if (c.LayerMesh == null || c.Mesh == null || c.LayerMesh.Pointer != mesh.Pointer) continue;
                var v = (Vector3[])c.Mesh.vertices;
                Add(v, delta);
                c.Mesh.vertices = v;
                try { c.Mesh.RecalculateBounds(); } catch { }
            }
        }

        // The client's own load of a map destroys whatever other roots of that map it finds. The neighbour copy
        // of the map the client is about to load is kept out of its reach: its roots take another name, and a
        // destroy of them is refused while the load runs.
        private static bool _shieldRename = true, _shieldDestroy = true, _destroyGuarded;
        private static readonly HashSet<IntPtr> Shielded = new HashSet<IntPtr>();
        private static readonly List<GameObject> ShieldRenamed = new List<GameObject>();
        private static long _shieldedId;
        public static int ShieldSaves, ShieldsMade;

        public static bool GuardDestroy(UnityEngine.Object __0)
        {
            if (Shielded.Count == 0 || __0 == null || !Shielded.Contains(__0.Pointer)) return true;
            ShieldSaves++;
            return false;
        }

        private static List<GameObject> RootsOf(long id, MapRenderer r)
        {
            var roots = new List<GameObject>();
            foreach (var g in new[] { r.dfkh, r.dfkn })
                if (g != null) roots.Add(g);
            if (OtherRoots.TryGetValue(id, out var others))
                foreach (var t in others)
                    if (t != null && !roots.Any(g => g.Pointer == t.gameObject.Pointer)) roots.Add(t.gameObject);
            return roots;
        }

        private static void Shield(long id, MapRenderer copy)
        {
            Unshield();
            // Every root named after the map belongs to the copy: the client has not built its own yet.
            string name = "map_" + id;
            if (!OtherRoots.TryGetValue(id, out var others)) others = new List<Transform>();
            foreach (var t in SceneRoots())
            {
                if (t.name != name) continue;
                if ((copy.dfkh != null && copy.dfkh.transform.Pointer == t.Pointer) || (copy.dfkn != null && copy.dfkn.transform.Pointer == t.Pointer)) continue;
                if (!others.Any(x => x != null && x.Pointer == t.Pointer)) others.Add(t);
            }
            if (others.Count > 0) OtherRoots[id] = others;
            foreach (var g in RootsOf(id, copy))
                if (_shieldRename) { g.name = "shadow_" + id; ShieldRenamed.Add(g); }
            _shieldedId = id;
            ShieldsMade++;
        }

        /// <summary>
        /// When the client unloads a map it destroys every decor mesh and merged texture made for that map, a
        /// copy's as well as its own. The shadow's are refused to it: the mod destroys them when it drops the map.
        /// </summary>
        // Patching Destroy took ~70 ms: done at start (UpdateBody), not on the first walk into another map.
        private static void GuardShadowDestroy()
        {
            if (_destroyGuarded) return;
            _destroyGuarded = true;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(GuardDestroy)));
            foreach (var m in typeof(UnityEngine.Object).GetMethods().Where(m => m.Name == "Destroy" || m.Name == "DestroyImmediate"))
                try { _harmony.Patch(m, prefix: prefix); } catch (Exception ex) { LastShadowError = "guard: " + ex.Message; }
        }

        private static void ShieldMeshes(MapRenderer r)
        {
            if (!_shieldDestroy) return;
            GuardShadowDestroy();
            foreach (var g in new[] { r.dfkh, r.dfkn })
            {
                if (g == null) continue;
                foreach (var mf in g.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null) Shielded.Add(mf.sharedMesh.Pointer);
                // The textures the client made for the map (its merged layers) go the same way as its meshes.
                foreach (var rend in g.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (var m in rend.sharedMaterials)
                    {
                        if (m == null) continue;
                        Shielded.Add(m.Pointer);
                        foreach (int prop in m.GetTexturePropertyNameIDs())
                        {
                            var t = m.GetTexture(prop);
                            if (t != null && t.GetInstanceID() < 0) Shielded.Add(t.Pointer);
                        }
                    }
            }
        }

        /// <summary>The shield of a copy that did not become a shadow is lifted: it is a plain neighbour again.</summary>
        private static void Unshield()
        {
            if (_shieldedId != 0)
                foreach (var g in ShieldRenamed)
                    if (g != null) g.name = "map_" + _shieldedId;
            ShieldRenamed.Clear();
            _shieldedId = 0;
        }

        public static int OwnShadowsMade, OwnShadowLoads, CsrPending;

        // After a teleport (or a login) the current map has no shadow: a second copy of it cannot be loaded (see
        // _ownShadow). On the first walk out, the client's load took the map away at once and the world showed
        // its void there for a second or two, until the map was loaded again as a neighbour. Its ground and decor
        // are drawn meanwhile by a ghost: new objects on the very meshes and materials, which are refused to the
        // client's destroy, gone once the map's own copy is drawn.
        private static GameObject _ghost;
        private static long _ghostId;
        private static int _ghostFrame, _ghostSeenAt;
        private static bool _ghostLeft;
        private static readonly List<UnityEngine.Object> GhostAssets = new List<UnityEngine.Object>();
        private static readonly List<Material> GhostOwn = new List<Material>();
        public static int GhostsMade;

        private static void MakeGhost(long id)
        {
            DropGhost();
            var main = Main();
            if (main == null || main.dfkf != id || !_shieldDestroy) return;
            ShieldMeshes(main);
            var root = new GameObject("openworld_ghost_" + id);
            foreach (var g in new[] { main.dfkh, main.dfkn })
            {
                if (g == null) continue;
                foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!EnabledOf(mr)) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    var go = new GameObject(mr.gameObject.name) { layer = mr.gameObject.layer };
                    go.transform.SetParent(root.transform, false);
                    var t = mr.transform;
                    go.transform.position = t.position; go.transform.rotation = t.rotation; go.transform.localScale = t.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var r = go.AddComponent<MeshRenderer>();
                    // The ground's materials draw only where the map's stencil number is, and the map's stencil
                    // goes with it: the ghost draws through copies that do not test it (destroyed with the ghost).
                    var mats = mr.sharedMaterials;
                    for (int k = 0; k < mats.Length; k++)
                    {
                        var m = mats[k];
                        if (m == null || !StencilTouched.ContainsKey(m.Pointer)) continue;
                        var free = new Material(m);
                        free.SetFloat("_StencilComp", CompAlways);
                        GhostOwn.Add(free);
                        mats[k] = free;
                    }
                    r.sharedMaterials = mats;
                    r.sortingLayerID = mr.sortingLayerID; r.sortingOrder = mr.sortingOrder;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                    GhostAssets.Add(mf.sharedMesh);
                    foreach (var m in mr.sharedMaterials) if (m != null) GhostAssets.Add(m);
                }
            }
            _ghost = root; _ghostId = id; _ghostFrame = _frame; _ghostLeft = false; _ghostSeenAt = 0;
            GhostsMade++;
            if (_trace) TraceMain($"ghost of {id}: {root.transform.childCount} layers");
        }

        private static void DropGhost()
        {
            if (_ghost == null && GhostAssets.Count == 0 && GhostOwn.Count == 0) return;
            if (_ghost != null) UnityEngine.Object.Destroy(_ghost);
            _ghost = null;
            foreach (var m in GhostOwn) if (m != null) UnityEngine.Object.Destroy(m);
            GhostOwn.Clear();
            // Its meshes and materials are the old map's, which the client meant to destroy: the purge frees them
            // once nothing draws them.
            foreach (var o in GhostAssets)
            {
                if (o == null) continue;
                Shielded.Remove(o.Pointer);
                BuriedAssets.Add((o, _frame));
            }
            GhostAssets.Clear();
            _ghostId = 0;
        }

        /// <summary>The ghost goes once the map's copy has been drawn for a few frames, if the player comes back
        /// to it, or after half a minute.</summary>
        private static void GhostTick()
        {
            if (_ghost == null) { if (GhostAssets.Count > 0) DropGhost(); return; }
            if (_centerId != _ghostId) _ghostLeft = true;
            bool drawn = ByMap.TryGetValue(_ghostId, out var r) && r != null && Placed.Contains(r.Pointer) && r.currentMapRendered;
            if (drawn && _ghostSeenAt == 0) _ghostSeenAt = _frame;
            if ((drawn && _frame >= _ghostSeenAt + 3) || (_ghostLeft && _centerId == _ghostId) || _frame > _ghostFrame + 1800) DropGhost();
        }

        private static void ShiftGhost(Vector3 shift)
        {
            if (_ghost == null) return;
            var t = _ghost.transform;
            t.position = PositionOf(t) - shift;
        }
        private static long _ownShadowFor;

        /// <summary>
        /// After a login or a teleport the current map has no copy: the client built it alone. Once its ring of
        /// neighbours is drawn, a copy of it is loaded like a neighbour, at its own place, and becomes its shadow.
        /// </summary>
        // Off: the client keeps one registry of loaded maps by id, and loading a second copy of the map it shows
        // makes it destroy its own map's roots, meshes and textures (the current map goes black, then white).
        private static bool _ownShadow = false;
        private static void LoadOwnShadow(long id)
        {
            if (!_ownShadow || !_keepShadow || _handoffId != 0 || _loading != null || Pending.Count > 0) return;
            if (_shadow != null && _shadowId == id) return;
            if (_ownShadowFor == id || Wanted.ContainsKey(id) || Failed.Contains(id) || !IsOutdoor(id)) return;
            _ownShadowFor = id;
            Wanted[id] = default(Vector3);
            Pending.Enqueue(id);
            OwnShadowLoads++;
        }

        /// <summary>The copy that stood in for the current map goes out of sight and waits for the player to leave.</summary>
        private static void MakeShadow(long id)
        {
            if (!ByMap.TryGetValue(id, out var r) || r == null) return;
            long ts = Clock();
            ShowPlaced(id);
            Spend("shadow.show", ts); ts = Clock();
            ForgetShadow(true);
            Spend("shadow.forget", ts); ts = Clock();
            if (_shieldedId == id) { ShieldRenamed.Clear(); _shieldedId = 0; }   // it keeps its other name while hidden
            else Unshield();
            // The client has finished unloading the map before this one: only the new shadow's meshes are held back.
            Shielded.Clear();
            ShieldMeshes(r);
            Spend("shadow.shield", ts); ts = Clock();
            EndView(id);
            DropKept(id);
            var meshes = LayerMeshes(r);
            foreach (var p in meshes)
            {
                if (!Touched.TryGetValue(p, out var mesh)) continue;
                ShadowCulled[p] = (mesh, Original.TryGetValue(p, out var v) ? v : null, OriginalUv.TryGetValue(p, out var u) ? u : null);
                Touched.Remove(p); Original.Remove(p); OriginalUv.Remove(p);
            }
            for (int i = Crops.Count - 1; i >= 0; i--)
            {
                var c = Crops[i];
                if (c.LayerMesh == null || !meshes.Contains(c.LayerMesh.Pointer)) continue;
                if (c.Go != null) c.Go.SetActive(false);
                ShadowCrops.Add(c);
                Crops.RemoveAt(i);
            }
            _shadowRoots = OtherRoots.TryGetValue(id, out var roots) ? roots.Where(t => t != null).ToList() : new List<Transform>();
            OtherRoots.Remove(id);
            Spend("shadow.keep", ts); ts = Clock();
            foreach (var g in new[] { r.dfkh, r.dfkn })
                if (g != null) g.SetActive(false);
            foreach (var t in _shadowRoots) t.gameObject.SetActive(false);
            Spend("shadow.off", ts);
            Placed.Remove(r.Pointer);
            ByMap.Remove(id); Wanted.Remove(id);
            if (!ExtraIds.Contains(id) || CsrSeen.ContainsKey(id)) { ExtraIds.Remove(id); CsrSeen.Remove(id); }
            else CsrPending++;
            foreach (var g in new[] { r.dfkh, r.dfkn })
                if (g != null) g.name = "shadow_" + id;
            foreach (var t in _shadowRoots) t.name = "shadow_" + id;
            _shadow = r; _shadowId = id;
            ShadowsMade++;
            ShadowNote = $"made t{_frame} of {id}: {RootState(r)} third roots {_shadowRoots.Count} culled {ShadowCulled.Count} crops {ShadowCrops.Count}";
            if (_trace)
            {
                TraceMain("shadow " + ShadowNote);
                var m = Main();
                TraceMain("copy  " + DecorMeshes(r.dfkh));
                TraceMain("main  " + (m == null ? "-" : DecorMeshes(m.dfkh)));
                WatchMeshes(r);
            }
        }

        /// <summary>The shadow of a map becomes a drawn map again, where the current map stands.</summary>
        private static bool ShowShadow(long id)
        {
            if (_shadow == null || _shadowId != id || id == 0 || ByMap.ContainsKey(id)) return false;
            var r = _shadow;
            _shadow = null; _shadowId = 0;
            foreach (var (p, s) in ShadowCulled)
            {
                if (s.mesh == null) continue;
                Touched[p] = s.mesh;
                if (s.verts != null) Original[p] = s.verts;
                if (s.uv != null) OriginalUv[p] = s.uv;
            }
            ShadowCulled.Clear();
            Crops.AddRange(ShadowCrops);
            ShadowCrops.Clear();
            foreach (var g in new[] { r.dfkh, r.dfkn })
                if (g != null) { g.name = "map_" + id; g.SetActive(true); }
            foreach (var t in _shadowRoots)
                if (t != null) { t.name = "map_" + id; t.gameObject.SetActive(true); }
            if (_shadowRoots.Count > 0) OtherRoots[id] = _shadowRoots;
            _shadowRoots = new List<Transform>();
            ByMap[id] = r;
            Wanted[id] = default(Vector3);
            Placed.Add(r.Pointer);
            ShadowsShown++;
            if (_trace) TraceMain($"shadow of {id} shown: {RootState(r)}");
            return true;
        }

        /// <summary>The shadow is not needed any more (another map takes its place, or the world is cleared).</summary>
        private static void ForgetShadow(bool bury)
        {
            foreach (var c in ShadowCrops)
            {
                if (c.Go != null) UnityEngine.Object.Destroy(c.Go);
                if (c.Mesh != null) UnityEngine.Object.Destroy(c.Mesh);
            }
            ShadowCrops.Clear();
            ShadowCulled.Clear();
            if (!bury) { Unshield(); Shielded.Clear(); }
            var r = _shadow;
            _shadow = null; _shadowId = 0;
            if (r != null && bury)
            {
                try
                {
                    RestorePivots(r);
                    ForgetBaked(r);
                    Frozen.Add(r.Pointer);
                    BuryAssets(r);
                    foreach (var g in new[] { r.dfkh, r.dfkn })
                        if (g != null) Bury(g);
                    foreach (var t in _shadowRoots)
                        if (t != null) Bury(t.gameObject);
                    Bury(r.gameObject);
                    ExtraPtrs.Remove(r.Pointer);
                    Extra.RemoveAll(e => e == null || e.Pointer == r.Pointer);
                }
                catch (Exception ex) { LastShadowError = "forget: " + ex.Message; }
            }
            _shadowRoots = new List<Transform>();
        }

        /// <summary>
        /// The client starts loading a map as its own (first step of its load, before its reset). When that is a
        /// walk into a drawn neighbour, the map it leaves is taken over by its shadow now.
        /// </summary>
        private static void PrepareHop(long target)
        {
            if (!_keepShadow || _mode == 0 || _centerId == 0 || target == _centerId || target == _preparedFor) return;
            _preparedFor = target;
            try
            {
                if (!Wanted.ContainsKey(target) || !ByMap.TryGetValue(target, out var copy) || copy == null) return;
                Shield(target, copy);
                long old = _centerId;
                if (!ShowShadow(old)) { if (!ByMap.ContainsKey(old)) MakeGhost(old); return; }
                if (_adoptObjects) AdoptObjects(old, ByMap[old]);
            }
            catch (Exception ex) { LastShadowError = "prepare: " + ex.Message; }
        }

        /// <summary>The old map's animated elements and interactives move from the client's roots to the shadow's.</summary>
        private static void AdoptObjects(long old, MapRenderer shadow)
        {
            string name = "map_" + old;
            var mine = new List<Transform>();
            foreach (var g in new[] { shadow.dfkh, shadow.dfkn })
                if (g != null) mine.Add(g.transform);
            if (OtherRoots.TryGetValue(old, out var others)) mine.AddRange(others.Where(t => t != null));
            if (mine.Count == 0) return;
            Transform Home(string container)
            {
                foreach (var root in mine)
                    for (int i = 0; i < root.childCount; i++)
                        if (root.GetChild(i).name == container) return root.GetChild(i);
                var made = new GameObject(container);
                made.transform.SetParent(mine[0], false);
                return made.transform;
            }
            foreach (var t in SceneRoots())
            {
                if (t.name != name || mine.Any(m => m.Pointer == t.Pointer)) continue;
                for (int i = 0; i < t.childCount; i++)
                {
                    var c = t.GetChild(i);
                    if (c.name != "AnimatedObjectRoot" && c.name != "InteractiveRoot") continue;
                    var home = Home(c.name);
                    if (!home.gameObject.activeSelf) home.gameObject.SetActive(true);
                    for (int k = c.childCount - 1; k >= 0; k--)
                    {
                        c.GetChild(k).SetParent(home, true);
                        ObjectsAdopted++;
                    }
                }
            }
        }

        internal static string ShadowStats() =>
            $"shadow of {_shadowId} ({(_shadow != null ? "held" : "none")}); made {ShadowsMade} shown {ShadowsShown} objects adopted {ObjectsAdopted}; " +
            $"culled meshes put aside {ShadowCulled.Count} cut copies {ShadowCrops.Count}; keep {_keepShadow} adopt {_adoptObjects} {LastShadowError}; now {RootState(_shadow)}; {ShadowNote}; shields {ShieldsMade} destroys refused {ShieldSaves} (rename {_shieldRename} guard {_shieldDestroy}); renderers kept off until placed {UnplacedHidden}; camera frames held at a map change {CameraHolds}; own shadows loaded {OwnShadowLoads} made {OwnShadowsMade}; ghosts {GhostsMade}{(_ghost != null ? " (one of " + _ghostId + " up)" : "")} (event still awaited {CsrPending})";
    }
}
