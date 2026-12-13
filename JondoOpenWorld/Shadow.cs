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
        private static long _shadowAsCentre;
        internal static bool _shadowCentreCut = true, _prepareCutLater;
        public static int ShadowCentreCuts;

        /// <summary>The map the cull takes as the current one: the old map's shadow from the request to the recentre.</summary>
        private static MapRenderer CullCentre(MapRenderer main)
        {
            if (_shadowAsCentre == 0) return main;
            if (_shadowCentreCut && main.dfkf == _shadowAsCentre && ByMap.TryGetValue(_shadowAsCentre, out var s) && Alive(s) && Placed.Contains(s.Pointer))
                return s;
            _shadowAsCentre = 0;
            return main;
        }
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
            // FaintPieces stay: they are the map's own (by map id), and the map may be drawn again.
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
                var v = Managed(c.Mesh.vertices);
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
            if (__0 == null) return true;
            if (_whiteWatchLeft > 0) NoteDestroy(__0);
            IntPtr p = __0.Pointer;
            if (Shielded.Count > 0 && Shielded.Contains(p)) { ShieldSaves++; return false; }
            if (_guardMerged && _metaRendererNow != IntPtr.Zero && _mode != 0 && MergedOfCopies(_metaRendererNow).Contains(p)) { MergedSaves++; return false; }
            return true;
        }

        // The client's metadata step for a map destroys the merged layers it has on record (MergedBackground_N,
        // MergedForeground_N), and those are often drawn by a copy too: the copy it took over when the player
        // walked in, shown again as the shadow when the player walks off. The map just left lost its ground
        // (black) or its foreground (white patches) until it was loaded again. A merged texture a drawn copy
        // still uses is refused to that step; the mod frees it with the copy (the purge of a dropped map).
        internal static bool _guardMerged = true;
        public static int MergedSaves;
        private static int _mergedFrame = -1;
        private static IntPtr _mergedFor;
        private static readonly HashSet<IntPtr> MergedInUse = new HashSet<IntPtr>();
        private static HashSet<IntPtr> MergedOfCopies(IntPtr stepping)
        {
            if (_mergedFrame == _frame && _mergedFor == stepping) return MergedInUse;
            _mergedFrame = _frame; _mergedFor = stepping; MergedInUse.Clear();
            var main = Main();
            void Add(MapRenderer r)
            {
                if (r == null || r.dfkh == null || r.Pointer == stepping || (main != null && r.Pointer == main.Pointer)) return;
                var t = r.dfkh.transform;
                for (int i = 0; i < t.childCount; i++)
                {
                    var c = t.GetChild(i);
                    if (c == null || !c.name.StartsWith("Merged")) continue;
                    var rend = c.GetComponent<Renderer>();
                    if (rend == null) continue;
                    foreach (var m in WholeMaterials(rend))      // with the slots the gate holds
                    {
                        if (m == null) continue;
                        foreach (int prop in m.GetTexturePropertyNameIDs()) { var tx = m.GetTexture(prop); if (tx != null) MergedInUse.Add(tx.Pointer); }
                    }
                }
            }
            foreach (var r in ByMap.Values) Add(r);
            Add(_shadow);
            return MergedInUse;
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
                // The textures the client made for the map (its merged layers, the atlas of its sortable layer) go
                // the same way as its meshes. The slots the gate holds count too (Gate.cs: a submesh off the screen
                // has its material taken away): a map reached by a teleport while it stood out of view had every
                // slot of its atlas taken, the atlas was not held back, and the client destroyed it when the player
                // walked off; the map's houses turned into scraps of other pictures until it was loaded again.
                foreach (var rend in g.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (var m in WholeMaterials(rend))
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
        private static readonly List<Mesh> GhostOwnMeshes = new List<Mesh>();
        public static int GhostsMade;
        public static string GhostNote = "";

        private static void MakeGhost(long id)
        {
            DropGhost(_cacheFor == id);
            if (_cacheFor != id) { FreeGhostCache(); _cacheFor = id; }
            var main = Main();
            if (main == null || main.dfkf != id || !_shieldDestroy) return;
            long t0 = Clock();
            ShieldMeshes(main);
            GhostFresh.Clear();
            int staleQ = GhostStaleQueues, staleT = GhostStaleTextures;
            var root = new GameObject("openworld_ghost_" + id);
            var layers = new HashSet<IntPtr>();
            int cropsTaken = 0, backdropsTaken = 0, seenTwice = 0, hidden = 0, noMesh = 0;
            // The two roots are often one and the same object: its pieces were copied twice and drawn twice.
            var roots = new[] { main.dfkh, main.dfkn };
            for (int gi = 0; gi < roots.Length; gi++)
            {
                var g = roots[gi];
                if (g == null || (gi == 1 && roots[0] != null && roots[0].Pointer == g.Pointer)) continue;
                foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!layers.Add(mr.Pointer)) { seenTwice++; continue; }
                    if (!EnabledOf(mr) || mr.forceRenderingOff) { hidden++; continue; }      // what the mod hid stays hidden
                    // The water's refraction samples what was drawn under it this frame: a copy left alone drew black
                    // over the whole map (Sufokia's depths) once the map under it was gone.
                    if (mr.gameObject.name.StartsWith("refraction")) { hidden++; continue; }
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) { noMesh++; continue; }
                    var go = new GameObject(mr.gameObject.name) { layer = mr.gameObject.layer };
                    go.transform.SetParent(root.transform, false);
                    var t = mr.transform;
                    go.transform.position = t.position; go.transform.rotation = t.rotation; go.transform.localScale = t.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var r = go.AddComponent<MeshRenderer>();
                    var mats = mr.sharedMaterials;
                    for (int k = 0; k < mats.Length; k++) mats[k] = GhostMaterial(mats[k], true);
                    r.sharedMaterials = mats;
                    r.sortingLayerID = mr.sortingLayerID; r.sortingOrder = mr.sortingOrder;
                    // The client fades what the player walks behind (a roof, a tent) through the renderer's own
                    // properties: the ghost's piece fades as the map's did.
                    if (mr.HasPropertyBlock()) { var block = new MaterialPropertyBlock(); mr.GetPropertyBlock(block); r.SetPropertyBlock(block); }
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                    GhostAssets.Add(mf.sharedMesh);
                    foreach (var m in mr.sharedMaterials) if (m != null) GhostAssets.Add(m);
                }
            }
            // The pieces of its layers the culls copied out (a layer cut at a map's edge, a tall building kept
            // whole) go with the layers too: the ghost takes them over as they are.
            for (int k = Crops.Count - 1; k >= 0; k--)
            {
                var c = Crops[k];
                if (c.Layer == null || !layers.Contains(c.Layer.Pointer) || !Alive(c.Go)) continue;
                c.Go.transform.SetParent(root.transform, true);
                var cm = c.Rend.sharedMaterials;
                for (int i = 0; i < cm.Length; i++) cm[i] = GhostMaterial(cm[i], true);
                c.Rend.sharedMaterials = cm;
                if (c.Mesh != null && Alive(c.Mesh)) GhostOwnMeshes.Add(c.Mesh);
                Crops.RemoveAt(k);
                cropsTaken++;
            }
            // The map's backdrops (its ground drawn on past its edges, where no map is) go with its layers: the
            // ghost takes them over, and the next cull makes new ones for the maps around the new centre.
            for (int k = Backdrops.Count - 1; k >= 0; k--)
            {
                var bd = Backdrops[k];
                if (bd.Map != id || !Alive(bd.Go)) continue;
                bd.GoT.SetParent(root.transform, true);
                var bm = bd.Rend.sharedMaterials;
                for (int i = 0; i < bm.Length; i++) bm[i] = GhostMaterial(bm[i], true);
                bd.Rend.sharedMaterials = bm;
                if (Alive(bd.Mesh)) GhostOwnMeshes.Add(bd.Mesh);
                Backdrops.RemoveAt(k);
                backdropsTaken++;
            }
            // The map's stencil quads (its rectangle and the empty squares round it) go to the ghost too, under a
            // number of its own and drawn after every map's: the next cull gave the empty squares to a neighbour,
            // whose dark margin drew there over the ghost. The ghost's ground tests that number; its decor does not.
            int ghostClipped = 0; string writerNote = StencilWriters.ContainsKey(id) ? (StencilRefOf.ContainsKey(id) ? "writer" : "writer, no ref") : "no writer";
            if (StencilWriters.TryGetValue(id, out var gw) && Alive(gw.Go) && StencilRefOf.TryGetValue(id, out int oldRef))
            {
                StencilWriters.Remove(id); StencilRefOf.Remove(id);
                _ghostWriter = gw;
                gw.Mat.SetFloat("_StencilRef", GhostStencilRef); gw.FeatherMat.SetFloat("_StencilRef", GhostStencilRef); gw.Ref = GhostStencilRef;
                foreach (var part in new[] { gw.Go, gw.CornerGo, gw.FeatherGo })
                {
                    if (!Alive(part)) continue;
                    part.transform.SetParent(root.transform, true);
                    var pr = part.GetComponent<MeshRenderer>();
                    if (pr != null) pr.sortingOrder = short.MinValue + 3;
                }
                foreach (var (ptr, orig) in GhostMatsOrig)
                {
                    if (orig == null || !GhostMats.TryGetValue(ptr, out var copy) || copy == null || !orig.HasProperty("_StencilRef")) continue;
                    if ((int)orig.GetFloat("_StencilComp") == CompEqual && (int)orig.GetFloat("_StencilRef") == oldRef)
                    { copy.SetFloat("_StencilRef", GhostStencilRef); copy.SetFloat("_StencilComp", CompEqual); ghostClipped++; }
                }
            }
            _ghost = root; _ghostId = id; _ghostFrame = _frame; _ghostLeft = false; _ghostSeenAt = 0; _ghostOffset = Vector3.zero;
            GhostsMade++;
            Spend("ghost", t0);
            GhostNote = $"ghost of {id} at t{_frame}: copies made beforehand out of date: {GhostStaleQueues - staleQ} queues, {GhostStaleTextures - staleT} textures";
            if (_trace) TraceMain(GhostNote);
            if (_trace) TraceMain($"ghost of {id}: {root.transform.childCount} layers, {GhostTextures.Count} textures copied, {cropsTaken} crops, {backdropsTaken} backdrops (of {Backdrops.Count + backdropsTaken}: {string.Join(",", Backdrops.Select(b => b.Map).Distinct())}); {writerNote}, {ghostClipped} clipped; skipped {seenTwice} twice {hidden} hidden {noMesh} meshless; ground " +
                string.Join(" ", root.GetComponentsInChildren<MeshRenderer>(false).Where(x => x.gameObject.name == "MergedBackground").Select(x => x.sharedMaterial).Where(x => x != null && x.HasProperty("_StencilComp")).Select(x => x.GetFloat("_StencilComp") + "/" + x.GetFloat("_StencilRef"))));
        }

        // The ground's materials draw only where the map's stencil number is, and the map's stencil goes with it;
        // the decor's textures come from the client's bundles, which it unloads with the map (an unload no Destroy
        // guard sees: the decor turned white or black). The ghost draws through copies of the materials that do not
        // test the stencil, with copies of the bundle textures made on the graphics card (all freed with the ghost).
        private static readonly Dictionary<IntPtr, Material> GhostMats = new Dictionary<IntPtr, Material>();
        private static readonly Dictionary<IntPtr, Material> GhostMatsOrig = new Dictionary<IntPtr, Material>();
        private static StencilWriter _ghostWriter;
        private const int GhostStencilRef = 254;
        private static readonly Dictionary<IntPtr, Texture> GhostTextures = new Dictionary<IntPtr, Texture>();
        public static int GhostTexturesCopied;

        public static int GhostStaleQueues, GhostStaleTextures;
        internal static bool _ghostRuntime = true;     // console "ghostruntime": the textures made at run time copied too
        private static bool GhostSkips(Texture t) => t == null || (!_ghostRuntime && t.GetInstanceID() < 0);
        private static readonly HashSet<IntPtr> GhostFresh = new HashSet<IntPtr>();      // copies made or refreshed for this ghost

        /// <param name="now">For a ghost made now: a copy made beforehand is brought up to date. The client gives
        /// its sortable layer's materials a new queue, and the texture of whatever piece their slot holds, each
        /// time it orders the map: a copy of minutes ago drew a house with another piece's texture page (nothing
        /// of it shown, a black hole in its shape where no ground is painted under it) or out of its place.</param>
        private static Material GhostMaterial(Material m, bool now = false)
        {
            if (m == null) return null;
            if (GhostMats.TryGetValue(m.Pointer, out var done))
            {
                if (now && done != null && GhostFresh.Add(m.Pointer))
                {
                    try
                    {
                        int q = m.renderQueue;
                        bool stale = done.renderQueue != q;
                        if (stale) GhostStaleQueues++;
                        foreach (int prop in m.GetTexturePropertyNameIDs())
                        {
                            var t = m.GetTexture(prop);
                            var want = GhostSkips(t) ? t : GhostTextureOf(t) ?? t;
                            var has = done.GetTexture(prop);
                            if ((want == null) != (has == null) || (want != null && has != null && want.Pointer != has.Pointer)) { stale = true; GhostStaleTextures++; }
                        }
                        if (stale)
                        {
                            done.CopyPropertiesFromMaterial(m);
                            done.renderQueue = q;
                            if (StencilTouched.ContainsKey(m.Pointer)) done.SetFloat("_StencilComp", CompAlways);
                            foreach (int prop in m.GetTexturePropertyNameIDs())
                            {
                                var t = m.GetTexture(prop);
                                if (GhostSkips(t)) continue;
                                var copy = GhostTextureOf(t);
                                if (copy != null) done.SetTexture(prop, copy);
                            }
                        }
                    }
                    catch (Exception ex) { LastShadowError = "ghost refresh: " + ex.Message; }
                    GhostWind(m, done);
                }
                return done;
            }
            if (now) GhostFresh.Add(m.Pointer);
            var free = new Material(m);
            GhostWind(m, free);
            if (StencilTouched.ContainsKey(m.Pointer)) free.SetFloat("_StencilComp", CompAlways);
            foreach (int prop in m.GetTexturePropertyNameIDs())
            {
                var t = m.GetTexture(prop);
                // A texture made at run time is copied too. The client does not always destroy the merged ground
                // of a map it lets go (which the shield refuses): loading that map again as a neighbour while the
                // ghost stood, it painted it over, and the ghost went black with only its lights left over some
                // forty frames, until it was dropped (Moon 156500482, walking north).
                if (GhostSkips(t)) continue;
                var copy = GhostTextureOf(t);
                if (copy != null) free.SetTexture(prop, copy);
            }
            GhostOwn.Add(free);
            GhostMatsOrig[m.Pointer] = m;
            return GhostMats[m.Pointer] = free;
        }

        // The wind turns each tree about points the client sets on the material as lists, from code: a copy of the
        // material comes without them, and the shader then reads whatever list the piece drawn before it left (the
        // trees of the map walked off were gone or flung elsewhere for as long as the ghost stood, after every
        // teleport). The lists are copied by hand, and moved with the ghost when the world recentres.
        private static readonly string[] GhostLists = { "_WSBendCenters", "_WSBendStarts", "_BendAxes" };
        private static int[] _ghostListIds;
        private static Vector3 _ghostOffset;
        public static int GhostWindCopied;
        private static readonly Dictionary<IntPtr, Material> GhostMoving = new Dictionary<IntPtr, Material>();   // the copies with points in the world
        private static void GhostWind(Material from, Material to)
        {
            bool moves = false;
            try
            {
                _ghostListIds ??= GhostLists.Select(n => Shader.PropertyToID(n)).ToArray();
                PivotOriginal.Remove(to.Pointer); BendOriginal.Remove(to.Pointer);      // what it held before is another piece's
                for (int i = 0; i < GhostLists.Length; i++)
                {
                    var list = from.GetVectorArray(GhostLists[i]);
                    if (list == null || list.Length == 0) { if (i == 0) break; continue; }
                    to.SetVectorArray(_ghostListIds[i], list);
                    if (i == 0) { GhostWindCopied++; moves = true; }
                }
                // What turns or swells about a point of its own (a mill's sails) moves with the ghost as well.
                if (!moves)
                    foreach (var prop in _pivotProps)
                        if (from.HasProperty(prop) && from.GetVector(prop) != Vector4.zero) { moves = true; break; }
            }
            catch (Exception ex) { LastShadowError = "ghost wind: " + ex.Message; }
            if (moves) GhostMoving[to.Pointer] = to; else GhostMoving.Remove(to.Pointer);
        }

        /// <summary>The ghost's own copy of one of the map's textures (made once), or null when it cannot be copied.</summary>
        private static Texture GhostTextureOf(Texture t)
        {
            if (GhostTextures.TryGetValue(t.Pointer, out var copy)) return copy;
            copy = null;
            try
            {
                var t2 = t.TryCast<Texture2D>();
                if (t2 != null)
                {
                    var c = new Texture2D(t2.width, t2.height, t2.graphicsFormat, t2.mipmapCount,
                                          t2.mipmapCount > 1 ? UnityEngine.Experimental.Rendering.TextureCreationFlags.MipChain : UnityEngine.Experimental.Rendering.TextureCreationFlags.None)
                    { name = "openworld_ghost_" + t2.name, filterMode = t2.filterMode, wrapMode = t2.wrapMode, anisoLevel = t2.anisoLevel };
                    Graphics.CopyTexture(t2, c);
                    copy = c;
                    GhostTexturesCopied++;
                }
            }
            catch (Exception ex) { LastShadowError = "ghost texture: " + ex.Message; }
            return GhostTextures[t.Pointer] = copy;
        }

        /// <summary>Console "ghostcheck": how the copies made for a ghost differ from the materials they stand for.</summary>
        internal static void GhostCheck(System.Text.StringBuilder sb)
        {
            int n = 0, bendOrig = 0, bendLost = 0, bendOff = 0, pivotOff = 0, queueOff = 0, keywordOff = 0, listed = 0;
            foreach (var (ptr, orig) in GhostMatsOrig)
            {
                if (orig == null || !GhostMats.TryGetValue(ptr, out var copy) || copy == null) continue;
                n++;
                try
                {
                    if (copy.renderQueue != orig.renderQueue) queueOff++;
                    if (string.Join(",", orig.shaderKeywords) != string.Join(",", copy.shaderKeywords)) keywordOff++;
                    foreach (var prop in _pivotProps)
                        if (orig.HasProperty(prop) && orig.GetVector(prop) != copy.GetVector(prop)) { pivotOff++; break; }
                    foreach (var prop in BendPoints.Concat(new[] { "_BendAxes" }))
                    {
                        Vector4[] a = null, b = null;
                        try { a = orig.GetVectorArray(prop); } catch { }
                        try { b = copy.GetVectorArray(prop); } catch { }
                        if (a == null || a.Length == 0) continue;
                        bendOrig++;
                        if (b == null || b.Length != a.Length) { bendLost++; if (listed++ < 6) sb.AppendLine($"  {orig.name} {prop}: {a.Length} in the map's, {(b == null ? "none" : b.Length.ToString())} in the copy"); }
                        else if (!a.SequenceEqual(b)) { bendOff++; if (listed++ < 6) sb.AppendLine($"  {orig.name} {prop}[0]: {a[0]} in the map's, {b[0]} in the copy"); }
                    }
                }
                catch (Exception ex) { sb.AppendLine("  " + ex.Message); }
            }
            sb.AppendLine($"ghost copies {n} (for {_cacheFor}; wind lists copied {GhostWindCopied} times): queue differs {queueOff}, keywords {keywordOff}, pivots {pivotOff}; wind arrays {bendOrig}, missing in the copy {bendLost}, other values {bendOff}");
        }

        private static void FreeGhostCache()
        {
            foreach (var m in GhostOwn)
            {
                if (ReferenceEquals(m, null)) continue;
                PivotOriginal.Remove(m.Pointer); BendOriginal.Remove(m.Pointer);
                if (m != null) UnityEngine.Object.Destroy(m);
            }
            GhostOwn.Clear(); GhostMats.Clear(); GhostMoving.Clear(); GhostMatsOrig.Clear(); GhostFresh.Clear();
            foreach (var t in GhostTextures.Values) if (t != null) UnityEngine.Object.Destroy(t);
            GhostTextures.Clear();
            _cacheFor = 0; _preQueue = null;
        }

        // Copying the map's materials and textures when the player walks off took some 25 ms of the frame and as
        // much again on the graphics card (100 ms frames). They are copied beforehand, a millisecond's worth a
        // frame, while the player stands on a map that has no shadow (after a teleport or a login).
        private static long _cacheFor;
        private static Queue<Material> _preQueue;
        public static int GhostMaterialsPrepared;
        private static void PreGhostTick(MapRenderer main, bool settled)
        {
            if (!settled || _ghost != null || _handoffId != 0 || !_shieldDestroy || main == null) return;
            long id = main.dfkf;
            if (_shadow != null && _shadowId == id) { if (_cacheFor != 0) FreeGhostCache(); return; }
            if (_cacheFor != id) { FreeGhostCache(); _cacheFor = id; }
            if (_preQueue == null)
            {
                _preQueue = new Queue<Material>();
                var seen = new HashSet<IntPtr>();
                foreach (var g in new[] { main.dfkh, main.dfkn })
                {
                    if (g == null) continue;
                    foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(false))
                        foreach (var m in mr.sharedMaterials)
                            if (m != null && seen.Add(m.Pointer)) _preQueue.Enqueue(m);
                }
            }
            if (_preQueue.Count == 0) return;
            long t0 = Clock();
            while (_preQueue.Count > 0 && MsSince(t0) < 1.0)
            {
                var m = _preQueue.Dequeue();
                if (m != null) { GhostMaterial(m); GhostMaterialsPrepared++; }
            }
            Spend("ghost.prepare", t0);
        }

        private static void DropGhost(bool keepCache = false)
        {
            if (_ghost == null && GhostAssets.Count == 0 && GhostOwn.Count == 0 && GhostOwnMeshes.Count == 0) return;
            if (_ghost != null) UnityEngine.Object.Destroy(_ghost);
            _ghost = null;
            if (!keepCache) FreeGhostCache();
            if (_ghostWriter != null) { DropWriter(_ghostWriter); _ghostWriter = null; }
            foreach (var m in GhostOwnMeshes) if (m != null) UnityEngine.Object.Destroy(m);
            GhostOwnMeshes.Clear();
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
            // Its square no longer counts as a drawn map (Backdrop.cs): the layers round it are ruled again.
            if (_phantom) { _phantom = false; _culledSignature = int.MinValue; }
        }

        /// <summary>The ghost goes once the map's copy has been drawn for a few frames, if the player comes back
        /// to it, or after half a minute.</summary>
        private static void GhostTick()
        {
            if (_ghost == null) { if (GhostAssets.Count > 0) DropGhost(); return; }
            if (_centerId != _ghostId) _ghostLeft = true;
            bool drawn = ByMap.TryGetValue(_ghostId, out var r) && r != null && Placed.Contains(r.Pointer) && r.currentMapRendered
                         && !ShowLater.Contains(_ghostId);
            // The map's own copy came in unclipped (its stencil number and quads are given by a cull): a cull is
            // forced at once, or its margins, black past the map's art, drew over the maps round it until the next.
            if (drawn && _ghostSeenAt == 0) { _ghostSeenAt = _frame; _culledSignature = int.MinValue; }
            if ((drawn && _frame >= _ghostSeenAt + 3) || (_ghostLeft && _centerId == _ghostId) || _frame > _ghostFrame + 1800) DropGhost();
        }

        private static void ShiftGhost(Vector3 shift)
        {
            if (_ghost == null) return;
            var t = _ghost.transform;
            t.position = PositionOf(t) - shift;
            // Its trees turn about points in the world: they go with it.
            _ghostOffset -= shift;
            var add = new Vector4(_ghostOffset.x, _ghostOffset.y, 0, 0);
            foreach (var copy in GhostMoving.Values)
                if (copy != null)
                    try { PivotsOf(copy, add); } catch { }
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
            Spend("shadow.off", ts); ts = Clock();
            NoteSprites(id, r);
            Spend("shadow.sprites", ts);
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
            _orderFirst = id; _orderFirstUntil = _frame + 40;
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
        internal static bool _holdWorld = true;
        public static int WorldsHeld, WorldsGhosted, WorldsNotHeld, WorldHoldsTimedOut;
        private static long _heldFor;                // the board or room the client is loading while the world is held
        private static float _heldAt;
        private static bool _heldAborted;
        private const float HoldSeconds = 2f;
        internal static readonly List<string> HeldLog = new List<string>();
        public static int WorldsReleasedLate;

        /// <summary>
        /// After the client's load has run its step of the frame. The step that builds the board puts it in the
        /// scene (a root "map_<id>" with its pictures) one frame before the renderer takes the board's id and
        /// calls it rendered: left to the next frame's work, the board was drawn once over the held world, at the
        /// world's zoom. The world goes in this same frame instead, and the camera is the client's again
        /// (CameraTick, later in the frame, on "_indoor").
        /// </summary>
        private static void HeldLateTick()
        {
            if (_heldFor == 0 || _mode == 0) return;
            try
            {
                var main = Main();
                if (main == null) return;
                bool shows = RootInScene(main, _heldFor);
                if (HeldLog.Count < 60) HeldLog.Add($"t{_frame} late: id {main.dfkf} rendered {main.currentMapRendered} board in the scene {shows}");
                if (!shows) return;
                _heldFor = 0;
                ClearExtras(); ShowMasks();
                _indoor = true; _aloneChecked = true;
                WorldsReleasedLate++;
            }
            catch (Exception ex) { LastShadowError = "held: " + ex.Message; }
        }

        /// <summary>
        /// True while the world is held for a board or a room that is not drawn yet: nothing of the frame's work on
        /// the world runs (it would clear it). Ends when that map is drawn, or after HoldSeconds.
        /// </summary>
        private static bool WorldHeld(MapRenderer main, long id)
        {
            if (_heldFor == 0) return false;
            bool drawn = id == _heldFor && main.currentMapRendered;
            if (HeldLog.Count < 60) HeldLog.Add($"t{_frame} update: id {id} rendered {main.currentMapRendered} held for {_heldFor}");
            if (!drawn && Time.realtimeSinceStartup - _heldAt < HoldSeconds)
            {
                if (!_heldAborted) { _heldAborted = true; AbortLoad(); }      // a neighbour's load in flight stops, as at any change of centre
                return true;
            }
            if (!drawn) WorldHoldsTimedOut++;
            _heldFor = 0;
            return false;
        }
        private static void PrepareHop(long target)
        {
            if (!_keepShadow || _mode == 0 || _centerId == 0 || target == _centerId || target == _preparedFor) return;
            _preparedFor = target;
            try
            {
                // A map with no world round it (a fight's board, a house, a dungeon room). The client's reset leaves a
                // black square where its own map stood while it loads the next one, and the world round it was cleared
                // part of the way through that load: the maps round a black square, then a black screen, then the
                // board. The map left is drawn by its shadow instead, as at a walk into a neighbour (by a ghost of its
                // own pieces when it has no copy yet), and the world is held as it is until the board is drawn
                // (PanoramaTick): it takes the world's place in one frame.
                if (_holdWorld && !_indoor && !Wanted.ContainsKey(target) && ByMap.Count > 0 && (!IsOutdoor(target) || IsInstanceMap(target)))
                {
                    long from = _centerId;
                    bool held = false;
                    _parkFor = from;        // its neighbours are put away when the world goes (Park.cs)
                    if (ShowShadow(from))
                    {
                        _shadowAsCentre = from; _cullAgain = true;
                        if (_shadowCentreCut) { var m = Main(); if (m != null) { _cullUrgentFrame = _frame; CullIfChanged(m); } }
                        if (_adoptObjects && ByMap.TryGetValue(from, out var left) && left != null) AdoptObjects(from, left);
                        WorldsHeld++; held = true;
                    }
                    else
                    {
                        MakeGhost(from);
                        if (_ghost != null) { WorldsGhosted++; held = true; } else WorldsNotHeld++;
                    }
                    if (held) { _heldFor = target; _heldAt = Time.realtimeSinceStartup; _heldAborted = false; HeldLog.Clear(); HeldLog.Add($"t{_frame} held for {target} from {from}"); }
                    return;
                }
                if (!Wanted.ContainsKey(target) || !ByMap.TryGetValue(target, out var copy) || copy == null) return;
                long ts = Clock();
                Shield(target, copy);
                Spend("prepare.shield", ts);
                long old = _centerId;
                ts = Clock();
                if (!ShowShadow(old)) { if (!ByMap.ContainsKey(old)) MakeGhost(old); return; }
                Spend("prepare.show", ts);
                // The shadow kept the cut it had as a neighbour of the map before (its bands toward the maps round it
                // given to them): drawn so where the current map stands, those bands were black holes until the
                // recentre. Until then it is cut as the current map, at once, before the client's reset. (Put off to
                // the next frame, to share out this one's 15-30 ms, it left dark bands in two crossings of four.)
                _shadowAsCentre = old; _cullAgain = true;
                if (_shadowCentreCut)
                {
                    if (_prepareCutLater) _clientHeavyFrame = _frame;
                    else { var m = Main(); if (m != null) { _cullUrgentFrame = _frame; CullIfChanged(m); } }
                }
                ts = Clock();
                if (_adoptObjects) AdoptObjects(old, ByMap[old]);
                Spend("prepare.adopt", ts);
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
            // A change with no request from the player: the copies of the map's sprites are taken here.
            long ta = Clock();
            if (!ThingsLeftWaiting(old)) ThingsLeftSnapshot(old, mine);
            Spend("adopt.snapshot", ta); ta = Clock();
            var adopted = new List<Transform>();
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
                        var child = c.GetChild(k);
                        child.SetParent(home, true);
                        adopted.Add(child);
                        ObjectsAdopted++;
                    }
                }
            }
            Spend("adopt.move", ta); ta = Clock();
            NoteElementsLeft(old, adopted);
            Spend("adopt.elements", ta); ta = Clock();
            KeepInteractivesLeft(old, adopted, Home("InteractiveRoot"));
            Spend("adopt.interactives", ta); ta = Clock();
            NoteAdopted(old, adopted);
            NoteStatedThings(old, adopted);
            Spend("adopt.note", ta); ta = Clock();
            foreach (var root in mine)
                for (int i = 0; i < root.childCount; i++)
                {
                    var c = root.GetChild(i);
                    if (c.name == "AnimatedObjectRoot" || c.name == "InteractiveRoot") ForgetChildren(c);
                }
        }

        internal static string ShadowStats() =>
            $"shadow of {_shadowId} ({(_shadow != null ? "held" : "none")}); made {ShadowsMade} shown {ShadowsShown} objects adopted {ObjectsAdopted}; " +
            $"culled meshes put aside {ShadowCulled.Count} cut copies {ShadowCrops.Count}; keep {_keepShadow} adopt {_adoptObjects} {LastShadowError}; now {RootState(_shadow)}; {ShadowNote}; shields {ShieldsMade} (merged layers kept from the client's metadata step {MergedSaves}; element sprites noted {SpritesNoted}, mended {SpritesMended}) destroys refused {ShieldSaves} (rename {_shieldRename} guard {_shieldDestroy}); renderers kept off until placed {UnplacedHidden}; camera frames held at a map change {CameraHolds}; own shadows loaded {OwnShadowLoads} made {OwnShadowsMade}; ghosts {GhostsMade}{(_ghost != null ? " (one of " + _ghostId + " up)" : "")} (event still awaited {CsrPending})";
    }
}
