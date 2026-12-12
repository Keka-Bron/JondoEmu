using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppCore.Rendering;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// A map's animated things that can be used (a well, a zaap, a field's wheat) are built unseen and shown when the
    /// server says in what state each one stands, and it says so for the current map only. On the maps round it
    /// they were missing, and came into sight the moment the player stepped onto their map. A neighbour's are shown
    /// as they stand in the map's own data, save the ones the game itself kept unseen when that map was last the
    /// current one.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _showStated = true;
        private const string AnimatedPrefix = "entity_animated_element_";
        private const int ElementTries = 12;
        private static readonly HashSet<string> ElementsLeftOff = new HashSet<string>();
        private static readonly Dictionary<IntPtr, int> ElementsAsked = new Dictionary<IntPtr, int>();
        private static int _elementTurn, _elementFastTurn;
        // A neighbour placed a moment ago is looked at every other frame for a while: in its turn among a dozen
        // maps, its well or its wheat came into sight up to a second after its ground.
        private static readonly Dictionary<long, (IntPtr root, int since, bool done)> ElementsFresh = new Dictionary<long, (IntPtr, int, bool)>();
        private static readonly List<long> ElementsFirst = new List<long>();
        public static int ElementsShown, ElementsKeptOff, ElementsFast;

        // The usable things of the map just left, as the player left them. The game's own (a field's wheat cut to
        // stubble, an open door) pass to the map's copy when the player walks off (AdoptObjects); the game then
        // turns them off, and the copy's own of the same name showed in their place as the map's data has them:
        // the wheat cut a moment ago stood grown again behind the player. The game's own are kept in sight and
        // the copy's own of the same name stay unseen while those last.
        internal static bool _keepStates = true;
        private sealed class LeftElement
        {
            public Transform T, Home; public MeshRenderer Rend; public string Name; public long Map; public int Since;
            public bool Back; public List<MeshRenderer> Others; public List<IntPtr> Same;
        }
        private static readonly List<LeftElement> ElementsLeft = new List<LeftElement>();
        private static readonly HashSet<IntPtr> ElementsStoodFor = new HashSet<IntPtr>();
        public static int ElementsKeptAsLeft, ElementsLeftLost, ElementsLeftBack;

        /// <summary>The element's own id when the name is that of a thing that can be used (the plain decor's are negative).</summary>
        private static bool IsStatedName(string name)
        {
            if (name == null || !name.StartsWith(AnimatedPrefix)) return false;
            int cut = name.LastIndexOf('_');
            return cut > AnimatedPrefix.Length && cut + 1 < name.Length && name[cut + 1] != '-';
        }

        /// <summary>Every few frames, one neighbour: its usable animated things that have a picture are shown.</summary>
        internal static void ElementTick()
        {
            if (!_showStated || _mode == 0 || ByMap.Count == 0 || _frame % 2 != 0) return;
            try
            {
                var maps = ByMap.Where(kv => Alive(kv.Value) && Placed.Contains(kv.Value.Pointer) && kv.Key != _centerId && kv.Key != _handoffId)
                    .Select(kv => kv.Key).OrderBy(id => id).ToList();
                if (maps.Count == 0) return;
                if (ElementsFresh.Count > 256) foreach (var k in ElementsFresh.Keys.Where(k => !ByMap.ContainsKey(k)).ToList()) ElementsFresh.Remove(k);
                ElementsFirst.Clear();
                foreach (long id in maps)
                {
                    IntPtr root = ByMap[id].Pointer;
                    if (!ElementsFresh.TryGetValue(id, out var f) || f.root != root) ElementsFresh[id] = f = (root, _frame, false);
                    if (!f.done) ElementsFirst.Add(id);
                }
                bool fast = ElementsFirst.Count > 0;
                if (!fast && _frame % 4 != 0) return;
                long mapId = fast ? ElementsFirst[_elementFastTurn++ % ElementsFirst.Count] : maps[_elementTurn++ % maps.Count];
                var r = ByMap[mapId];
                int pending = 0;
                if (fast) ElementsFast++;
                if (ElementsAsked.Count > 8192) ElementsAsked.Clear();
                void Roots(Transform root)
                {
                    if (!Alive(root)) return;
                    foreach (var c in ChildrenOf(root))
                    {
                        string cn;
                        try { cn = NameCached(c); } catch { continue; }
                        if (cn != "AnimatedObjectRoot") continue;
                        foreach (var o in ChildrenOf(c))
                        {
                            if (ElementsAsked.TryGetValue(o.Pointer, out int tries) && tries >= ElementTries) continue;
                            string name;
                            try { name = NameCached(o); } catch { continue; }
                            if (!IsStatedName(name)) { ElementsAsked[o.Pointer] = ElementTries; continue; }
                            if (ElementsStoodFor.Contains(o.Pointer)) { ElementsAsked[o.Pointer] = ElementTries; continue; }
                            if (ElementsLeftOff.Contains(name)) { ElementsAsked[o.Pointer] = ElementTries; ElementsKeptOff++; continue; }
                            var rend = o.GetComponent<MeshRenderer>();
                            // The looks every other frame do not use up its tries.
                            int next = fast ? tries : tries + 1;
                            if (rend == null) { ElementsAsked[o.Pointer] = next; pending++; continue; }
                            if (EnabledOf(rend)) { ElementsAsked[o.Pointer] = ElementTries; continue; }
                            // Its picture is built a while after the map is drawn: asked again until it is there.
                            var mf = o.GetComponent<MeshFilter>();
                            var mesh = mf != null ? mf.sharedMesh : null;
                            if (mesh == null || mesh.vertexCount == 0 || rend.sharedMaterial == null) { ElementsAsked[o.Pointer] = next; pending++; continue; }
                            StateAsTold(mapId, o, name);
                            rend.enabled = true;
                            ElementsAsked[o.Pointer] = ElementTries;
                            ElementsShown++;
                        }
                    }
                }
                var (ra, rb) = MapRoots(r);
                Roots(ra);
                if (rb != null && (ra == null || rb.Pointer != ra.Pointer)) Roots(rb);
                if (OtherRoots.TryGetValue(mapId, out var list))
                    foreach (var t in list) if (t != null && (ra == null || t.Pointer != ra.Pointer) && (rb == null || t.Pointer != rb.Pointer)) Roots(t);
                if (fast)
                {
                    // Its things are made a few frames after it is placed: nothing left to wait for counts only then.
                    var f = ElementsFresh[mapId];
                    int age = _frame - f.since;
                    if ((pending == 0 && age > 40) || age > 150) ElementsFresh[mapId] = (f.root, f.since, true);
                }
            }
            catch (Exception ex) { if (_frame % 300 == 0) MelonLoader.MelonLogger.Warning("[OpenWorld] elements: " + ex.Message); }
        }

        /// <summary>The current map's own things as the player leaves it: which ones the game kept unseen, and the ones in sight.</summary>
        private static void NoteElementsLeft(long map, List<Transform> adopted)
        {
            if (!_showStated) return;
            // The ones taken over when the map was left before give way to these.
            for (int i = ElementsLeft.Count - 1; i >= 0; i--)
            {
                var e = ElementsLeft[i];
                if (e.Map != map) continue;
                try { if (Alive(e.Rend)) { e.Rend.enabled = false; ElementsStoodFor.Add(e.T.Pointer); } } catch { }
                ElementsLeft.RemoveAt(i);
            }
            Dictionary<string, List<Transform>> byName = null;
            foreach (var t in adopted)
            {
                if (t == null) continue;
                string name = t.name;
                if (!IsStatedName(name)) continue;
                var rend = t.GetComponent<MeshRenderer>();
                if (rend == null) continue;
                if (!rend.enabled) { ElementsLeftOff.Add(name); continue; }
                ElementsLeftOff.Remove(name);
                if (!_keepStates) continue;
                try
                {
                    byName ??= ElementsByName(map);
                    var e = new LeftElement { T = t, Home = t.parent, Rend = rend, Name = name, Map = map, Since = _frame, Others = new List<MeshRenderer>(), Same = new List<IntPtr>() };
                    // The copy's own of the same name: unseen from now on, the game's own shows in its place.
                    if (byName.TryGetValue(name, out var same))
                        foreach (var o in same)
                        {
                            if (o.Pointer == t.Pointer) continue;
                            var or = o.GetComponent<MeshRenderer>();
                            if (or == null) continue;
                            ElementsStoodFor.Add(o.Pointer);
                            e.Same.Add(o.Pointer);
                            if (or.enabled) { or.enabled = false; e.Others.Add(or); }
                        }
                    ElementsLeft.Add(e);
                    ElementsKeptAsLeft++;
                }
                catch { }
            }
            if (ElementsLeftOff.Count > 20000) ElementsLeftOff.Clear();
            if (ElementsStoodFor.Count > 20000) ElementsStoodFor.Clear();
        }

        // The doors, workshops and other sprites of the map just left (InteractiveRoot). The game empties and
        // destroys its own as it lets the map go (sometimes before its load of the next map starts), and the
        // map's copy may have none of its own (a map reached by a teleport, left and walked into again): the door
        // of a house was gone the moment the player stepped off its map, and the neighbour's margin copy of it
        // stays unseen because the map is drawn. At the map change request a copy of each is taken as it stands,
        // under the same name; it shows from the moment the game's own goes, and passes to the map's copy with
        // the rest (AdoptObjects) unless that copy has its own.
        private sealed class LeftThing
        {
            public GameObject Go; public Transform Home; public string Name; public List<MeshRenderer> Src;
            public List<UnityEngine.Object> Owned; public long Map; public int Since; public bool Shown, Alone;
        }
        private static readonly List<LeftThing> ThingsLeft = new List<LeftThing>();
        private static GameObject _leftRoot;
        public static int ThingsLeftMade, ThingsLeftShown, ThingsLeftDropped, ThingsLeftOwn;
        public static string ThingsLeftNote = "-";

        private static void DropLeftThing(LeftThing e)
        {
            try { if (Alive(e.Go)) { e.Go.SetActive(false); UnityEngine.Object.Destroy(e.Go); } } catch { }
            foreach (var o in e.Owned) try { if (Alive(o)) UnityEngine.Object.Destroy(o); } catch { }
            e.Owned.Clear();
        }

        /// <summary>Copies of the map's sprites wait for its copy to take them.</summary>
        private static bool ThingsLeftWaiting(long map)
        {
            foreach (var e in ThingsLeft) if (e.Map == map && e.Home == null && !e.Alone) return true;
            return false;
        }

        /// <summary>
        /// At the map change request: a copy of each sprite of the map the player stands on, kept unseen. A change
        /// the player did not ask for (a teleport to the map next door) has no request: the copies are taken as the
        /// map's copy takes the game's things, leaving that copy's own roots out (notThese).
        /// </summary>
        private static void ThingsLeftSnapshot(long map, List<Transform> notThese = null)
        {
            if (!_keepStates || !_showStated || _mode == 0 || map == 0) return;
            long t0 = Clock();
            // The ones of an earlier leaving of this map give way, and so do the ones of a change that never came.
            for (int i = ThingsLeft.Count - 1; i >= 0; i--)
                if (ThingsLeft[i].Map == map || (ThingsLeft[i].Home == null && !ThingsLeft[i].Alone)) { DropLeftThing(ThingsLeft[i]); ThingsLeft.RemoveAt(i); }
            int seen = 0, made = 0, margin = 0, off = 0, blank = 0; string error = null;
            try
            {
                if (!Alive(_leftRoot)) _leftRoot = new GameObject("OpenWorld sprites left");
                var holder = _leftRoot.transform;
                Box own = OwnRect(default(Vector3));        // the current map stands at the origin
                string rootName = "map_" + map;
                foreach (var root in SceneRoots())
                {
                    if (root.name != rootName) continue;
                    if (notThese != null && notThese.Exists(x => x != null && x.Pointer == root.Pointer)) continue;
                    for (int i = 0; i < root.childCount; i++)
                    {
                        var c = root.GetChild(i);
                        if (c.name != "InteractiveRoot") continue;
                        for (int k = 0; k < c.childCount; k++)
                        {
                            var t = c.GetChild(k);
                            seen++;
                            if (!t.gameObject.activeInHierarchy) { off++; continue; }
                            // One standing on a neighbour's ground is that neighbour's to draw (CullObjects), when it is drawn.
                            var anchor = new Vector2(t.position.x, t.position.y);
                            if (!own.Contains(anchor) && ByMap.Any(kv => kv.Key != map && kv.Value != null && Placed.Contains(kv.Value.Pointer)
                                    && Wanted.TryGetValue(kv.Key, out var o) && OwnRect(o).Contains(anchor))) { margin++; continue; }
                            string name = t.name;
                            var go = new GameObject(name) { layer = t.gameObject.layer };
                            go.SetActive(false);
                            var gt = go.transform;
                            gt.SetParent(holder, false);
                            gt.position = t.position; gt.rotation = t.rotation; gt.localScale = t.lossyScale;
                            var e = new LeftThing { Go = go, Name = name, Src = new List<MeshRenderer>(), Owned = new List<UnityEngine.Object>(), Map = map, Since = _frame };
                            foreach (var mr in t.GetComponentsInChildren<MeshRenderer>(false))
                            {
                                if (mr == null || !mr.enabled) continue;
                                var mf = mr.GetComponent<MeshFilter>();
                                var src = mr.sharedMaterial;
                                if (mf == null || mf.sharedMesh == null || src == null || mf.sharedMesh.vertexCount == 0) continue;
                                GameObject part = go;
                                var st = mr.transform;
                                if (st.Pointer != t.Pointer)
                                {
                                    part = new GameObject(mr.gameObject.name) { layer = mr.gameObject.layer };
                                    var pt = part.transform;
                                    pt.SetParent(gt, false);
                                    pt.position = st.position; pt.rotation = st.rotation;
                                    var ls = st.lossyScale; var gs = gt.lossyScale;
                                    pt.localScale = new Vector3(gs.x != 0 ? ls.x / gs.x : ls.x, gs.y != 0 ? ls.y / gs.y : ls.y, gs.z != 0 ? ls.z / gs.z : ls.z);
                                }
                                var mesh = UnityEngine.Object.Instantiate(mf.sharedMesh);
                                var mat = new Material(src);
                                mat.renderQueue = src.renderQueue;
                                e.Owned.Add(mesh); e.Owned.Add(mat);
                                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                                var rend = part.AddComponent<MeshRenderer>();
                                rend.sharedMaterial = mat;
                                rend.sortingLayerID = mr.sortingLayerID;
                                rend.sortingOrder = mr.sortingOrder;
                                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                                rend.receiveShadows = false;
                                if (mr.HasPropertyBlock())
                                {
                                    var block = new MaterialPropertyBlock();
                                    mr.GetPropertyBlock(block);
                                    rend.SetPropertyBlock(block);
                                }
                                e.Src.Add(mr);
                            }
                            if (e.Src.Count == 0) { DropLeftThing(e); blank++; continue; }
                            ThingsLeft.Add(e);
                            ThingsLeftMade++; made++;
                        }
                    }
                }
            }
            catch (Exception ex) { error = ex.Message; }
            ThingsLeftNote = $"t{_frame} map {map}: {seen} sprites, {margin} on a neighbour's ground, {off} unseen, {blank} with no picture, {made} copied{(error != null ? ", failed: " + error : "")}";
            if (_trace) TraceMain("sprites of the map left, " + ThingsLeftNote);
            Spend("things.left", t0);
        }

        /// <summary>The map's copy takes the place of the map being left: the copies pass to it, save where it has its own.</summary>
        private static void KeepInteractivesLeft(long map, List<Transform> adopted, Transform home)
        {
            if (ThingsLeft.Count == 0 || home == null) return;
            try
            {
                // Only the names of the copies waiting for this map are looked for among the copy's own: asking
                // every sprite of it for its renderer, mesh and material took some 4 ms of the step's frame.
                long tk = Clock();
                var wanted = new HashSet<string>();
                foreach (var e in ThingsLeft) if (e.Map == map && e.Home == null) wanted.Add(e.Name);
                var taken = new HashSet<IntPtr>();
                foreach (var t in adopted) if (t != null) taken.Add(t.Pointer);
                // The copy's own sprites (it stood as a neighbour before the game took the map over), by name.
                var own = new HashSet<string>();
                var roots = new List<Transform>();
                void Add(Transform t) { if (Alive(t) && !roots.Exists(x => x.Pointer == t.Pointer)) roots.Add(t); }
                if (ByMap.TryGetValue(map, out var r) && Alive(r)) { var g = r.dfkh; if (g != null) Add(g.transform); g = r.dfkn; if (g != null) Add(g.transform); }
                if (OtherRoots.TryGetValue(map, out var others)) foreach (var o in others) Add(o);
                foreach (var root in roots)
                    for (int i = 0; i < root.childCount; i++)
                    {
                        var c = root.GetChild(i);
                        if (c.name != "InteractiveRoot") continue;
                        for (int k = 0; k < c.childCount; k++)
                        {
                            var o = c.GetChild(k);
                            if (taken.Contains(o.Pointer)) continue;
                            string childName = o.name;
                            if (!wanted.Contains(childName) || !o.gameObject.activeSelf) continue;
                            // Only one that can be drawn counts (the copy of a stall's crates was there, unseen).
                            var orend = o.GetComponent<MeshRenderer>();
                            var omf = o.GetComponent<MeshFilter>();
                            if (orend != null && orend.enabled && orend.sharedMaterial != null && omf != null && omf.sharedMesh != null) own.Add(childName);
                        }
                    }
                // The game's own sprites, now among the copy's. The game destroys most of them at its reset; one it
                // keeps is no longer placed in any drawing sequence (the door of a shop drew behind its wall), so
                // the game's own goes out of sight here and the mod's copy, or the map copy's own, shows.
                Spend("ki.scan", tk); tk = Clock();
                var originals = new Dictionary<string, Transform>();
                foreach (var t in adopted)
                    if (t != null && t.parent != null && t.parent.name == "InteractiveRoot") originals[t.name] = t;
                Spend("ki.originals", tk); tk = Clock();
                int passed = 0, had = 0, lost = 0, waiting = 0, hidden = 0;
                for (int i = ThingsLeft.Count - 1; i >= 0; i--)
                {
                    var e = ThingsLeft[i];
                    if (e.Map != map || e.Home != null) continue;
                    waiting++;
                    originals.TryGetValue(e.Name, out var orig);
                    bool has = own.Contains(e.Name);
                    if (!Alive(e.Go) || has)
                    {
                        if (has) had++; else lost++;
                        DropLeftThing(e); ThingsLeft.RemoveAt(i); ThingsLeftOwn++;
                        if (has && orig != null) { orig.gameObject.SetActive(false); hidden++; }
                        continue;
                    }
                    e.Go.transform.SetParent(home, true);
                    e.Home = home;
                    e.Go.SetActive(true);
                    passed++;
                    if (!e.Shown) { e.Shown = true; ThingsLeftShown++; }
                    if (orig != null) { orig.gameObject.SetActive(false); hidden++; }
                }
                // One of the game's own with no copy to stand for it stays as it is, and is watched: the game
                // takes its picture away a while later and leaves the object (a white door on the map next door).
                Spend("ki.pass", tk); tk = Clock();
                foreach (var (oname, orig) in originals)
                {
                    try
                    {
                        if (!orig.gameObject.activeSelf) continue;
                        if (Emptied(orig)) { orig.gameObject.SetActive(false); OriginalsEmptied++; }
                        else OriginalsKept.Add((orig, _frame));
                    }
                    catch { }
                }
                Spend("ki.emptied", tk);
                if (_trace) TraceMain($"sprites of the map left pass to the copy of {map}: {waiting} waiting, {passed} passed, {had} the copy had, {lost} lost, "
                    + $"{originals.Count} of the game's among {adopted.Count} things taken, {hidden} of those out of sight, {roots.Count} roots of the copy, home {PathOf(home)}");
            }
            catch (Exception ex) { ThingsLeftNote += ", passing failed: " + ex.Message; }
        }

        private static readonly List<(Transform t, int since)> OriginalsKept = new List<(Transform, int)>();
        public static int OriginalsEmptied;

        /// <summary>A sprite whose renderer is on with nothing to draw on it: it would show as a white shape.</summary>
        private static bool Emptied(Transform t)
        {
            var rend = t.GetComponent<MeshRenderer>();
            if (rend == null || !rend.enabled) return false;
            var m = rend.sharedMaterial;
            return m == null || m.mainTexture == null;
        }

        private static void OriginalsKeptTick()
        {
            if (OriginalsKept.Count == 0 || _frame % 4 != 0) return;
            for (int i = OriginalsKept.Count - 1; i >= 0; i--)
            {
                var (t, since) = OriginalsKept[i];
                bool done = false;
                try
                {
                    if (!Alive(t) || !t.gameObject.activeSelf || _frame - since > 3000) done = true;
                    else if (Emptied(t)) { t.gameObject.SetActive(false); OriginalsEmptied++; done = true; }
                }
                catch { done = true; }
                if (done) OriginalsKept.RemoveAt(i);
            }
        }

        /// <summary>
        /// The world moves under the player (the recentre). The copies no map copy took are those of a map left with
        /// no copy of its own (the first map change after a teleport: its picture, the ghost, draws it until its
        /// copy is loaded): they move with the world, in sight, until that copy shows its own sprites.
        /// </summary>
        private static void ThingsLeftShift(Vector3 shift)
        {
            foreach (var e in ThingsLeft)
            {
                if (e.Home != null) continue;
                try
                {
                    if (!Alive(e.Go)) continue;
                    e.Go.transform.position -= shift;
                    e.Alone = true;
                    e.Go.SetActive(true);
                    if (!e.Shown) { e.Shown = true; ThingsLeftShown++; }
                }
                catch { }
            }
        }

        /// <summary>The map's copy shows a sprite of that name of its own.</summary>
        private static bool CopyShows(long map, string name)
        {
            if (!ByMap.TryGetValue(map, out var r) || !Alive(r) || !Placed.Contains(r.Pointer)) return false;
            var roots = new List<Transform>();
            var g = r.dfkh; if (g != null) roots.Add(g.transform);
            g = r.dfkn; if (g != null && roots.TrueForAll(x => x.Pointer != g.transform.Pointer)) roots.Add(g.transform);
            if (OtherRoots.TryGetValue(map, out var others)) foreach (var o in others) if (Alive(o) && roots.TrueForAll(x => x.Pointer != o.Pointer)) roots.Add(o);
            foreach (var root in roots)
                for (int i = 0; i < root.childCount; i++)
                {
                    var c = root.GetChild(i);
                    if (c.name != "InteractiveRoot" || !c.gameObject.activeInHierarchy) continue;
                    for (int k = 0; k < c.childCount; k++)
                    {
                        var o = c.GetChild(k);
                        if (o.name != name || !o.gameObject.activeSelf) continue;
                        var rend = o.GetComponent<MeshRenderer>();
                        var mf = o.GetComponent<MeshFilter>();
                        if (rend != null && rend.enabled && rend.sharedMaterial != null && mf != null && mf.sharedMesh != null) return true;
                    }
                }
            return false;
        }

        private static bool SourcesGone(LeftThing e)
        {
            foreach (var mr in e.Src)
            {
                try
                {
                    if (!Alive(mr) || !mr.enabled || !mr.gameObject.activeInHierarchy || mr.sharedMaterial == null) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null) return false;
                }
                catch { }
            }
            return true;
        }

        /// <summary>After the game's update: a copy shows from the moment the game's own thing goes.</summary>
        private static void ThingsLeftTick()
        {
            OriginalsKeptTick();
            if (ThingsLeft.Count == 0) return;
            if (_trace)
                foreach (var e in ThingsLeft)
                {
                    int age = _frame - e.Since;
                    if (age != 4 && age != 8 && age != 14 && age != 40) continue;
                    try
                    {
                        if (!Alive(e.Go)) { TraceMain($"sprite left {e.Name} of {e.Map}, {age} frames on: gone"); continue; }
                        var rend = e.Go.GetComponentInChildren<MeshRenderer>(true);
                        var at = e.Go.transform.position;
                        TraceMain($"sprite left {e.Name} of {e.Map}, {age} frames on: {(e.Go.activeInHierarchy ? "in sight" : e.Go.activeSelf ? "under something unseen" : "unseen")} at {at.x:0},{at.y:0},{at.z:0.##} "
                            + $"queue {(rend != null && rend.sharedMaterial != null ? rend.sharedMaterial.renderQueue : -1)} order {(rend != null ? rend.sortingOrder : -1)} renderer {(rend != null && rend.enabled ? "on" : "off")} under {PathOf(e.Go.transform.parent)}");
                    }
                    catch (Exception ex) { TraceMain("sprite left " + e.Name + ": " + ex.Message); }
                }
            for (int i = ThingsLeft.Count - 1; i >= 0; i--)
            {
                var e = ThingsLeft[i];
                if (e.Shown && e.Home != null && (_frame + i) % 120 != 0) continue;
                if (e.Alone)
                {
                    // Beside the picture of its map: until the map's copy shows its own, or the map is no longer drawn.
                    if ((_frame + i) % 8 != 0) continue;
                    int age = _frame - e.Since;
                    bool over = !Alive(e.Go) || age > 3000 || (age > 400 && !Wanted.ContainsKey(e.Map));
                    try { if (!over) over = CopyShows(e.Map, e.Name); } catch { over = true; }
                    if (over) { DropLeftThing(e); ThingsLeft.RemoveAt(i); }
                    continue;
                }
                // Its map's copy went, or no copy took it and the change never came.
                if (!Alive(e.Go) || (e.Home == null && _frame - e.Since > 600))
                { DropLeftThing(e); ThingsLeft.RemoveAt(i); continue; }
                if (e.Shown) continue;
                if (SourcesGone(e)) { e.Go.SetActive(true); e.Shown = true; ThingsLeftShown++; }
                else if (_frame - e.Since > 600) { DropLeftThing(e); ThingsLeft.RemoveAt(i); ThingsLeftDropped++; }     // the game kept its own
            }
        }

        // The current map's own doors and workshops stand in the game's drawing sequence: the game gives each one a
        // queue among the pieces of its row. After a map was left for the first time since a teleport and walked
        // into again, two times in three the game left them at the ground's queue (3002), and they drew behind
        // every piece of scenery that should stand behind them (a bush over a shop's sign). One the game leaves
        // unplaced gets its place on the game's own scale from here, by the row of cells it stands on.
        internal static bool _placeMainThings = true;
        private static readonly Dictionary<IntPtr, (Material m, int row)> MainThingsPlacedBy = new Dictionary<IntPtr, (Material, int)>();
        private static long _mainThingsMap;
        private static int _mainThingsLook, _mainThingsSince;
        public static int MainThingsPlaced;

        private static void MainThingsTick()
        {
            if (!_placeMainThings || _mode == 0 || _centerId == 0 || _handoffId != 0) return;
            if (_mainThingsMap != _centerId) { MainThingsPlacedBy.Clear(); _mainThingsMap = _centerId; _mainThingsLook = _frame + 10; _mainThingsSince = _frame; }
            bool look = _frame >= _mainThingsLook;
            if (!look && (MainThingsPlacedBy.Count == 0 || _frame % 4 != 0)) return;
            long t0 = Clock();
            try
            {
                var main = Main();
                if (main == null || main.dfkf != _centerId) return;
                if (look)
                {
                    // Looked for often while the map is new (its things come over a second or so), seldom afterwards.
                    _mainThingsLook = _frame + (_frame - _mainThingsSince < 400 ? 30 : 300);
                    CellTable cells = null;
                    Box ownGround = OwnRect(default(Vector3));
                    string rootName = "map_" + _centerId;
                    foreach (var root in SceneRoots())
                    {
                        if (root.name != rootName) continue;
                        for (int i = 0; i < root.childCount; i++)
                        {
                            var c = root.GetChild(i);
                            if (c.name != "InteractiveRoot") continue;
                            for (int k = 0; k < c.childCount; k++)
                            {
                                var t = c.GetChild(k);
                                if (MainThingsPlacedBy.ContainsKey(t.Pointer) || !t.gameObject.activeInHierarchy) continue;
                                var rend = t.GetComponent<MeshRenderer>();
                                if (rend == null || !rend.enabled) continue;
                                var m = rend.sharedMaterial;
                                if (m == null || m.renderQueue >= FirstQueue) continue;     // the game placed it
                                // One of the map's margin stands on a neighbour's ground and the game never places
                                // it: it shares its material with that neighbour's own, which the neighbour's order
                                // places (given a place here, the crates of a stall drew behind their house).
                                var at = t.position;
                                if (!ownGround.Contains(new Vector2(at.x, at.y))) continue;
                                if (cells == null) try { cells = CellsOf(_centerId, main); } catch { }
                                int row = cells != null && StaticKey(cells, t, t.name, at.x, at.y, out int key) ? key / RowSpan : CellOnGrid(at.x, at.y) / 14;
                                MainThingsPlacedBy[t.Pointer] = (m, row);
                                MainThingsPlaced++;
                                if (_trace) TraceMain($"thing {t.name} of the current map left unplaced by the game: row {row}");
                            }
                        }
                    }
                }
                if (MainThingsPlacedBy.Count == 0) return;
                var scale = MainScale();
                if (scale.Count == 0) return;
                foreach (var (_, (m, row)) in MainThingsPlacedBy)
                    try { m.renderQueue = OnScale(scale, row); } catch { }
            }
            catch { }
            Spend("late.things.main", t0);
        }

        /// <summary>The usable animated things under a map's roots, by name.</summary>
        private static Dictionary<string, List<Transform>> ElementsByName(long map)
        {
            var found = new Dictionary<string, List<Transform>>();
            var roots = new List<Transform>();
            void Add(Transform t) { if (Alive(t) && !roots.Exists(x => x.Pointer == t.Pointer)) roots.Add(t); }
            MapRenderer r = ByMap.TryGetValue(map, out var copy) ? copy : _shadowId == map ? _shadow : null;
            if (r != null && Alive(r)) { var g = r.dfkh; if (g != null) Add(g.transform); g = r.dfkn; if (g != null) Add(g.transform); }
            if (OtherRoots.TryGetValue(map, out var others)) foreach (var o in others) Add(o);
            foreach (var root in roots)
                for (int i = 0; i < root.childCount; i++)
                {
                    var c = root.GetChild(i);
                    if (c.name != "AnimatedObjectRoot") continue;
                    for (int k = 0; k < c.childCount; k++)
                    {
                        var o = c.GetChild(k);
                        string n = o.name;
                        if (!IsStatedName(n)) continue;
                        if (!found.TryGetValue(n, out var list)) found[n] = list = new List<Transform>();
                        list.Add(o);
                    }
                }
            return found;
        }

        /// <summary>After the game's update: the things it turned off as it left their map are put back in sight.</summary>
        private static void ElementsLeftTick()
        {
            ThingsLeftTick();
            MainThingsTick();
            if (ElementsLeft.Count == 0) return;
            long t0 = Clock();
            for (int i = ElementsLeft.Count - 1; i >= 0; i--)
            {
                var e = ElementsLeft[i];
                int age = _frame - e.Since;
                // Looked at every frame while the game lets its map go, now and then afterwards.
                if (age > 600 && (_frame + i) % 30 != 0) continue;
                bool lost = false;
                try
                {
                    if (!Alive(e.T) || !Alive(e.Rend) || !Alive(e.Home)) lost = true;
                    else
                    {
                        var parent = e.T.parent;
                        if (parent == null || parent.Pointer != e.Home.Pointer) lost = true;      // the game took it back
                        else if (!e.T.gameObject.activeSelf) lost = true;                          // the game put it away
                        else if (!EnabledOf(e.Rend))
                        {
                            var mf = e.T.GetComponent<MeshFilter>();
                            var mesh = mf != null ? mf.sharedMesh : null;
                            if (mesh == null || mesh.vertexCount == 0 || e.Rend.sharedMaterial == null) lost = true;
                            else { e.Rend.enabled = true; e.Back = true; ElementsLeftBack++; }
                        }
                    }
                }
                catch { lost = true; }
                if (!lost) continue;
                // Nothing of it left to show: the copy's own comes back, as the map's data has it.
                foreach (var ptr in e.Same) { ElementsStoodFor.Remove(ptr); ElementsAsked.Remove(ptr); }
                foreach (var o in e.Others) try { if (Alive(o)) o.enabled = true; } catch { }
                // Still among the copy's things, it stays out of sight beside them (one the game took back is the game's).
                try
                {
                    if (Alive(e.T) && Alive(e.Rend) && Alive(e.Home) && e.T.parent != null && e.T.parent.Pointer == e.Home.Pointer)
                    { e.Rend.enabled = false; ElementsStoodFor.Add(e.T.Pointer); }
                }
                catch { }
                ElementsLeft.RemoveAt(i);
                ElementsLeftLost++;
            }
            Spend("late.elements.left", t0);
        }

        /// <summary>Console "elems map [name part]": the usable things under a map's roots, and what each one draws.</summary>
        internal static void ElementsCommand(string[] a, System.Text.StringBuilder sb)
        {
            if (a.Length > 1 && (a[1] == "keep0" || a[1] == "keep1")) { _keepStates = a[1] == "keep1"; sb.AppendLine("keep as left " + _keepStates); return; }
            if (a.Length > 1 && (a[1] == "place0" || a[1] == "place1")) { _placeMainThings = a[1] == "place1"; MainThingsPlacedBy.Clear(); sb.AppendLine("place the current map's things " + _placeMainThings); return; }
            if (a.Length < 2 || !long.TryParse(a[1], out long map)) { sb.AppendLine(ElementStats()); return; }
            string part = a.Length > 2 ? a[2] : null;
            var roots = new List<(string what, Transform t)>();
            MapRenderer r = ByMap.TryGetValue(map, out var copy) ? copy : _shadowId == map ? _shadow : null;
            if (r != null && Alive(r)) { var g = r.dfkh; if (g != null) roots.Add(("copy", g.transform)); g = r.dfkn; if (g != null && (r.dfkh == null || g.Pointer != r.dfkh.Pointer)) roots.Add(("copy b", g.transform)); }
            if (OtherRoots.TryGetValue(map, out var others)) foreach (var o in others) if (Alive(o) && !roots.Exists(x => x.t.Pointer == o.Pointer)) roots.Add(("other", o));
            foreach (var t in SceneRoots()) if (t.name == "map_" + map && !roots.Exists(x => x.t.Pointer == t.Pointer)) roots.Add(("game", t));
            sb.AppendLine($"map {map}{(map == _centerId ? " (current)" : "")}{(map == _shadowId ? " (shadow held)" : "")}: {roots.Count} roots");
            int lines = 0;
            foreach (var (what, root) in roots)
                for (int i = 0; i < root.childCount; i++)
                {
                    var c = root.GetChild(i);
                    string cn = c.name;
                    if (cn != "AnimatedObjectRoot" && cn != "InteractiveRoot") continue;
                    int stated = 0, on = 0;
                    var text = new System.Text.StringBuilder();
                    for (int k = 0; k < c.childCount; k++)
                    {
                        var o = c.GetChild(k);
                        string n = o.name;
                        bool usable = cn == "InteractiveRoot" || IsStatedName(n);
                        if (!usable) continue;
                        stated++;
                        var rend = o.GetComponent<MeshRenderer>();
                        bool shown = rend != null && rend.enabled && o.gameObject.activeInHierarchy;
                        if (shown) on++;
                        if (part != null && !n.Contains(part)) continue;
                        if (lines++ > 60) continue;
                        var mf = o.GetComponent<MeshFilter>();
                        var mesh = mf != null ? mf.sharedMesh : null;
                        var mat = rend != null ? rend.sharedMaterial : null;
                        Texture tx = null; try { if (mat != null) tx = mat.mainTexture; } catch { }
                        var p = o.position;
                        text.Append($"\n    {n} {(rend == null ? "no renderer" : shown ? "ON" : rend.enabled ? "on, object off" : "off")} mesh {(mesh == null ? "none" : mesh.vertexCount + "v/" + mesh.GetInstanceID())} " +
                            $"mat {(mat == null ? "none" : mat.name)} tex {(tx == null ? "none" : tx.name)} at {p.x:0},{p.y:0} kids {o.childCount}" +
                            $"{(ElementsStoodFor.Contains(o.Pointer) ? " stood for" : "")}{(ElementsLeft.Exists(e => e.T != null && e.T.Pointer == o.Pointer) ? " kept as left" : "")}{(ElementsLeftOff.Contains(n) ? " left unseen" : "")}");
                    }
                    sb.AppendLine($"  {what} {cn}: {c.childCount} things, usable {stated}, in sight {on}{text}");
                }
            sb.AppendLine(ElementStats());
        }

        internal static string ElementStats() => $"usable animated things of the neighbours {_showStated}: shown {ElementsShown} ({ElementsFast} looks at maps just placed), kept unseen as the game left them {ElementsKeptOff} (known {ElementsLeftOff.Count}); kept as left {_keepStates}: {ElementsKeptAsLeft} taken, {ElementsLeftBack} put back in sight, {ElementsLeftLost} lost, {ElementsLeft.Count} held; sprites of the map left: {ThingsLeftMade} copied, {ThingsLeftShown} shown, {ThingsLeftDropped} not needed, {ThingsLeftOwn} the copy had, {ThingsLeft.Count} held, {OriginalsEmptied} of the game's own put away emptied ({OriginalsKept.Count} watched); last {ThingsLeftNote}; things of the current map placed by the mod {_placeMainThings}: {MainThingsPlaced} ({MainThingsPlacedBy.Count} now)";
    }
}
