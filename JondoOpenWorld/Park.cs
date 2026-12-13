using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// A fight's board, a house or a dungeon room has no world round it: the maps round the one the player left
    /// were dropped there, and built again map by map when the player came back to that same map, some ten frames
    /// a map and a dozen maps in view (the world arriving piece by piece for more than a second after every fight,
    /// for several seconds at thirty frames a second). They are put away instead: out of sight, out of every list
    /// the mod works on, loaded as they are. Back on the map they stood round, they come back in one frame, each
    /// at its place, and what the mod draws over them (cuts, orders, veils) is worked out again as for maps just
    /// placed. They are dropped for good when the player comes to any other outdoor map.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _park = true;      // console "park 0" turns it off

        private sealed class ParkedMap
        {
            public long Id;
            public MapRenderer R;
            public Vector3 Off;
            public List<Transform> Others = new List<Transform>();
            public List<(GameObject go, bool active)> Hidden = new List<(GameObject, bool)>();
        }

        private static readonly List<ParkedMap> ParkedMaps = new List<ParkedMap>();
        private static readonly HashSet<IntPtr> ParkedPtrs = new HashSet<IntPtr>();
        private static long _parkFor;            // the map being left for a board or a room (PrepareHop)
        private static long _parkedCentre;       // the map the parked ones stand round
        private static float _parkedAt;
        public static int WorldsParked, WorldsUnparked, WorldsParkedDropped, ParkedLast, ParkedLost;
        public static string ParkNote = "", ParkError = "";

        /// <summary>
        /// Called by ClearExtras before it drops the extras: the placed neighbours of the map being left are taken
        /// out of its hands. True for a renderer it must leave alone.
        /// </summary>
        private static bool ParkTake()
        {
            long centre = _parkFor;
            _parkFor = 0;
            if (!_park || centre == 0 || centre != _centerId || _mode == 0) return false;
            if (ParkedMaps.Count > 0) DropParked("parked again");
            try
            {
                var byName = new Dictionary<string, ParkedMap>();
                foreach (var (id, r) in ByMap)
                {
                    if (id == centre || !Alive(r) || !Placed.Contains(r.Pointer) || !r.currentMapRendered) continue;
                    if (_loading != null && _loading.Pointer == r.Pointer) continue;
                    if (!Wanted.TryGetValue(id, out var off)) continue;
                    var p = new ParkedMap { Id = id, R = r, Off = off };
                    if (OtherRoots.TryGetValue(id, out var others)) p.Others.AddRange(others.Where(t => t != null));
                    ParkedMaps.Add(p);
                    byName["map_" + id] = p;
                }
                if (ParkedMaps.Count == 0) return false;
                // Every root named after a parked map is its own: the animated elements' and the interactives' roots
                // come after the map renders and are not all listed yet.
                foreach (var t in SceneRoots())
                    if (byName.TryGetValue(t.name, out var p) && !p.Others.Any(x => x.Pointer == t.Pointer)) p.Others.Add(t);
                foreach (var p in ParkedMaps)
                {
                    var seen = new HashSet<IntPtr>();
                    void Hide(GameObject g)
                    {
                        if (g == null || !seen.Add(g.Pointer)) return;
                        p.Hidden.Add((g, g.activeSelf));
                        if (g.activeSelf) g.SetActive(false);
                    }
                    foreach (var g in new[] { p.R.dfkh, p.R.dfkn }) Hide(g);
                    foreach (var t in p.Others) Hide(t.gameObject);
                    Hide(p.R.gameObject);
                    ParkedPtrs.Add(p.R.Pointer);
                }
                _parkedCentre = centre;
                _parkedAt = Time.realtimeSinceStartup;
                WorldsParked++;
                ParkedLast = ParkedMaps.Count;
                ParkNote = $"t{_frame} {ParkedMaps.Count} maps put away round {centre}";
                return true;
            }
            catch (Exception ex)
            {
                ParkError = "park: " + ex.Message;
                // Half done is worse than not done: what was taken goes the way of the rest.
                foreach (var p in ParkedMaps) Unhide(p);
                ParkedMaps.Clear(); ParkedPtrs.Clear(); _parkedCentre = 0;
                return false;
            }
        }

        /// <summary>What is known of how far each mesh and object was moved, kept for the parked maps' only.</summary>
        private static void KeepParkedOnly()
        {
            var meshes = new HashSet<IntPtr>();
            var roots = new HashSet<IntPtr>();
            foreach (var p in ParkedMaps)
            {
                if (!Alive(p.R)) continue;
                var tops = new List<Transform>();
                foreach (var g in new[] { p.R.dfkh, p.R.dfkn }) if (g != null) tops.Add(g.transform);
                tops.AddRange(p.Others.Where(t => t != null));
                foreach (var t in tops)
                {
                    if (!roots.Add(t.Pointer)) continue;
                    foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
                        if (mf != null && mf.sharedMesh != null) meshes.Add(mf.sharedMesh.Pointer);
                }
            }
            foreach (var k in Baked.Keys.Where(k => !meshes.Contains(k)).ToList()) Baked.Remove(k);
            foreach (var k in Moved.Where(kv => kv.Value.t == null || !UnderAny(kv.Value.t, roots)).Select(kv => kv.Key).ToList()) Moved.Remove(k);
        }

        private static bool UnderAny(Transform t, HashSet<IntPtr> roots)
        {
            for (var x = t; x != null; x = x.parent) if (roots.Contains(x.Pointer)) return true;
            return false;
        }

        private static void Unhide(ParkedMap p)
        {
            foreach (var (go, active) in p.Hidden)
                if (go != null && go.activeSelf != active) go.SetActive(active);
            p.Hidden.Clear();
        }

        /// <summary>The client starts loading a map of its own: the parked maps are of no use round any other outdoor map.</summary>
        private static void ParkBeforeLoad(long target)
        {
            if (ParkedMaps.Count == 0 || target == _parkedCentre) return;
            if (IsOutdoor(target) && !IsInstanceMap(target)) DropParked("another map");
        }

        /// <summary>The centre is a new map and nothing is drawn round it yet: the maps parked round this same map come back.</summary>
        private static void ParkedArrive(long id)
        {
            if (ParkedMaps.Count == 0) return;
            if (id != _parkedCentre)
            {
                if (IsOutdoor(id) && !IsInstanceMap(id)) DropParked("another map");
                return;
            }
            if (!_park || _mode == 0 || !IsOutdoor(id) || IsInstanceMap(id)) { DropParked("off"); return; }
            long t0 = Clock();
            int back = 0;
            try
            {
                foreach (var p in ParkedMaps)
                {
                    ParkedPtrs.Remove(p.R != null ? p.R.Pointer : IntPtr.Zero);
                    if (!Alive(p.R) || !p.R.currentMapRendered || ByMap.ContainsKey(p.Id)) { ParkedLost++; BuryParked(p); continue; }
                    Unhide(p);
                    Extra.Add(p.R);
                    ExtraPtrs.Add(p.R.Pointer);
                    Frozen.Remove(p.R.Pointer);
                    ByMap[p.Id] = p.R;
                    Wanted[p.Id] = p.Off;
                    Placed.Add(p.R.Pointer);
                    var others = p.Others.Where(t => t != null).ToList();
                    if (others.Count > 0) OtherRoots[p.Id] = others;
                    back++;
                }
                ParkedMaps.Clear(); ParkedPtrs.Clear(); _parkedCentre = 0;
                if (back == 0) return;
                _ringVersion++;
                _culledSignature = 0;
                AlignRoots();
                foreach (var (mapId, r) in ByMap.ToList())
                    if (r != null) SceneryOf(mapId, r);
                WorldsUnparked++;
                ParkNote = $"t{_frame} {back} maps back round {id} in {MsSince(t0):0.0} ms";
                NoteLoad($"{back} parked maps back");
                Spend("park.back", t0);
            }
            catch (Exception ex)
            {
                ParkError = "unpark: " + ex.Message;
                ParkedMaps.Clear(); ParkedPtrs.Clear(); _parkedCentre = 0;
            }
        }

        private static void BuryParked(ParkedMap p)
        {
            try
            {
                var r = p.R;
                if (Alive(r))
                {
                    RestorePivots(r);
                    ForgetBaked(r);
                    Frozen.Add(r.Pointer);
                    BuryAssets(r);
                    foreach (var g in new[] { r.dfkh, r.dfkn })
                        if (g != null) Bury(g);
                    Bury(r.gameObject);
                }
                foreach (var t in p.Others)
                    if (t != null) Bury(t.gameObject);
            }
            catch (Exception ex) { ParkError = "bury: " + ex.Message; }
        }

        internal static void DropParked(string why)
        {
            if (ParkedMaps.Count == 0) { ParkedPtrs.Clear(); _parkedCentre = 0; return; }
            foreach (var p in ParkedMaps) BuryParked(p);
            ParkNote = $"t{_frame} {ParkedMaps.Count} parked maps dropped ({why})";
            ParkedMaps.Clear(); ParkedPtrs.Clear(); _parkedCentre = 0;
            WorldsParkedDropped++;
        }

        private static void ParkCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && (a[1] == "0" || a[1] == "1")) { _park = a[1] == "1"; if (!_park) DropParked("off"); }
            sb.AppendLine($"park {_park}: put away {WorldsParked} times, back {WorldsUnparked}, dropped {WorldsParkedDropped}, maps last {ParkedLast}, lost {ParkedLost}; " +
                          $"now {ParkedMaps.Count} parked round {_parkedCentre}{(ParkedMaps.Count > 0 ? $" for {Time.realtimeSinceStartup - _parkedAt:0} s" : "")}; {ParkNote}" +
                          (ParkError != "" ? "; ERROR " + ParkError : ""));
        }
    }
}
