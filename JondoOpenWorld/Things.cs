using System;
using System.Collections.Generic;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// The things of the map being entered (its doors, sacks and wells: interactive and animated objects). While the
    /// map is a neighbour its copy shows them; when the client loads the map as its own, the copy's go, and the
    /// client builds its own once the server has described the map: for a third of a second or more they were gone
    /// and back. At the request a copy of each is taken as it stands (as for the actors, Stands.cs); the copies show
    /// from the client's reset on, and each goes when the client's thing of the same name is drawn, or after three
    /// seconds.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _thingStands = true;
        private sealed class ThingStand { public GameObject Go; public MeshRenderer Rend; public Material Mat; public string Name, Kind; public bool Stated; public int Row; }
        private static GameObject _thingsRoot;
        private static readonly List<ThingStand> ThingStandList = new List<ThingStand>();
        private static readonly List<UnityEngine.Object> ThingsOwned = new List<UnityEngine.Object>();
        private static readonly Dictionary<string, Transform> ThingsOfClient = new Dictionary<string, Transform>();
        private static long _thingsMap;
        private static int _thingsFrame = -1000, _thingsShownAt = -1;
        private static float _thingsSince;
        public static int ThingStandsMade, ThingStandsShown, ThingStandsMet, ThingStandsBlank, ThingStandsTimedOut;
        public static string ThingStandsNote = "-";

        /// <summary>"entity_animated_element_1791_-99798" -> "entity_animated_element_1791_": plain decor has another number on each copy of its map.</summary>
        private static string KindOf(string name)
        {
            int cut = name.LastIndexOf('_');
            return cut > 0 && name.StartsWith(AnimatedPrefix) && cut + 1 < name.Length && name[cut + 1] == '-' ? name.Substring(0, cut + 1) : null;
        }

        /// <summary>At the map change request: every drawn thing of the copy of the map asked for, as it stands now.</summary>
        private static void ThingStandsSnapshot(long target)
        {
            ThingStandsClear();
            if (!_thingStands || _mode == 0 || target == 0 || !ByMap.TryGetValue(target, out var r) || !Alive(r)) return;
            long t0 = Clock();
            try
            {
                _thingsRoot = new GameObject("OpenWorld thing stand-ins");
                _thingsRoot.SetActive(false);
                var rootT = _thingsRoot.transform;
                var roots = new List<Transform>();
                void Add(Transform t) { if (Alive(t) && !roots.Exists(x => x.Pointer == t.Pointer)) roots.Add(t); }
                var (ra, rb) = MapRoots(r);
                Add(ra); Add(rb);
                if (OtherRoots.TryGetValue(target, out var others)) foreach (var o in others) Add(o);
                // The row of cells each thing stands on, by the map's own data (Depth.cs): its place in the
                // client's drawing sequence once the client draws the map.
                CellTable cells = null;
                try { cells = CellsOf(target, r); } catch { }
                Wanted.TryGetValue(target, out var mapAt);
                int parts = 0;
                foreach (var root in roots)
                    foreach (var c in ChildrenOf(root))
                    {
                        string cn;
                        try { cn = NameCached(c); } catch { continue; }
                        if (cn != "AnimatedObjectRoot" && cn != "InteractiveRoot") continue;
                        foreach (var thing in ChildrenOf(c))
                        {
                            if (!Alive(thing) || !thing.gameObject.activeInHierarchy) continue;
                            string name = thing.name;
                            var stands = PositionOf(thing);
                            float lx = stands.x - mapAt.x, ly = stands.y - mapAt.y;
                            int row = cells != null && StaticKey(cells, thing, name, lx, ly, out int cellKey) ? cellKey / RowSpan : CellOnGrid(lx, ly) / 14;
                            foreach (var mr in thing.GetComponentsInChildren<MeshRenderer>(false))
                            {
                                if (mr == null || !mr.enabled) continue;
                                var mf = mr.GetComponent<MeshFilter>();
                                var src = mr.sharedMaterial;
                                if (mf == null || mf.sharedMesh == null || src == null || mf.sharedMesh.vertexCount == 0) continue;
                                var mesh = UnityEngine.Object.Instantiate(mf.sharedMesh);
                                ThingsOwned.Add(mesh);
                                var mat = new Material(src);
                                mat.renderQueue = src.renderQueue;
                                ThingsOwned.Add(mat);
                                var go = new GameObject("stand-in " + name) { layer = mr.gameObject.layer };
                                var t = go.transform; var st = mr.transform;
                                t.SetParent(rootT, false);
                                t.position = st.position; t.rotation = st.rotation; t.localScale = st.lossyScale;
                                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                                var rend = go.AddComponent<MeshRenderer>();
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
                                ThingStandList.Add(new ThingStand { Go = go, Rend = rend, Mat = mat, Name = name, Kind = KindOf(name), Stated = IsStatedName(name), Row = row });
                                parts++;
                            }
                        }
                    }
                _thingsMap = target; _thingsFrame = _frame; _thingsShownAt = -1; _thingsSince = Time.unscaledTime;
                ThingStandsMade += parts;
                ThingStandsNote = $"t{_frame}: {parts} things of {target}, {MsSince(t0):0.0} ms";
                if (_trace) TraceMain("thing stand-ins taken, " + ThingStandsNote);
                if (parts == 0) ThingStandsClear();
            }
            catch (Exception ex) { ThingStandsNote = "failed: " + ex.Message; ThingStandsClear(); }
            Spend("things.take", t0);
        }

        /// <summary>Every frame: shown from the client's reset on; each one goes when the client's own is drawn.</summary>
        private static void ThingStandsTick()
        {
            if (_thingsRoot == null) return;
            if (_mode == 0 || Time.unscaledTime - _thingsSince > 3f)
            {
                if (_thingsShownAt >= 0 && ThingStandList.Count > 0) ThingStandsTimedOut += ThingStandList.Count;
                if (_trace) TraceMain($"thing stand-ins given up, {ThingStandList.Count} left");
                ThingStandsClear(); return;
            }
            if (_thingsShownAt < 0)
            {
                if (_mainResetFrame < _thingsFrame) return;
                _thingsRoot.SetActive(true); _thingsShownAt = _frame; ThingStandsShown++;
                if (_trace) TraceMain("thing stand-ins shown");
                return;
            }
            // The client's own things of that map, by name (once it is the map the client shows).
            var main = Main();
            if (main == null || main.dfkf != _thingsMap || _centerId != _thingsMap) return;
            ThingStandsOnMain();
            ThingsOfClient.Clear();
            var (ra, rb) = MapRoots(main);
            foreach (var root in new[] { ra, rb })
            {
                if (!Alive(root)) continue;
                foreach (var c in ChildrenOf(root))
                {
                    string cn;
                    try { cn = NameCached(c); } catch { continue; }
                    if (cn != "AnimatedObjectRoot" && cn != "InteractiveRoot") continue;
                    foreach (var thing in ChildrenOf(c))
                    {
                        string name;
                        try { name = NameCached(thing); } catch { continue; }
                        ThingsOfClient[name] = thing;
                        string kind = KindOf(name);
                        if (kind != null) ThingsOfClient[kind + Mathf.RoundToInt(PositionOf(thing).x / 8f) + "," + Mathf.RoundToInt(PositionOf(thing).y / 8f)] = thing;
                    }
                }
            }
            for (int i = ThingStandList.Count - 1; i >= 0; i--)
            {
                var s = ThingStandList[i];
                bool gone = !Alive(s.Go);
                if (!gone)
                {
                    // Its picture let go by the client: a white box is worse than a gap.
                    Texture tex = null; try { tex = s.Mat.mainTexture; } catch { }
                    if (tex == null) { gone = true; ThingStandsBlank++; }
                }
                if (!gone)
                {
                    var p = s.Go.transform.position;
                    string key = s.Kind != null ? s.Kind + Mathf.RoundToInt(p.x / 8f) + "," + Mathf.RoundToInt(p.y / 8f) : s.Name;
                    if (ThingsOfClient.TryGetValue(key, out var own) && Alive(own) && ActiveInHierarchyOf(own.gameObject))
                    {
                        var rend = own.GetComponentInChildren<MeshRenderer>(false);
                        if (rend != null && EnabledOf(rend)) { gone = true; ThingStandsMet++; }
                    }
                }
                if (!gone) continue;
                if (Alive(s.Go)) UnityEngine.Object.Destroy(s.Go);
                ThingStandList.RemoveAt(i);
            }
            if (ThingStandList.Count == 0)
            {
                if (_trace) TraceMain($"thing stand-ins all met, {_frame - _thingsShownAt} frames after they showed");
                ThingStandsClear();
            }
        }

        /// <summary>
        /// Once the client's own layers draw the map (the handoff): each copy takes its place in the client's
        /// drawing sequence, by its row of cells. A copy was taken with the queue it had on the neighbour, a number
        /// of the mod's own scale that means nothing among the client's: for the three frames until the client's
        /// thing came, a tree that stands behind a house was drawn over its roof.
        /// </summary>
        private static void ThingStandsOnMain()
        {
            if (_thingsRoot == null || ThingStandList.Count == 0 || _handoffId != 0 || _centerId != _thingsMap) return;
            long t0 = Clock();
            try
            {
                var scale = MainScale();
                if (scale.Count == 0) return;
                foreach (var s in ThingStandList)
                    if (!ReferenceEquals(s.Mat, null)) try { s.Mat.renderQueue = OnScale(scale, s.Row); } catch { }
                ThingStandsOrdered++;
            }
            catch { }
            Spend("things.order", t0);
        }
        public static int ThingStandsOrdered;

        /// <summary>The world recentred on their map: the copies go with it, at the current map's depth.</summary>
        private static void ThingStandsShift(Vector3 shift)
        {
            if (_thingsRoot == null) return;
            _thingsRoot.transform.position -= shift;
            if (!_depthByRow) return;
            int order = Wanted.TryGetValue(_thingsMap, out var off) ? -CellOf(off).y * 10 : 0;
            foreach (var s in ThingStandList) if (Alive(s.Rend)) s.Rend.sortingOrder = order;
        }

        private static void ThingStandsClear()
        {
            if (_thingsRoot != null) UnityEngine.Object.Destroy(_thingsRoot);
            foreach (var o in ThingsOwned) if (o != null) UnityEngine.Object.Destroy(o);
            ThingsOwned.Clear(); ThingStandList.Clear(); ThingsOfClient.Clear();
            _thingsRoot = null; _thingsShownAt = -1; _thingsMap = 0;
        }

        internal static string ThingStandStats() =>
            $"thing stand-ins {_thingStands}: made {ThingStandsMade}, shown {ThingStandsShown} times, met by the client's own {ThingStandsMet}, dropped for a lost picture {ThingStandsBlank}, timed out {ThingStandsTimedOut}; last {ThingStandsNote}";
    }
}
