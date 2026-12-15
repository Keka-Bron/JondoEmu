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
    /// What a neighbour needs to look right away from the origin.
    /// Pivots: the map shader animates decor around points kept in each material in map coordinates. Rotation and
    /// scale use _RotationCenter and _ScalePivot against the vertex as the mesh holds it. The wind works on the
    /// world position: each wind-sensitive piece is a chain of up to three bends, and bend i turns the vertex
    /// around _WSBendCenters[i] by an angle that grows with its distance from _WSBendStarts[i] along _BendAxes[i]
    /// (the noise that drives the gusts is read at _WSBendStarts[0] too). The client always draws a map at the
    /// origin, so vertices and points agree; a neighbour drawn 1204 x 860 away turns every leaf around a point one
    /// map away: a bag on the ground rises and stretches like gum, leaves fly across the screen. The fix adds the
    /// neighbour's offset to those points (the axes are directions and stay).
    /// Depth: inside a map the sortable decor is ordered by material render queue, by rows. Between maps the queues
    /// mean nothing (a fence at the bottom of the north map has a higher queue than a roof at the top of the current
    /// map). Renderer.sortingOrder sorts before the queue: backgrounds first, then each row of maps from north to
    /// south, foregrounds last; the current map and its entities keep order 0.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _fixPivots = true, _depthByRow = true;
        private static bool _showAnimated = true, _showInteractives = true, _showParticles;
        private static string[] _pivotProps = { "_RotationCenter", "_ScalePivot" };
        private static readonly Dictionary<IntPtr, (Material m, Vector4[] original)> PivotOriginal = new Dictionary<IntPtr, (Material, Vector4[])>();
        private static readonly string[] BendPoints = { "_WSBendCenters", "_WSBendStarts" };
        private static readonly Dictionary<IntPtr, (Material m, Vector4[][] original)> BendOriginal = new Dictionary<IntPtr, (Material, Vector4[][])>();
        public static int BendShifted;
        private static readonly Dictionary<IntPtr, Renderer> OrderTouched = new Dictionary<IntPtr, Renderer>();
        private static readonly Dictionary<IntPtr, GameObject> ObjectsHidden = new Dictionary<IntPtr, GameObject>();

        /// <summary>Pivots and depth for every drawn map; cheap, run whenever a map is placed or moved.</summary>
        // After a step every drawn map moved and had its wind points set anew in that frame (some 14 ms): the
        // maps next to the centre are done at once, the farther ones (off screen) a couple of milliseconds a frame.
        private static bool _sceneryPending;
        internal static bool _sceneryInView = true;
        public static int SceneryPutOff;

        /// <summary>A map placed at off overlaps the camera's view, widened by margin (trees stand out of their map).</summary>
        private static bool MapInView(Vector3 off, float margin)
        {
            if (_zoomNow <= 0f) return true;
            float halfW = _zoomNow * _aspect + MapW / 2f + margin, halfH = _zoomNow + MapH / 2f + margin;
            return Math.Abs(off.x - _camAt.x) < halfW && Math.Abs(off.y + GridCentreY - _camAt.y) < halfH;
        }
        internal static void Scenery(MapRenderer main)
        {
            try
            {
                _sceneryPending = false;
                long t0 = Clock();
                foreach (var (mapId, r) in ByMap)
                {
                    if (Wanted.TryGetValue(mapId, out var off))
                    {
                        // What is on the screen at once; the rest a couple of milliseconds a frame. The ring round
                        // the centre all at once cost 11-14 ms in the recentre's frame where scenery is thick (676
                        // materials' wind points), most of it maps behind the camera.
                        var (cx, cy) = CellOf(off);
                        bool later = _sceneryInView ? !MapInView(off, 300f) : Math.Max(Math.Abs(cx), Math.Abs(cy)) > 1;
                        if (later && MsSince(t0) > 2.0) { _sceneryPending = true; SceneryPutOff++; continue; }
                    }
                    SceneryOf(mapId, r);
                }
                if (main != null && main.dfkh != null) SetDepth(main, 0, _depthByRow);
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] scenery " + ex.Message); }
        }

        /// <summary>One drawn map's wind pivots, depth and piece order, for the place it stands at.</summary>
        private static void SceneryOf(long mapId, MapRenderer r)
        {
            if (r == null || r.dfkh == null || !Placed.Contains(r.Pointer)) return;
            var off = Wanted[mapId];
            // Walking every renderer and material of every drawn map at each new neighbour cost tens of
            // milliseconds a time: a map is prepared again only when where it stands or the settings changed.
            var done = (off, _fixPivots, _depthByRow, _orderNeighbours, _orderNeighbours && Orders.ContainsKey(mapId));
            if (SceneryDone.TryGetValue(r.Pointer, out var last) && last == done) return;
            SceneryDone[r.Pointer] = done;
            long t = Clock();
            ShiftPivots(r, _fixPivots ? off : default(Vector3));
            Spend("scenery.pivots", t); t = Clock();
            SetDepth(r, _depthByRow ? CellOf(off).y : 0, _depthByRow);
            Spend("scenery.depth", t); t = Clock();
            if (_depthByRow) OrderPieces(mapId, r);
            Spend("scenery.order", t);
        }

        // Per material, what it carries: the pivot properties it has (by id) and its bend arrays with a buffer of the
        // game's kept for each, so a map change asks nothing by name and makes no array (Scenery cost 6-8 ms a hop).
        private sealed class WindProps
        {
            public string Props;                                   // the _pivotProps they were looked up for
            public int[] PivotIds; public int[] PivotSlots;        // present properties, and their index in _pivotProps
            public int[] BendIds; public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>[] BendBufs;
        }
        private static readonly Dictionary<IntPtr, WindProps> WindByMaterial = new Dictionary<IntPtr, WindProps>();
        private static string _pivotKey;

        private static WindProps WindOf(Material m)
        {
            _pivotKey ??= string.Join(",", _pivotProps);
            if (WindByMaterial.TryGetValue(m.Pointer, out var w) && w.Props == _pivotKey) return w;
            if (WindByMaterial.Count > 8192) WindByMaterial.Clear();
            w = new WindProps { Props = _pivotKey };
            var ids = new List<int>(); var slots = new List<int>();
            for (int i = 0; i < _pivotProps.Length; i++)
                if (m.HasProperty(_pivotProps[i])) { ids.Add(Shader.PropertyToID(_pivotProps[i])); slots.Add(i); }
            w.PivotIds = ids.ToArray(); w.PivotSlots = slots.ToArray();
            w.BendIds = new int[BendPoints.Length];
            w.BendBufs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>[BendPoints.Length];
            for (int i = 0; i < BendPoints.Length; i++) w.BendIds[i] = Shader.PropertyToID(BendPoints[i]);
            return WindByMaterial[m.Pointer] = w;
        }

        // The materials under a map's root, listed once: the mod bumps _matVersion whenever it gives a renderer
        // other materials; a root made anew has another address and instance id.
        internal static int _matVersion;
        private static readonly Dictionary<IntPtr, (int id, int version, List<Material> mats)> MapMaterials = new Dictionary<IntPtr, (int, int, List<Material>)>();
        private static List<Material> MaterialsOf(GameObject root)
        {
            int id = root.GetInstanceID() * 397 ^ root.transform.childCount;     // a layer the client adds later
            if (MapMaterials.TryGetValue(root.Pointer, out var c) && c.id == id && c.version == _matVersion) return c.mats;
            if (MapMaterials.Count > 256) MapMaterials.Clear();
            long tl = Clock();
            var list = new List<Material>();
            var seen = new HashSet<IntPtr>();
            // The materials the gate holds back (Gate.cs: a submesh off the screen has an empty slot) are not here:
            // each gets its points when the gate gives it back (PivotsOf), not at every step of the player's.
            foreach (var rend in root.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var m in rend.sharedMaterials)
                    if (!ReferenceEquals(m, null) && m != null && seen.Add(m.Pointer)) list.Add(m);
            MapMaterials[root.Pointer] = (id, _matVersion, list);
            MaterialsListed += list.Count; Spend("pivots.list", tl);
            return list;
        }

        public static int MaterialsListed, PivotsSet;
        private static void ShiftPivots(MapRenderer r, Vector3 off)
        {
            var add = new Vector4(off.x, off.y, 0, 0);
            var mats = MaterialsOf(r.dfkh);
            long ts = Clock();
            foreach (var m in mats)
            {
                if (!Alive(m)) { MapMaterials.Remove(r.dfkh.Pointer); continue; }
                PivotsOf(m, add); PivotsSet++;
            }
            Spend("pivots.set", ts);
        }

        /// <summary>One material's wind points, for where its map stands.</summary>
        private static void PivotsOf(Material m, Vector4 add)
        {
            var w = WindOf(m);
            if (!PivotOriginal.TryGetValue(m.Pointer, out var o))
            {
                o = (m, _pivotProps.Select(p => m.HasProperty(p) ? m.GetVector(p) : Vector4.zero).ToArray());
                PivotOriginal[m.Pointer] = o;
            }
            for (int i = 0; i < w.PivotIds.Length; i++)
                if (w.PivotSlots[i] < o.original.Length) m.SetVector(w.PivotIds[i], o.original[w.PivotSlots[i]] + add);
            ShiftBends(m, add, w);
        }

        /// <summary>
        /// A material the gate gives back to its slot (its piece comes into view): while it was held back its map may
        /// have moved, and the points its tree turns about stayed where the map was - the tree turned about a place a
        /// map away, drifted off its trunk and came back with the wind.
        /// </summary>
        public static int PivotsGivenBack;
        private static void PivotsGivenBackTo(Material m, long mapId)
        {
            if (!_fixPivots || ReferenceEquals(m, null) || !Wanted.TryGetValue(mapId, out var off)) return;
            try { PivotsOf(m, new Vector4(off.x, off.y, 0, 0)); PivotsGivenBack++; } catch { }
        }

        /// <summary>The wind's bend points of one material, moved with its map (the originals are kept).</summary>
        private static unsafe void ShiftBends(Material m, Vector4 add, WindProps w)
        {
            if (!BendOriginal.TryGetValue(m.Pointer, out var o))
            {
                var arrays = new Vector4[BendPoints.Length][];
                for (int i = 0; i < BendPoints.Length; i++)
                {
                    try
                    {
                        var a = m.GetVectorArray(BendPoints[i]);
                        if (a != null && a.Length > 0) arrays[i] = (Vector4[])a;
                    }
                    catch { }
                }
                o = (m, arrays);
                BendOriginal[m.Pointer] = o;
            }
            for (int i = 0; i < BendPoints.Length; i++)
            {
                var src = o.original[i];
                if (src == null) continue;
                var buf = w.BendBufs[i];
                int n = src.Length;
                if (buf == null || buf.Length != n) w.BendBufs[i] = buf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(n);
                var dst = (Vector4*)DataOf(buf);
                for (int k = 0; k < n; k++) dst[k] = src[k] + add;
                m.SetVectorArray(w.BendIds[i], buf);
                BendShifted++;
            }
        }

        private static void RestoreBends(Material m)
        {
            if (m == null || !BendOriginal.TryGetValue(m.Pointer, out var o)) return;
            for (int i = 0; i < BendPoints.Length; i++)
                if (o.original[i] != null) m.SetVectorArray(BendPoints[i], o.original[i]);
            BendOriginal.Remove(m.Pointer);
        }

        /// <summary>Console "pivots": every drawn map's wind points against where the map stands. A point left a map
        /// behind turns its tree about a place a screen away: the tree drifts off and comes back.</summary>
        private static void PivotCheck(StringBuilder sb)
        {
            int ok = 0, none = 0, wrong = 0, shared = 0, listed = 0, held = 0;
            var owner = new Dictionary<IntPtr, long>();
            var main = Main();
            var all = ByMap.Select(kv => (id: kv.Key, r: kv.Value)).ToList();
            if (main != null && !all.Any(x => x.id == main.dfkf)) all.Add((main.dfkf, main));
            foreach (var (id, r) in all)
            {
                if (r == null || r.dfkh == null) continue;
                Wanted.TryGetValue(id, out var off);
                foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats = rend.sharedMaterials;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        var m = mats[s];
                        if (ReferenceEquals(m, null) || m == null) { if (!ReferenceEquals(TakenMaterial(rend.Pointer, s), null)) held++; continue; }
                        if (owner.TryGetValue(m.Pointer, out long other)) { if (other != id) shared++; continue; }
                        owner[m.Pointer] = id;
                        bool turns = m.IsKeywordEnabled("_ENABLEROTATION_ON") || m.IsKeywordEnabled("_ISWINDSENSITIVE_ON");
                        if (!PivotOriginal.TryGetValue(m.Pointer, out var o)) { if (turns) { none++; if (listed++ < 14) sb.AppendLine($"  {id} {rend.gameObject.name}[{s}] no points kept; centre {(m.HasProperty("_RotationCenter") ? m.GetVector("_RotationCenter").ToString() : "-")} map at {off.x:0},{off.y:0}"); } continue; }
                        bool bad = false;
                        for (int i = 0; i < _pivotProps.Length; i++)
                        {
                            if (!m.HasProperty(_pivotProps[i])) continue;
                            var cur = m.GetVector(_pivotProps[i]);
                            var want = o.original[i] + new Vector4(off.x, off.y, 0, 0);
                            if (Math.Abs(cur.x - want.x) > 0.5f || Math.Abs(cur.y - want.y) > 0.5f)
                            {
                                bad = true;
                                if (turns && listed++ < 14) sb.AppendLine($"  {id} {rend.gameObject.name}[{s}] {_pivotProps[i]} {cur.x:0},{cur.y:0} wanted {want.x:0},{want.y:0} (its own {o.original[i].x:0},{o.original[i].y:0}; map at {off.x:0},{off.y:0}) queue {m.renderQueue}");
                            }
                        }
                        if (bad) wrong++; else ok++;
                    }
                }
            }
            sb.AppendLine($"wind points: {ok} in step, {wrong} out of step, {none} turning with none kept, {shared} materials drawn by two maps; {held} held back by the gate (set when given back: {PivotsGivenBack} so far); listed {MaterialsListed}, set {PivotsSet}");
        }

        /// <summary>A map that goes away, or the mode turning off: its materials get their own points back.</summary>
        private static void RestorePivots(MapRenderer r)
        {
            if (r == null || r.dfkh == null) return;
            foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var m in WholeMaterials(rend))
                {
                    RestoreBends(m);
                    if (m == null || !PivotOriginal.TryGetValue(m.Pointer, out var o)) continue;
                    for (int i = 0; i < _pivotProps.Length; i++)
                        if (m.HasProperty(_pivotProps[i])) m.SetVector(_pivotProps[i], o.original[i]);
                    PivotOriginal.Remove(m.Pointer);
                }
        }

        private static void SetDepth(MapRenderer r, int row, bool on)
        {
            foreach (var rend in r.dfkh.GetComponentsInChildren<Renderer>(true))
            {
                string n = rend.gameObject.name;
                int order = !on ? 0 : n.StartsWith("MergedBackground") ? -1000 : n.StartsWith("MergedForeground") ? 1000 : -row * 10;
                if (rend.sortingOrder == order) continue;
                rend.sortingOrder = order;
                OrderTouched[rend.Pointer] = rend;
            }
        }

        private static readonly Dictionary<IntPtr, (Vector3 off, bool pivots, bool depth, bool order, bool ordered)> SceneryDone =
            new Dictionary<IntPtr, (Vector3, bool, bool, bool, bool)>();

        private static void RestoreScenery()
        {
            SceneryDone.Clear();
            foreach (var rend in OrderTouched.Values)
                if (rend != null) rend.sortingOrder = 0;
            OrderTouched.Clear();
            foreach (var (m, original) in PivotOriginal.Values)
            {
                if (m == null) continue;
                for (int i = 0; i < _pivotProps.Length; i++)
                    if (m.HasProperty(_pivotProps[i])) m.SetVector(_pivotProps[i], original[i]);
            }
            PivotOriginal.Clear();
            foreach (var m in BendOriginal.Values.Select(v => v.m).ToList()) RestoreBends(m);
            BendOriginal.Clear();
            foreach (var go in ObjectsHidden.Values)
                if (go != null) go.SetActive(true);
            ObjectsHidden.Clear();
        }

        /// <summary>
        /// The same ownership rule as the merged meshes, for a map's separate objects (animated elements,
        /// interactives): one standing outside its own map's grid, over another drawn map, is a margin copy.
        /// </summary>
        private static int CullObjects(List<(MapRenderer r, Vector3 origin, bool centre)> maps, List<Box> rects)
        {
            int hidden = 0;
            for (int i = 0; i < maps.Count; i++)
            {
                var (r, _, centre) = maps[i];
                if (r.dfkh == null) continue;
                var root = r.dfkh.transform;
                for (int k = 0; k < root.childCount; k++)
                {
                    var box = root.GetChild(k);
                    bool animated = box.name == "AnimatedObjectRoot";
                    if (!animated && (centre || box.name != "InteractiveRoot")) continue;
                    for (int j = 0; j < box.childCount; j++)
                    {
                        var c = box.GetChild(j);
                        var anchor = new Vector2(c.position.x, c.position.y);
                        bool hide = !rects[i].Contains(anchor) && rects.Where((_, x) => x != i).Any(rc => rc.Contains(anchor));
                        if (hide && c.gameObject.activeSelf) { c.gameObject.SetActive(false); ObjectsHidden[c.gameObject.Pointer] = c.gameObject; hidden++; }
                        else if (!hide && !c.gameObject.activeSelf && ObjectsHidden.Remove(c.gameObject.Pointer)) c.gameObject.SetActive(true);
                    }
                }
            }
            return hidden;
        }

        /// <summary>scenery [pivots 0|1] [depth 0|1] [anim 0|1] [inter 0|1] [part 0|1] [props a,b]: live switches.</summary>
        internal static void SceneryCommand(string[] a, StringBuilder sb)
        {
            for (int i = 1; i + 1 < a.Length; i += 2)
            {
                bool on = a[i + 1] == "1";
                switch (a[i])
                {
                    case "pivots": _fixPivots = on; break;
                    case "inview": _sceneryInView = on; break;
                    case "depth": _depthByRow = on; break;
                    case "bake": _bake = on; break;
                    case "trim": _trimGround = on; Uncull(); _culledSignature = int.MinValue; break;
                    case "feather": _featherBackdrops = on; Uncull(); _culledSignature = int.MinValue; break;
                    case "band": _featherBand = float.Parse(a[i + 1]); Uncull(); _culledSignature = int.MinValue; break;
                    case "stencil": _stencilClip = on; if (!on) StencilOff(); Uncull(); _culledSignature = int.MinValue; break;
                    case "anim": _showAnimated = on; break;
                    case "inter": _showInteractives = on; break;
                    case "part": _showParticles = on; break;
                    case "props":
                        RestoreScenery();
                        _pivotProps = a[i + 1].Split(','); _pivotKey = null;
                        break;
                }
            }
            sb.AppendLine($"bake {_bake} pivots {_fixPivots} (on screen first {_sceneryInView}, maps put off {SceneryPutOff}) depth {_depthByRow} anim {_showAnimated} inter {_showInteractives} part {_showParticles} props {string.Join(",", _pivotProps)}");
            var main = Main();
            if (main != null && _mode != 0)
            {
                foreach (var (mapId, r) in ByMap)
                    if (r != null && Placed.Contains(r.Pointer)) Place(r, Wanted[mapId]);
                Scenery(main); AlignRoots(); _culledSignature = 0;
            }
        }

        private static readonly string[] Features = { "_EnableTranslation", "_EnableRotation", "_EnableScale", "_EnableDistortion",
            "_EnableRefraction", "_EnableTextureOffset", "_EnableDissolve", "_EnableColorAnimation", "_EnableEmissive", "_IsWindSensitive", "_UseMapNoiseModifier", "_IsAnimator2D" };

        /// <summary>anim &lt;mapId|0&gt; [feature|all] [max]: materials with an animation switched on, their world bounds and settings.</summary>
        internal static void AnimProbe(string[] a, StringBuilder sb)
        {
            long id = long.Parse(a[1]);
            string want = a.Length > 2 ? a[2] : "all";
            int max = a.Length > 3 ? int.Parse(a[3]) : 20;
            var main = Main();
            var r = id == 0 || id == main.dfkf ? main : ByMap.TryGetValue(id, out var x) ? x : null;
            if (r?.dfkh == null) { sb.AppendLine("no such map"); return; }
            int shown = 0;
            var counts = new Dictionary<string, int>();
            foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = rend.GetComponent<MeshFilter>();
                var mesh = mf != null ? mf.sharedMesh : null;
                var mats = rend.sharedMaterials;
                Vector3[] verts = null;
                for (int s = 0; s < mats.Length; s++)
                {
                    var m = mats[s];
                    if (m == null) continue;
                    var on = Features.Where(f => m.HasProperty(f) && m.GetFloat(f) != 0).ToList();
                    bool swing = m.HasProperty("_ShouldSwingArray") && m.GetVector("_ShouldSwingArray") != Vector4.zero;
                    if (swing) on.Add("swing");
                    foreach (var f in on) counts[f] = counts.TryGetValue(f, out var n) ? n + 1 : 1;
                    if (on.Count == 0 || (want != "all" && !on.Any(f => f.Contains(want))) || shown >= max) continue;
                    shown++;
                    string bounds = "?";
                    if (mesh != null && mesh.isReadable && s < mesh.subMeshCount)
                    {
                        verts ??= Managed(mesh.vertices);
                        var d = mesh.GetSubMesh(s);
                        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                        for (int v = d.firstVertex; v < d.firstVertex + d.vertexCount && v < verts.Length; v++)
                        {
                            var w = mf.transform.TransformPoint(verts[v]);
                            x0 = Math.Min(x0, w.x); x1 = Math.Max(x1, w.x); y0 = Math.Min(y0, w.y); y1 = Math.Max(y1, w.y);
                        }
                        bounds = $"world x {x0:0}..{x1:0} y {y0:0}..{y1:0}";
                    }
                    else bounds = $"world x {rend.bounds.min.x:0}..{rend.bounds.max.x:0} y {rend.bounds.min.y:0}..{rend.bounds.max.y:0}";
                    sb.Append($"{rend.gameObject.name}#{s} {bounds} [{string.Join(",", on.Select(f => f.Replace("_Enable", "").Replace("_Is", "").Replace("_Use", "")))}]");
                    if (on.Contains("_EnableRotation")) sb.Append($" rot type {F(m, "_RotationType")} amp {F(m, "_RotationAmplitude"):0.###} freq {F(m, "_RotationFrequency"):0.##} centre {V(m, "_RotationCenter")}");
                    if (on.Contains("_EnableScale")) sb.Append($" scale type {F(m, "_ScaleType")} amp {F(m, "_ScaleAmplitude"):0.###} freq {F(m, "_ScaleFrequency"):0.##} pivot {V(m, "_ScalePivot")} axes {V(m, "_ScaleAxes")}");
                    if (on.Contains("_EnableTranslation")) sb.Append($" trans type {F(m, "_TranslationType")} amp {F(m, "_TranslationAmplitude"):0.###} freq {F(m, "_TranslationFrequency"):0.##} dir {V(m, "_TranslationDirection")}");
                    if (on.Contains("_EnableDistortion")) sb.Append($" disto vec {V(m, "_DistortionVector")} dir {V(m, "_DistortionDirection")} uvmode {F(m, "_DistortionUVMode")}");
                    if (on.Contains("_EnableRefraction")) sb.Append($" refr vec {V(m, "_RefractionVector")} uvmode {F(m, "_RefractionUVMode")}");
                    if (on.Contains("_IsWindSensitive")) sb.Append($" wind type {F(m, "_WindSensitiveType")}");
                    if (swing) sb.Append($" swing {V(m, "_ShouldSwingArray")} flex {V(m, "_Flexibilities")} depth {F(m, "_WindHierarchyDepth")}");
                    sb.AppendLine();
                }
            }
            sb.AppendLine("totals: " + string.Join(" ", counts.Select(kv => kv.Key + "=" + kv.Value)));
        }

        /// <summary>matset &lt;mapId|0&gt; &lt;renderer&gt; &lt;submesh&gt; &lt;prop&gt; &lt;x&gt; [y z w]: one material value, live (a float with one number).</summary>
        internal static void MatSet(string[] a, StringBuilder sb)
        {
            long id = long.Parse(a[1]);
            var main = Main();
            var r = id == 0 || id == main.dfkf ? main : ByMap.TryGetValue(id, out var x) ? x : null;
            var rend = r?.dfkh == null ? null : r.dfkh.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(q => q.gameObject.name == a[2]);
            if (rend == null) { sb.AppendLine("no such renderer"); return; }
            var m = rend.sharedMaterials[int.Parse(a[3])];
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (a.Length == 6) { sb.AppendLine($"{a[4]} {m.GetFloat(a[4])} -> {a[5]}"); m.SetFloat(a[4], float.Parse(a[5], inv)); }
            else
            {
                var v = new Vector4(float.Parse(a[5], inv), float.Parse(a[6], inv), a.Length > 7 ? float.Parse(a[7], inv) : 0, a.Length > 8 ? float.Parse(a[8], inv) : 0);
                sb.AppendLine($"{a[4]} {m.GetVector(a[4])} -> {v}"); m.SetVector(a[4], v);
            }
        }

        /// <summary>The smallest decor submesh (any drawn map, any merged mesh) whose rest bounds hold the world point.</summary>
        private static (long map, MeshRenderer rend, int sub, Material m, Rect box)? MaterialAt(float x, float y)
        {
            (long, MeshRenderer, int, Material, Rect)? best = null;
            var main = Main();
            var all = new List<(long id, MapRenderer r)> { (main.dfkf, main) };
            all.AddRange(ByMap.Where(kv => kv.Value != null && kv.Key != main.dfkf).Select(kv => (kv.Key, kv.Value)));
            foreach (var (id, r) in all)
            {
                if (r.dfkh == null) continue;
                foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(false))
                {
                    var mf = rend.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null || !mesh.isReadable) continue;
                    var mats = rend.sharedMaterials;
                    var verts = Managed(mesh.vertices);
                    for (int s = 0; s < mats.Length && s < mesh.subMeshCount; s++)
                    {
                        if (mats[s] == null) continue;
                        var d = mesh.GetSubMesh(s);
                        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                        for (int v = d.firstVertex; v < d.firstVertex + d.vertexCount && v < verts.Length; v++)
                        {
                            var w = mf.transform.TransformPoint(verts[v]);
                            x0 = Math.Min(x0, w.x); x1 = Math.Max(x1, w.x); y0 = Math.Min(y0, w.y); y1 = Math.Max(y1, w.y);
                        }
                        if (x < x0 || x > x1 || y < y0 || y > y1) continue;
                        var box = Rect.MinMaxRect(x0, y0, x1, y1);
                        if (best == null || box.width * box.height < best.Value.Item5.width * best.Value.Item5.height)
                            best = (id, rend, s, mats[s], box);
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// mat &lt;x&gt; &lt;y&gt;: every value of the material drawing the decor at a world point (rest position).
        /// mat &lt;x&gt; &lt;y&gt; &lt;prop&gt; &lt;v&gt; [y z w]: sets one. Indices of the current map's materials change every time an
        /// entity crosses a row, so a material is addressed by where its decor stands.
        /// </summary>
        internal static void MatAt(string[] a, StringBuilder sb)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var hit = MaterialAt(float.Parse(a[1], inv), float.Parse(a[2], inv));
            if (hit == null) { sb.AppendLine("nothing there"); return; }
            var (map, rend, sub, m, box) = hit.Value;
            sb.AppendLine($"map {map} {rend.gameObject.name}#{sub} x {box.xMin:0}..{box.xMax:0} y {box.yMin:0}..{box.yMax:0} queue {m.renderQueue} material {m.name} block {rend.HasPropertyBlock()}");
            foreach (var n in new[] { "_WSBendCenters", "_WSBendStarts", "_BendAxes" })
            {
                try
                {
                    var arr = m.GetVectorArray(n);
                    sb.AppendLine(arr == null ? $"{n} = none" : $"{n} = " + string.Join(" ", ((Vector4[])arr).Select(v => $"({v.x:0.#},{v.y:0.#})")));
                }
                catch (Exception ex) { sb.AppendLine($"{n}: {ex.Message}"); }
            }
            sb.AppendLine($"bend arrays shifted {BendShifted} kept {BendOriginal.Count}");
            if (a.Length > 4)
            {
                if (a.Length == 5) { sb.AppendLine($"{a[3]} {m.GetFloat(a[3])} -> {a[4]}"); m.SetFloat(a[3], float.Parse(a[4], inv)); }
                else
                {
                    var v = new Vector4(float.Parse(a[4], inv), float.Parse(a[5], inv), a.Length > 6 ? float.Parse(a[6], inv) : 0, a.Length > 7 ? float.Parse(a[7], inv) : 0);
                    sb.AppendLine($"{a[3]} {m.GetVector(a[3])} -> {v}"); m.SetVector(a[3], v);
                }
                return;
            }
            if (a.Length == 4 && a[3].StartsWith("kw"))
            {
                // mat x y kw+NAME / kw-NAME: a shader keyword on or off
                string k = a[3].Substring(3);
                if (a[3][2] == '+') m.EnableKeyword(k); else m.DisableKeyword(k);
            }
            MaterialProps(m, sb);
        }

        /// <summary>matidx &lt;renderer name&gt; &lt;index&gt; [mapId]: every set property of one material of the current map, or of a drawn neighbour.</summary>
        internal static void MatIndex(string[] a, StringBuilder sb)
        {
            var main = Main();
            long id = a.Length > 3 ? long.Parse(a[3]) : 0;
            var r = id == 0 || id == main.dfkf ? main : ByMap.TryGetValue(id, out var x) ? x : null;
            if (r?.dfkh == null) { sb.AppendLine("no such map"); return; }
            foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (rend.gameObject.name != a[1]) continue;
                var mats = rend.sharedMaterials;
                int i = int.Parse(a[2]);
                if (i < mats.Length && mats[i] != null)
                {
                    sb.AppendLine($"{a[1]}#{i} of {r.dfkf} queue {mats[i].renderQueue} shader {mats[i].shader.name} block {rend.HasPropertyBlock()} passes {mats[i].passCount}");
                    MaterialProps(mats[i], sb);
                }
            }
        }

        /// <summary>texavg &lt;renderer name&gt;: the mean colour of each material's main texture of the current map.</summary>
        internal static void TextureMeans(string[] a, StringBuilder sb)
        {
            var rt = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            var was = RenderTexture.active;
            try
            {
                foreach (var rend in Main().dfkh.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (rend.gameObject.name != a[1]) continue;
                    var mats = rend.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var tex = mats[i] != null ? mats[i].mainTexture : null;
                        if (tex == null) continue;
                        Graphics.Blit(tex, rt);
                        RenderTexture.active = rt;
                        read.ReadPixels(new Rect(0, 0, 8, 8), 0, 0);
                        float r = 0, g = 0, b = 0, al = 0;
                        foreach (var c in Managed(read.GetPixels())) { r += c.r; g += c.g; b += c.b; al += c.a; }
                        sb.AppendLine($"#{i} {tex.name} {tex.width}x{tex.height} id {tex.GetInstanceID()} mean ({r / 64 * 255:0},{g / 64 * 255:0},{b / 64 * 255:0},{al / 64 * 255:0})");
                    }
                }
            }
            finally { RenderTexture.active = was; RenderTexture.ReleaseTemporary(rt); UnityEngine.Object.Destroy(read); }
        }

        private static void MaterialProps(Material m, StringBuilder sb)
        {
            try { sb.AppendLine("keywords: " + string.Join(" ", (string[])m.shaderKeywords)); } catch (Exception ex) { sb.AppendLine("keywords: " + ex.Message); }
            var sh = m.shader;
            for (int i = 0; i < sh.GetPropertyCount(); i++)
            {
                string n = sh.GetPropertyName(i);
                var t = sh.GetPropertyType(i);
                if (t == UnityEngine.Rendering.ShaderPropertyType.Texture)
                {
                    var tex = m.GetTexture(n);
                    if (tex != null) sb.Append($"{n}=<{tex.name} {tex.width}x{tex.height} #{tex.GetInstanceID()}> ");
                }
                else if (t == UnityEngine.Rendering.ShaderPropertyType.Vector || t == UnityEngine.Rendering.ShaderPropertyType.Color)
                {
                    var v = m.GetVector(n);
                    if (v != Vector4.zero) sb.Append($"{n}=({v.x:0.###},{v.y:0.###},{v.z:0.###},{v.w:0.###}) ");
                }
                else
                {
                    float f = m.GetFloat(n);
                    if (f != 0) sb.Append($"{n}={f:0.####} ");
                }
            }
            sb.AppendLine();
        }

        private static readonly string[] WindFloats = { "_GlobalWindPower", "_MainWindAmplitudeMultiplier", "_MainWindAmplitudeCurvePower",
            "_MainWindFrequencyCurvePower", "_GlobalWindSwingAmplitudeMultiplier" };
        private static readonly string[] WindVectors = { "_GlobalWindNoiseTilingDirection", "_GlobalWindSwingNoiseTilingDirection" };
        private static readonly string[] WindTextures = { "_WindNoiseTex", "_WindModelTex", "_WindSwingNoiseTex" };

        /// <summary>wind: the shader's global wind values and textures.</summary>
        internal static void WindProbe(string[] a, StringBuilder sb)
        {
            // wind wrap <0|1>: the wind textures repeat (1) or clamp (0)
            if (a.Length > 2 && a[1] == "wrap")
                foreach (var n in WindTextures)
                {
                    var t = Shader.GetGlobalTexture(n);
                    if (t != null) t.wrapMode = a[2] == "1" ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                }
            foreach (var n in WindFloats) sb.AppendLine($"{n} = {Shader.GetGlobalFloat(n)}");
            foreach (var n in WindVectors)
            {
                var v = Shader.GetGlobalVector(n);
                sb.AppendLine($"{n} = ({v.x:0.######}, {v.y:0.######}, {v.z:0.######}, {v.w:0.######})");
            }
            foreach (var n in WindTextures)
            {
                var t = Shader.GetGlobalTexture(n);
                sb.AppendLine(t == null ? $"{n} = null" : $"{n} = '{t.name}' {t.width}x{t.height} wrap {t.wrapMode} filter {t.filterMode} {t.GetIl2CppType().Name}");
            }
            sb.AppendLine($"_ISWINDENABLED {Shader.IsKeywordEnabled("_ISWINDENABLED")}");
        }

        /// <summary>
        /// block &lt;mapId|0&gt; clear | &lt;name&gt; &lt;x&gt; [y z w]: a value on the property block of a map's decor renderers; it
        /// wins over the shader's global of the same name for that map only.
        /// </summary>
        internal static void BlockSet(string[] a, StringBuilder sb)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            long id = long.Parse(a[1]);
            var main = Main();
            var r = id == 0 || id == main.dfkf ? main : ByMap.TryGetValue(id, out var x) ? x : null;
            if (r?.dfkh == null) { sb.AppendLine("no such map"); return; }
            int n = 0;
            foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!IsDecor(rend.gameObject.name)) continue;
                n++;
                if (a[2] == "clear") { rend.SetPropertyBlock(null); continue; }
                var b = new MaterialPropertyBlock();
                rend.GetPropertyBlock(b);
                if (a.Length == 4) b.SetFloat(a[2], float.Parse(a[3], inv));
                else b.SetVector(a[2], new Vector4(float.Parse(a[3], inv), float.Parse(a[4], inv), a.Length > 5 ? float.Parse(a[5], inv) : 0, a.Length > 6 ? float.Parse(a[6], inv) : 0));
                rend.SetPropertyBlock(b);
            }
            sb.AppendLine($"{n} renderers");
        }

        private static float F(Material m, string p) => m.HasProperty(p) ? m.GetFloat(p) : 0f;
        private static string V(Material m, string p)
        {
            if (!m.HasProperty(p)) return "-";
            var v = m.GetVector(p);
            return $"({v.x:0.##},{v.y:0.##},{v.z:0.##},{v.w:0.##})";
        }

        /// <summary>mats: how many materials each drawn map has, and how many it shares with the current map.</summary>
        internal static void MatsProbe(StringBuilder sb)
        {
            var main = Main();
            HashSet<IntPtr> Of(MapRenderer r) => new HashSet<IntPtr>(r.dfkh.GetComponentsInChildren<MeshRenderer>(true)
                .SelectMany(x => x.sharedMaterials).Where(m => m != null).Select(m => m.Pointer));
            var mine = Of(main);
            sb.AppendLine($"current {main.dfkf}: {mine.Count} materials");
            foreach (var (mapId, r) in ByMap)
                if (r != null && r.dfkh != null)
                {
                    var theirs = Of(r);
                    sb.AppendLine($"{mapId}: {theirs.Count} materials, shared with current {theirs.Count(mine.Contains)}");
                }
        }
    }
}
