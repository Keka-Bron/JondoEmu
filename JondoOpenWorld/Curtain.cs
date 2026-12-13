using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// The player comes to an outdoor map from a place with no world round it (a fight's board, a house, a dungeon
    /// room, a zaap, the login). The client draws that map first, at its own framing, and the world is then built
    /// round it map by map while the camera goes from the client's framing to the player: for most of a second the
    /// map stood alone on black, shrinking and sliding, and the maps round it came at the end. The screen stays
    /// black instead (the client's own fade out ends in black) until the camera is on the player and the maps next
    /// to the current one are drawn, for a little under half a second at most: a map takes some ten frames to
    /// load and the view shows a dozen, so the farther ones still come one by one after that.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _curtain = true;
        internal static float _curtainMost = 1.0f;       // seconds: never longer, whatever is still missing
        internal static float _curtainSoft = 0.45f;      // seconds: no longer once the camera is on the player
        private const float CurtainFade = 0.12f;
        private const int CurtainSteady = 3;             // frames the world has to stay whole before it shows
        private static long _curtainFor;                 // the map the client is loading as its own, to be covered
        private static float _curtainArmedAt;
        private static bool _curtainDown;
        private static float _curtainAt, _curtainLiftAt = -1f;
        private static int _curtainFrame, _curtainSteady;
        private static GameObject _curtainGo;
        private static Mesh _curtainMesh;
        private static Material _curtainMat;
        private static bool _camSawPlayer;
        public static int CurtainsDown, CurtainsTimedOut;
        public static float CurtainLast, CurtainLongest;
        internal static string CurtainWhy = "", CurtainError = "", CurtainLayer = "";
        private static readonly List<string> CurtainLog = new List<string>();
        private static string _curtainState = "";
        private static void CurtainNote(string what)
        {
            if (CurtainLog.Count < 40) CurtainLog.Add($"{(Time.realtimeSinceStartup - _curtainAt) * 1000f:0} ms (frame +{_frame - _curtainFrame}): {what}");
        }

        /// <summary>True while the screen is covered: the camera goes straight to its place.</summary>
        private static bool CurtainCovers => _curtainDown;

        /// <summary>At each step of the client's own load: is the map it loads one to cover until its world is drawn?</summary>
        private static void CurtainArm(long target)
        {
            if (target <= 0) return;
            try
            {
                var main = Main();
                if (main != null && main.dfkf == target) return;          // the load's later steps
                bool world = _curtain && _mode != 0 && IsOutdoor(target) && !IsInstanceMap(target);
                // A walk into a drawn neighbour: the world is there already.
                if (world && !_indoor && _centerId != 0 && Wanted.ContainsKey(target)) world = false;
                if (!world) { if (_curtainFor != 0 && _curtainFor != target) CurtainLift("another map"); return; }
                if (_curtainFor == target) return;
                _curtainFor = target; _curtainArmedAt = Time.realtimeSinceStartup;
            }
            catch (Exception ex) { CurtainError = "arm: " + ex.Message; }
        }

        /// <summary>A map's root is in the scene with its pictures: one frame before the renderer takes the map's id.</summary>
        private static bool RootInScene(MapRenderer main, long id)
        {
            string name = "map_" + id;
            bool Shows(GameObject root) => root != null && Alive(root) && root.activeInHierarchy && root.name == name
                                           && root.GetComponentInChildren<MeshRenderer>(false) != null;
            return Shows(main.dfkn) || Shows(main.dfkh);
        }

        /// <summary>
        /// Every cell the view shows is drawn or holds no map. A cell not looked at yet counts as long as a map
        /// stands or is awaited next to it (Discover names a cell's map from the maps round it).
        /// </summary>
        private static bool WorldWhole(bool nextOnly)
        {
            var cellOf = new Dictionary<(int, int), bool>();          // taken cells: drawn or not yet
            foreach (var (mapId, off) in Wanted)
                cellOf[CellOf(off)] = ByMap.TryGetValue(mapId, out var r) && r != null && Placed.Contains(r.Pointer);
            cellOf[(0, 0)] = true;
            foreach (var c in CellsIn(_lastPlayer, _zoom, 0f))
            {
                if (nextOnly && Math.Abs(c.Item1) + Math.Abs(c.Item2) > 1) continue;
                if (cellOf.TryGetValue(c, out bool drawn)) { if (!drawn) return false; continue; }
                if (Empty.Contains(c)) continue;
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    if (cellOf.ContainsKey((c.Item1 + dx, c.Item2 + dy))) return false;
            }
            return true;
        }

        private static string WholeNote()
        {
            try
            {
                var cellOf = new Dictionary<(int, int), bool>();
                foreach (var (mapId, off) in Wanted)
                    cellOf[CellOf(off)] = ByMap.TryGetValue(mapId, out var r) && r != null && Placed.Contains(r.Pointer);
                cellOf[(0, 0)] = true;
                var sb = new StringBuilder($"player {_lastPlayer} zoom {_zoom:0}:");
                _ = WorldWhole(false);
                foreach (var c in CellsIn(_lastPlayer, _zoom, 0f))
                    sb.Append($" {c.Item1},{c.Item2}={(cellOf.TryGetValue(c, out bool d) ? (d ? "drawn" : "awaited") : Empty.Contains(c) ? "empty" : "unknown")}");
                return sb.ToString();
            }
            catch (Exception ex) { return ex.Message; }
        }

        private static void CurtainLift(string why)
        {
            _curtainFor = 0;
            if (!_curtainDown) return;
            _curtainDown = false;
            float now = Time.realtimeSinceStartup;
            _curtainLiftAt = now;
            CurtainLast = now - _curtainAt; CurtainWhy = why;
            CurtainNote("lifted: " + why + (why == "time" ? "; " + WholeNote() : ""));
            if (CurtainLast > CurtainLongest) CurtainLongest = CurtainLast;
        }

        /// <summary>Late in the frame, after the camera has its place.</summary>
        private static void CurtainTick()
        {
            if (_curtainFor == 0 && !_curtainDown && _curtainLiftAt < 0f) return;
            try
            {
                var main = Main();
                float now = Time.realtimeSinceStartup;
                if (_mode == 0 || main == null) { CurtainLift("off"); _curtainLiftAt = -1f; ShowCurtain(0f); return; }
                if (!_curtainDown && _curtainFor != 0)
                {
                    if (main.dfkf == _curtainFor || RootInScene(main, _curtainFor))
                    {
                        _curtainDown = true; _curtainAt = now; _curtainFrame = _frame; _curtainSteady = 0; _curtainLiftAt = -1f;
                        CurtainsDown++;
                        CurtainLog.Clear(); _curtainState = ""; CurtainNote($"down for {_curtainFor}, renderer at {main.dfkf}");
                    }
                    else if (now - _curtainArmedAt > 10f) _curtainFor = 0;          // the load never came
                }
                if (_curtainDown)
                {
                    long id = main.dfkf;
                    bool here = id == _curtainFor && _centerId == id && _indoorId == id;
                    string st = $"id {id == _curtainFor} centre {_centerId == id} rendered {main.currentMapRendered} alone checked {_aloneChecked} indoor {_indoor} player {_camSawPlayer} " +
                                $"wanted {Wanted.Count} drawn {ByMap.Count(kv => kv.Value != null && Placed.Contains(kv.Value.Pointer))} empty {Empty.Count} loading {_loadingId} pending {Pending.Count}";
                    if (st != _curtainState) { _curtainState = st; CurtainNote(st); }
                    if (now - _curtainAt > _curtainMost) { CurtainsTimedOut++; CurtainLift("time"); }
                    else if (here && _aloneChecked && _indoor) CurtainLift("no world here");
                    else
                    {
                        bool placed = here && _aloneChecked && main.currentMapRendered && _camSawPlayer && _frame > _curtainFrame + 2;
                        if (placed && now - _curtainAt > _curtainSoft) CurtainLift("camera placed");
                        else if (placed && WorldWhole(true)) { if (++_curtainSteady >= CurtainSteady) CurtainLift("maps next to it drawn"); }
                        else _curtainSteady = 0;
                    }
                }
                float a = _curtainDown ? 1f : _curtainLiftAt >= 0f ? 1f - (now - _curtainLiftAt) / CurtainFade : 0f;
                if (a <= 0f) _curtainLiftAt = -1f;
                ShowCurtain(Mathf.Clamp01(a));
            }
            catch (Exception ex) { CurtainError = "tick: " + ex.Message; _curtainDown = false; _curtainFor = 0; _curtainLiftAt = -1f; try { ShowCurtain(0f); } catch { } }
        }

        /// <summary>A black sheet in front of the cameras that draw the maps, under the interface.</summary>
        private static void ShowCurtain(float alpha)
        {
            if (alpha <= 0f) { if (Alive(_curtainGo) && ActiveSelfOf(_curtainGo)) _curtainGo.SetActive(false); return; }
            var main = Main();
            if (main == null) return;
            if (!Alive(_curtainGo) || !Alive(_curtainMat) || !Alive(_curtainMesh))
            {
                var sh = Shader.Find("Sprites/Default");
                if (sh == null) { CurtainError = "no plain shader"; return; }
                _curtainMat = new Material(sh) { name = "OpenWorld curtain", renderQueue = 5000 };
                _curtainGo = new GameObject("OpenWorld curtain") { layer = main.gameObject.layer };
                UnityEngine.Object.DontDestroyOnLoad(_curtainGo);
                _curtainMesh = new Mesh { name = "OpenWorld curtain" };
                const float h = 30000f;
                _curtainMesh.vertices = new[] { new Vector3(-h, -h, 0f), new Vector3(h, -h, 0f), new Vector3(h, h, 0f), new Vector3(-h, h, 0f) };
                _curtainMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
                _curtainMesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
                int[] idx = { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };          // both faces
                try { _curtainMesh.SetIndices(idx, MeshTopology.Triangles, 0); } catch (NotSupportedException) { _curtainMesh.SetTriangles(idx, 0); }
                try { _curtainMesh.RecalculateBounds(); } catch { }
                _curtainGo.AddComponent<MeshFilter>().sharedMesh = _curtainMesh;
                var rend = _curtainGo.AddComponent<MeshRenderer>();
                rend.shadowCastingMode = ShadowCastingMode.Off; rend.receiveShadows = false;
                rend.sharedMaterial = _curtainMat;
                rend.sortingOrder = short.MaxValue;
                // The topmost sorting layer among the renderers there are (the list of layers is not in this build).
                try
                {
                    int top = 0, topValue = int.MinValue;
                    var seen = new HashSet<int>();
                    foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                    {
                        int id = r.sortingLayerID;
                        if (!seen.Add(id)) continue;
                        int v = SortingLayer.GetLayerValueFromID(id);
                        if (v > topValue) { topValue = v; top = id; }
                    }
                    rend.sortingLayerID = top;
                    CurtainLayer = $"layer {top} (value {topValue}) of {seen.Count}";
                }
                catch (Exception ex) { CurtainLayer = "default: " + ex.Message; }
            }
            // Just past the near plane of the camera that looks from the farthest.
            Vector3 at = default; float depth = float.MinValue; bool any = false;
            foreach (var cam in Camera.allCameras)
            {
                if (!cam.orthographic) continue;
                var t = cam.transform; var p = t.position; float fz = t.forward.z >= 0f ? 1f : -1f;
                float z = p.z + fz * (cam.nearClipPlane + 0.5f);
                if (!any || fz * z > depth) { depth = fz * z; at = new Vector3(p.x, p.y, z); any = true; }
            }
            if (!any) return;
            _curtainGo.transform.position = at;
            _curtainMat.color = new Color(0f, 0f, 0f, alpha);
            if (!ActiveSelfOf(_curtainGo)) _curtainGo.SetActive(true);
        }

        internal static void CurtainCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && (a[1] == "0" || a[1] == "1")) _curtain = a[1] == "1";
            if (a.Length > 2 && a[1] == "most") _curtainMost = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
            if (a.Length > 2 && a[1] == "soft") _curtainSoft = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
            sb.AppendLine($"curtain {_curtain}: down {CurtainsDown} times, last {CurtainLast * 1000f:0} ms ({CurtainWhy}), longest {CurtainLongest * 1000f:0} ms, " +
                          $"{CurtainsTimedOut} given up at {_curtainMost:0.0} s (soft {_curtainSoft:0.00} s); {CurtainLayer}; now {(_curtainDown ? "down for " + _curtainFor : _curtainFor != 0 ? "waiting for " + _curtainFor : "up")}" +
                          (CurtainError == "" ? "" : "; error " + CurtainError));
            foreach (var line in CurtainLog) sb.AppendLine("  " + line);
            if (a.Length > 1 && a[1] == "layers")
            {
                var seen = new Dictionary<int, (string name, int n, int value, string sample)>();
                foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                {
                    int id = r.sortingLayerID;
                    if (!seen.TryGetValue(id, out var e))
                    {
                        string name = "?"; int value = int.MinValue;
                        try { name = r.sortingLayerName; } catch (Exception ex) { name = "name: " + ex.Message; }
                        try { value = SortingLayer.GetLayerValueFromID(id); } catch { }
                        e = (name, 0, value, r.name);
                    }
                    seen[id] = (e.name, e.n + 1, e.value, e.sample);
                }
                foreach (var kv in seen.OrderBy(k => k.Value.value))
                    sb.AppendLine($"  layer {kv.Key} '{kv.Value.name}' value {kv.Value.value}: {kv.Value.n} renderers, e.g. {kv.Value.sample}");
            }
            if (a.Length > 1 && a[1] == "cams")
                foreach (var cam in Camera.allCameras)
                    try { sb.AppendLine($"  camera {cam.name} ortho {cam.orthographic} depth {cam.depth} mask {cam.cullingMask:X} clear {cam.clearFlags} near {cam.nearClipPlane} far {cam.farClipPlane} z {cam.transform.position.z} forward z {cam.transform.forward.z}"); }
                    catch (Exception ex) { sb.AppendLine("  camera: " + ex.Message); }
        }
    }
}
