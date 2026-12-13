using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// The continuous world. The current map stays the client's own; the others are drawn on a grid of map cells
    /// around it. The camera follows the player; it may pull back only as far as the drawn maps reach, so the edge
    /// of the world is never seen. Maps load nearest first, one ring around the current map plus two maps ahead in
    /// the direction the player walks. On a map change the drawn maps are kept and shifted by one cell: the map the
    /// player walks into is already drawn, and it stays until the client has rendered it as the current map.
    /// </summary>
    public partial class OpenWorldMod
    {
        private const int KeepRadius = 2;                 // drawn maps farther than this (in cells) are dropped
        private const float MaxZoom = 1600f, MinZoom = 400f;
        private static bool _loadAhead = true;
        private static readonly HashSet<(int, int)> Empty = new HashSet<(int, int)>();   // cells with no outdoor map
        private static readonly Dictionary<long, List<Transform>> OtherRoots = new Dictionary<long, List<Transform>>();
        private static long _handoffId;                   // drawn by an extra until the client renders it as current
        private static int _ringVersion;
        private static Transform _player;
        private static GameObject _playerGo;
        private static Vector2 _lastPlayer, _heading;
        private static float _zoomNow;
        private static int _hopHoldUntil, _camTraceUntil;
        internal static void TraceCameraEarly()
        {
            if (!_trace || _frame > _camTraceUntil) return;
            var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
            if (cam != null) TraceMain($"camera early: at {V(cam.transform.position)} size {cam.orthographicSize:0}");
        }
        public static int CameraHolds;
        private static Vector3? _camBefore;
        // The camera is the mod's while it stands outdoors: it eases from where the mod put it, never from where the
        // client's load just put it (its new map's centre, read back for three frames before the world recentred,
        // and then moved by a whole map: the view jumped to the map left behind and slid back for a second).
        private static bool _camOwned;
        private static Vector3? _gameCam;          // where the client's load put the camera, given back if it was a teleport
        public static int CameraKept;
        private static int _holdGlideUntil;

        /// <summary>Right after a step of the client's own load: the camera goes back where the mod had it, so the
        /// frame is not drawn from the new map's centre before the world recentres on it.</summary>
        internal static void KeepModCamera()
        {
            if (_mode == 0 || _indoor || !_camOwned || _cams == null) return;
            foreach (var t in _camTs)
            {
                if (!Alive(t)) continue;
                var p = PositionOf(t);
                if (Math.Abs(p.x - _camAt.x) < 0.5f && Math.Abs(p.y - _camAt.y) < 0.5f) continue;
                _gameCam = p;
                t.position = new Vector3(_camAt.x, _camAt.y, p.z);
                CameraKept++;
            }
        }

        /// <summary>A teleport or a door: the client frames its new map itself.</summary>
        internal static void GiveCameraBack()
        {
            if (_gameCam.HasValue && _cams != null)
                foreach (var t in _camTs) if (Alive(t)) t.position = new Vector3(_gameCam.Value.x, _gameCam.Value.y, PositionOf(t).z);
            if (_gameCam.HasValue) _camAt = _gameCam.Value;
            _gameCam = null;
            _camOwned = false;
        }

        private static readonly Il2CppSystem.Collections.Generic.List<GameObject> _rootBuffer = new Il2CppSystem.Collections.Generic.List<GameObject>();
        public static int RootScans;

        /// <summary>
        /// The objects without a parent, of every loaded scene and of the one that outlives scene loads. A search
        /// of every transform in the game costs a hundred times more and the map roots are all here.
        /// </summary>
        private static List<Transform> SceneRoots()
        {
            RootScans++;
            var roots = new List<Transform>();
            void Add(UnityEngine.SceneManagement.Scene scene)
            {
                if (!scene.IsValid() || !scene.isLoaded) return;
                _rootBuffer.Clear();
                scene.GetRootGameObjects(_rootBuffer);
                for (int i = 0; i < _rootBuffer.Count; i++)
                {
                    var g = _rootBuffer[i];
                    if (g != null) roots.Add(g.transform);
                }
            }
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) Add(UnityEngine.SceneManagement.SceneManager.GetSceneAt(i));
            if (_grave == null)
            {
                _grave = new GameObject("OpenWorld Dropped Maps");
                _grave.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_grave);
            }
            Add(_grave.scene);
            return roots;
        }

        private static (int x, int y) CellOf(Vector3 offset) =>
            (Mathf.RoundToInt(offset.x / MapW), Mathf.RoundToInt(offset.y / MapH));

        private static (int x, int y) CellAt(float x, float y) =>
            (Mathf.FloorToInt((x + MapW / 2) / MapW), Mathf.FloorToInt((y - GridCentreY + MapH / 2) / MapH));

        /// <summary>The player walked into map newId, drawn at offset shift: move the world by one cell.</summary>
        private static int _recentredFrame = -1;

        // Console "loadlog": when each map around was asked for, began to load and was drawn, and each recentre.
        private static readonly List<string> LoadLog = new List<string>();
        private static readonly long LoadLogZero = Clock();
        private static void NoteLoad(string what)
        {
            LoadLog.Add($"t{_frame} {MsSince(LoadLogZero) / 1000.0:0.00}s {what}");
            if (LoadLog.Count > 80) LoadLog.RemoveAt(0);
        }

        private static void Recentre(long newId, Vector3 shift)
        {
            long t0 = Clock();
            _recentredFrame = _frame;
            NoteLoad($"recentre on {newId}");
            // Nothing is culled anew here: every drawn map keeps its pieces as they were, moved by one map. The map
            // the player leaves is drawn by its shadow from now on (shown already if the client's load began).
            if (_keepShadow && ShowShadow(_centerId) && _adoptObjects)
                try { AdoptObjects(_centerId, ByMap[_centerId]); } catch (Exception ex) { LastShadowError = "adopt: " + ex.Message; }
            Spend("recentre.adopt", t0);
            long tr = Clock();
            _ringVersion++;
            ExtraIds.Remove(newId); CsrSeen.Remove(newId);   // its "map rendered" event now belongs to the client
            var newList = Pending.Where(id => id != newId).ToList();
            Pending.Clear();
            foreach (var id in newList) Pending.Enqueue(id);
            foreach (var mapId in Wanted.Keys.ToList())
            {
                var off = Wanted[mapId] - shift;
                var (cx, cy) = CellOf(off);
                if (mapId != newId && Math.Max(Math.Abs(cx), Math.Abs(cy)) > (_byView ? 4 : KeepRadius) && mapId != _loadingId)
                { long td = Clock(); DestroyExtra(mapId); Spend("recentre.drop", td); continue; }
                Wanted[mapId] = off;
                if (ByMap.TryGetValue(mapId, out var r) && r != null && Placed.Contains(r.Pointer)) { long tp = Clock(); Place(r, off); Spend("recentre.place", tp); }
            }
            _handoffId = ByMap.ContainsKey(newId) ? newId : 0;
            if (_goal.HasValue) _goal = _goal.Value - shift;
            _lastPlayer -= (Vector2)shift;
            _slidePrev -= (Vector2)shift;
            StandInShift(shift);
            ActorStandsShift(shift);
            ThingStandsShift(shift);
            ThingsLeftShift(shift);
            if (_whyOn) _whyAt -= (Vector2)shift;     // the watched point is a place of the world
            _hopHoldUntil = _frame + 120;
            _camTraceUntil = _frame + 12;
            Empty.Clear();
            // The client's load has just put the camera on its new map's centre: the view goes back to where the
            // mod's camera was before that, moved with the world (the camera is the mod's while the panorama is on).
            _camAt -= (Vector2)shift;
            _gameCam = null;
            ShiftGhost(shift);
            ShiftStencil(shift);
            ShiftGate(shift);
            foreach (var cam in Camera.allCameras.Where(c => c.orthographic))
                cam.transform.position = new Vector3(_camAt.x, _camAt.y, cam.transform.position.z);
            tr = Clock();
            AlignRoots();
            Spend("recentre.align", tr);
            tr = Clock();
            Scenery(null);
            Spend("recentre.scenery", tr);
            Spend("recentre", t0);
            MelonLogger.Msg($"[OpenWorld] recentre on {newId}, kept {ByMap.Count} maps; vertices shifted so far {ShiftedVerts} in {BufferShifts} meshes");
        }

        private static int _handoffFrame = -1;
        public static int HandoffsHeld;

        /// <summary>Once the client shows the new current map, the extra that stood in for it goes.</summary>
        // The step's frame carried the recentre (7-11 ms) and, when the client's new map was drawn already, the
        // handoff with its cut of that map (9-15 ms) on top of the client's own 13: 35-48 ms, the longest frame of
        // a walk into the next map. The handoff waits for the next frame: for this one the stand-in goes on drawing
        // the map (it has since the step began) and the client's own layers, not cut yet, are kept out of sight.
        internal static bool _handoffLater = true;
        private static readonly List<MeshRenderer> HeldLayers = new List<MeshRenderer>();
        private static int _heldFrame = -1;
        public static int HandoffsLater, LayersHeld;
        public static string HandoffNote = "-";

        private static void HoldOwnLayers(MapRenderer main)
        {
            foreach (var g in new[] { main.dfkh, main.dfkn })
            {
                if (!Alive(g)) continue;
                foreach (var c in ChildrenOf(g.transform))
                {
                    string name;
                    try { name = NameCached(c); } catch { continue; }
                    if (!IsDecor(name)) continue;
                    var rend = c.GetComponent<MeshRenderer>();
                    if (rend == null || !rend.enabled) continue;
                    rend.enabled = false;
                    HeldLayers.Add(rend); LayersHeld++;
                }
            }
            _heldFrame = _frame; HandoffsLater++;
        }

        private static void ShowOwnLayers()
        {
            if (HeldLayers.Count == 0) return;
            foreach (var rend in HeldLayers)
                try { if (Alive(rend)) rend.enabled = true; } catch { }
            HeldLayers.Clear();
        }

        private const int OrderWaitMost = 4;        // frames the client's layers wait for its order, at most
        public static int HandoffOrderWaits, HandoffCutWaits;
        internal static bool _handoffWaitsCut = true;
        internal static int _handoffCutWaitMost = 8; // frames the client's layers wait for the cut of the current map, at most
        private static int HeldMost() => _handoffWaitsCut ? Math.Max(OrderWaitMost, _handoffCutWaitMost) : OrderWaitMost;

        /// <summary>Whether the client has given its current map's decor its queues (it starts them at 3011).</summary>
        private static bool ClientOrdered(MapRenderer main)
        {
            try
            {
                var rend = main.dfkk;
                if (!Alive(rend)) return true;
                var mats = rend.sharedMaterials;
                if (mats.Length == 0) return true;
                for (int i = 0; i < mats.Length && i < 4; i++)
                    if (!ReferenceEquals(mats[i], null) && mats[i].renderQueue >= FirstQueue) return true;
                return false;
            }
            catch { return true; }
        }

        // Console "trace 1": each copy of the map stepped onto, layer by layer, as drawn in the frame the handoff waits.
        private static string LayersNote(MapRenderer r)
        {
            if (r == null) return "none";
            var sb = new System.Text.StringBuilder();
            foreach (var g in new[] { r.dfkh, r.dfkn })
            {
                if (!Alive(g)) { sb.Append("gone; "); continue; }
                sb.Append(g.name).Append('#').Append(g.GetInstanceID()).Append(g.activeInHierarchy ? " on:" : " off:");
                foreach (var c in ChildrenOf(g.transform))
                {
                    string name;
                    try { name = NameCached(c); } catch { continue; }
                    if (!IsDecor(name)) continue;
                    var rend = c.GetComponent<MeshRenderer>();
                    var mf = c.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    sb.Append(' ').Append(name).Append(rend == null ? "/no-rend" : rend.enabled ? "/on" : "/off");
                    if (!c.gameObject.activeInHierarchy) sb.Append("/inactive");
                    sb.Append(" mesh ").Append(mesh == null ? "-" : mesh.GetInstanceID() + ":" + mesh.vertexCount + (Touched.ContainsKey(mesh.Pointer) ? " cut" : ""));
                    if (rend != null)
                    {
                        var b = rend.bounds;
                        sb.Append($" x {b.min.x:0}..{b.max.x:0} y {b.min.y:0}..{b.max.y:0} order {rend.sortingOrder} queues ")
                          .Append(string.Join(",", rend.sharedMaterials.Where(m => m != null).Select(m => m.renderQueue).Distinct()));
                    }
                }
                sb.Append("; ");
            }
            return sb.ToString();
        }

        private static void FinishHandoff(MapRenderer main)
        {
            if (_trace && HeldLayers.Count > 0 && _frame == _heldFrame + 1)
                TraceMain("as drawn while held: client's " + LayersNote(main) + "| stand-in " +
                          (ByMap.TryGetValue(_handoffId, out var sIn) ? LayersNote(sIn) : "none") +
                          "| others " + string.Join(" | ", ByMap.Where(kv => kv.Key != _handoffId && Alive(kv.Value)).Select(kv => kv.Key + " " + LayersNote(kv.Value))));
            // Never kept out of sight for long, whatever became of the handoff.
            if (HeldLayers.Count > 0 && (_frame > _heldFrame + HeldMost() || _handoffId == 0 || main.dfkf != _handoffId)) ShowOwnLayers();
            if (_handoffId == 0 || main.dfkf != _handoffId || !main.currentMapRendered) return;
            if (_handoffLater && _recentredFrame == _frame && _mode != 0 && ByMap.ContainsKey(_handoffId))
            {
                if (HeldLayers.Count == 0) HoldOwnLayers(main);
                if (_trace) TraceMain($"handoff waits a frame, {HeldLayers.Count} layers of the client's map kept out of sight");
                HandoffNote = $"t{_frame}: {HeldLayers.Count} held of " + string.Join(" ", new[] { main.dfkh, main.dfkn }.Where(g => Alive(g)).Select(g => g.name + ":" + g.GetComponentsInChildren<MeshRenderer>(true).Count(x => x.enabled) + " on/" + g.transform.childCount + " children"));
                return;
            }
            // The client orders its new map's decor among the entities in its LateUpdate two or three frames after it
            // shows the map: until then every piece of it has its material's own queue (3002), behind the character
            // and behind the decor of the maps beside it, which came in front of its houses for those frames. The
            // stand-in goes on drawing the map until the client's order is there.
            if (HeldLayers.Count > 0 && _frame <= _heldFrame + OrderWaitMost && !ClientOrdered(main))
            {
                HandoffOrderWaits++;
                if (_trace) TraceMain("handoff waits for the client's order of its map");
                return;
            }
            // The current map's layers the budgeted cull has not ruled yet: the handoff waits for them (a few frames
            // at most), the stand-in drawing the map meanwhile. Shown at once, they were ruled whole in the handoff's
            // frame (cull 8-12 ms on top of the client's own work there, 32-38 ms frames).
            if (_handoffWaitsCut && HeldLayers.Count > 0 && _frame <= _heldFrame + HeldMost() && _cullAgain
                && _centreLeftFrame > _heldFrame && _centreLeft > 0)
            {
                HandoffCutWaits++;
                if (_trace) TraceMain($"handoff waits for the cut of {_centreLeft} layers of the current map");
                return;
            }
            ShowOwnLayers();
            // If the client reused the stand-in's third root for its own map, it is the current map's now: keep it.
            if (OtherRoots.TryGetValue(_handoffId, out var roots))
            {
                string name = "map_" + _handoffId;
                int count = SceneRoots().Count(t => t.name == name);
                if (count <= roots.Count(t => t != null))
                {
                    foreach (var t in roots.Where(t => t != null))
                        for (int i = 0; i < t.childCount; i++) t.GetChild(i).gameObject.SetActive(true);
                    OtherRoots.Remove(_handoffId);
                }
            }
            if (_trace) TraceMain("handoff ends, stand-in of " + _handoffId + " goes");
            if (_keepShadow) MakeShadow(_handoffId); else DestroyExtra(_handoffId);
            _handoffId = 0;
            _ringVersion++;
            _handoffFrame = _frame;
            ThingStandsOnMain();
            HandoffsHeld++;
        }

        private static readonly HashSet<long> Failed = new HashSet<long>();   // maps that never finished loading

        /// <summary>Drops the neighbour being loaded, if any, and lets the shared services reset again.</summary>
        private static void AbortLoad()
        {
            _suppress = false;
            if (_loading == null) return;
            if (!_loading.currentMapRendered) DestroyExtra(_loadingId);
            _loading = null;
        }

        private static void DestroyExtra(long mapId)
        {
            HiddenUnplaced.Remove(mapId);
            EndView(mapId);
            DropKept(mapId);
            if (ByMap.TryGetValue(mapId, out var r) && r != null)
            {
                long td = Clock();
                ForgetCulled(r);
                Spend("drop.forget", td); td = Clock();
                RestorePivots(r);
                Spend("drop.pivots", td); td = Clock();
                ForgetBaked(r);
                Spend("drop.baked", td); td = Clock();
                _culledSignature = 0;
                Frozen.Add(r.Pointer);
                BuryAssets(r);
                Spend("drop.assets", td); td = Clock();
                foreach (var g in new[] { r.dfkh, r.dfkn })
                    if (g != null) Bury(g);
                Bury(r.gameObject);
                Spend("drop.bury", td);
                Placed.Remove(r.Pointer);
                ExtraPtrs.Remove(r.Pointer);
                Extra.RemoveAll(e => e == null || e.Pointer == r.Pointer);
                if (_loading != null && _loading.Pointer == r.Pointer) _loading = null;
            }
            if (OtherRoots.TryGetValue(mapId, out var roots))
                foreach (var t in roots)
                    if (t != null) Bury(t.gameObject);
            OtherRoots.Remove(mapId);
            foreach (var k in SkippedDisplayables.Where(kv => kv.Value == mapId).Select(kv => kv.Key).ToList()) SkippedDisplayables.Remove(k);
            ByMap.Remove(mapId); Wanted.Remove(mapId); ExtraIds.Remove(mapId); CsrSeen.Remove(mapId);
            _ringVersion++;
        }

        /// <summary>
        /// Queues the maps that should be drawn and are not: every cell around the current map, and the two maps
        /// ahead in the walking direction. A cell's map id comes from an adjacent drawn map's neighbour ids.
        /// </summary>
        private static void Discover(MapRenderer main)
        {
            // An instance (an arena, a dungeon room, a duel board) stands at coordinates it shares with many maps
            // (2,859 at 0,0): the maps around those coordinates are not its surroundings. It is drawn alone.
            if (IsInstanceMap(main.dfkf)) { InstanceCentres++; return; }
            var cells = new Dictionary<(int, int), MapRenderer>();
            cells[(0, 0)] = main;
            foreach (var (mapId, r) in ByMap)
                if (r != null && Placed.Contains(r.Pointer) && mapId != _handoffId) cells[CellOf(Wanted[mapId])] = r;
            var taken = new HashSet<(int, int)>(Wanted.Select(w => CellOf(w.Value))) { (0, 0) };

            var targets = new List<(int x, int y)>();
            if (_byView) targets = NeededCells(_loadMargin);      // what the chosen zoom shows, nearest first (Visible.cs)
            else
            {
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        if (dx != 0 || dy != 0) targets.Add((dx, dy));
                if (_loadAhead && Math.Abs(_heading.x) > 40f)
                    for (int dy = -1; dy <= 1; dy++) targets.Add((Math.Sign(_heading.x) * 2, dy));
                if (_loadAhead && Math.Abs(_heading.y) > 40f)
                    for (int dx = -1; dx <= 1; dx++) targets.Add((dx, Math.Sign(_heading.y) * 2));
                // Nearest to the player first.
                var p = _lastPlayer;
                targets = targets.OrderBy(c => Vec.Sq(new Vector2(c.x * MapW, c.y * MapH), p)).ToList();
            }

            foreach (var c in targets)
            {
                if (taken.Contains(c) || Empty.Contains(c)) continue;
                bool known = false, waiting = false;
                var named = new List<long>();
                // The neighbour cell n of c in direction d knows c as its neighbour on the opposite side.
                foreach (var (ddx, ddy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var from = (c.x - ddx, c.y - ddy);
                    if (!cells.TryGetValue(from, out var n)) { waiting |= taken.Contains(from); continue; }
                    var d = (n.dfkd ?? n.dfke)?.mapData;
                    if (d == null) { waiting = true; continue; }
                    known = true;
                    long said = NeighbourOf(n.dfkf, ddx == 1 ? 0 : ddx == -1 ? 4 : ddy == 1 ? 6 : 2,
                        ddx == 1 ? d.rightNeighbourId : ddx == -1 ? d.leftNeighbourId : ddy == 1 ? d.topNeighbourId : d.bottomNeighbourId);
                    TakeBorderNeighbour(n.dfkf, ddx == 1 ? 0 : ddx == -1 ? 4 : ddy == 1 ? 6 : 2, said);
                    if (said > 0 && !named.Contains(said)) named.Add(said);
                }
                if (!known) continue;
                // The sides do not always agree (one names no map, or one that cannot be drawn): any side's map
                // that can be drawn is taken. While another side's map is still loading the cell stays open.
                long id = named.FirstOrDefault(i => i != main.dfkf && !Failed.Contains(i) && !Wanted.ContainsKey(i) && IsOutdoor(i) && !IsInstanceMap(i));
                // Maps that loop (the Sanctuary's monochrome works 238292992-238294016-238295040: each one's right is
                // the next one's left, the last's right the first): the map this cell names stands already, further
                // off. It comes here, nearer: that side of the map was a black hole, and walking into it moved the
                // world by three maps instead of one.
                if (id <= 0 && _moveNearer)
                {
                    // A map still loading only has its place changed (it is put where Wanted says once drawn).
                    long far = named.FirstOrDefault(i => i != main.dfkf && i != _handoffId
                        && Wanted.TryGetValue(i, out var o) && Ring(CellOf(o)) > Ring(c));
                    if (far > 0)
                    {
                        var was = CellOf(Wanted[far]);
                        MoveMap(far, new Vector3(c.x * MapW, c.y * MapH));
                        if (cells.TryGetValue(was, out var mr) && ByMap.TryGetValue(far, out var fr) && ReferenceEquals(mr, fr))
                        { cells.Remove(was); cells[c] = fr; }
                        taken.Remove(was); taken.Add(c);
                        continue;
                    }
                }
                // No passage leads there (a town wall, a cliff): the map that stands at those world coordinates
                // still shows through, or the view has a black hole where the game world goes on.
                if (id <= 0 && !waiting) id = MapAtCell(main.dfkf, c);
                if (id <= 0) { if (!waiting) Empty.Add(c); continue; }
                Wanted[id] = new Vector3(c.x * MapW, c.y * MapH);
                Pending.Enqueue(id);
                taken.Add(c);
                NoteLoad($"wanted {id} cell {c.x},{c.y} (waiting {Pending.Count}, player {_lastPlayer.x:0},{_lastPlayer.y:0} heading {_heading.x:0},{_heading.y:0})");
            }
        }


        internal static bool _moveNearer = true;      // console "movenearer 0" turns it off
        public static int MapsMoved;

        private static int Ring((int x, int y) c) => Math.Max(Math.Abs(c.x), Math.Abs(c.y));

        /// <summary>
        /// A map drawn at one cell is put at another (Discover: a nearer cell names it). What the mod keeps of it in
        /// world places goes with it: its stencil quads and its submeshes' boxes in the gate, as at a recentre; the
        /// rest (cuts, orders, veils) is worked out again as for a map just placed.
        /// </summary>
        private static void MoveMap(long id, Vector3 off)
        {
            var delta = off - Wanted[id];
            Wanted[id] = off;
            if (ByMap.TryGetValue(id, out var r) && r != null && Placed.Contains(r.Pointer))
            {
                Place(r, off);
                if (StencilWriters.TryGetValue(id, out var w))
                    foreach (var go in new[] { w.Go, w.CornerGo, w.FeatherGo, w.BaseGo, w.SeamGo })
                        if (Alive(go)) go.transform.position += delta;
                foreach (var g in Gates.Values)
                {
                    if (g.Map != id) continue;
                    for (int k = 0; k + 3 < g.Box.Length; k += 4)
                    {
                        if (g.Box[k] > g.Box[k + 2]) continue;
                        g.Box[k] += delta.x; g.Box[k + 1] += delta.y; g.Box[k + 2] += delta.x; g.Box[k + 3] += delta.y;
                    }
                    g.AtX = float.NaN;
                }
                SceneryOf(id, r);
            }
            _ringVersion++;
            _culledSignature = 0;
            AlignRoots();
            MapsMoved++;
            var cell = CellOf(off);
            NoteLoad($"moved {id} to cell {cell.x},{cell.y}, nearer");
        }

        /// <summary>
        /// The player's character among the character entities with a positive id (monsters, NPCs and the
        /// neighbours' aliases are negative). The server lists a player's own character first when he comes to a
        /// map, so the first one is his; its id is remembered, because other players stand on the map too and
        /// the client may make his entity again behind theirs.
        /// </summary>
        private static long _playerId;

        /// <summary>
        /// The map past a side of a map (0 right, 2 bottom, 4 left, 6 top). The game's own answer is the map scroll
        /// table (DataCenter MapScrollActionData, the server's MapScrolls); the map data's neighbour ids are only the
        /// client's guess and name maps that do not exist in places (the Sufokia sea bed: 117703178's left says
        /// 117702666, the border leads to 117703180). The guess is kept where the table has no word.
        /// </summary>
        internal static long NeighbourOf(long mapId, int dir, long guess)
        {
            try
            {
                var s = Il2CppCore.DataCenter.DataCenterModule.mapScrollActionsDataRoot?.GetMapScrollActionById(mapId);
                if (s != null)
                {
                    var (exists, id) = dir == 0 ? (s.rightExists, s.rightMapId) : dir == 4 ? (s.leftExists, s.leftMapId)
                                     : dir == 6 ? (s.topExists, s.topMapId) : (s.bottomExists, s.bottomMapId);
                    if (exists && id > 0) return id;
                }
            }
            catch { }
            return guess;
        }
        /// <summary>
        /// The outdoor map at cell <paramref name="c"/> from <paramref name="centre"/> on the same world map, by its
        /// coordinates (DataCenter MapsCoordinateData): for the cells no scroll passage reaches. 0 when none.
        /// </summary>
        private static readonly Dictionary<long, bool> InstanceMaps = new Dictionary<long, bool>();
        public static int InstanceCentres;
        private const int CrowdedCoordinates = 4;    // other outdoor maps of the same world map at the same coordinates

        /// <summary>
        /// A map that shares its coordinates with many outdoor maps of its world map and is not the one the world
        /// map shows there: an instance placed at a convenient spot, not a part of the landscape.
        /// </summary>
        internal static bool IsInstanceMap(long id)
        {
            if (InstanceMaps.TryGetValue(id, out bool known)) return known;
            bool instance = false;
            try
            {
                var infos = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot;
                var at = infos.GetMapInformationById(id);
                if (at != null && !at.hasPriorityOnWorldmap)
                {
                    var coords = Il2CppCore.DataCenter.DataCenterModule.mapsCoordinatesDataRoot?.GetMapsCoordinateByCoords(at.posX, at.posY);
                    int others = 0;
                    if (coords?.mapIds != null)
                        foreach (long other in coords.mapIds)
                        {
                            if (other == id) continue;
                            var info = infos.GetMapInformationById(other);
                            if (info != null && info.worldMap == at.worldMap && ++others >= CrowdedCoordinates) break;
                        }
                    instance = others >= CrowdedCoordinates;
                }
            }
            catch { }
            if (InstanceMaps.Count > 2000) InstanceMaps.Clear();
            return InstanceMaps[id] = instance;
        }

        internal static long MapAtCell(long centre, (int x, int y) c)
        {
            try
            {
                var infos = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot;
                var at = infos.GetMapInformationById(centre);
                if (at == null) return 0;
                var coords = Il2CppCore.DataCenter.DataCenterModule.mapsCoordinatesDataRoot
                    ?.GetMapsCoordinateByCoords(at.posX + c.x, at.posY - c.y);
                if (coords?.mapIds == null) return 0;
                long best = 0;
                foreach (long id in coords.mapIds)
                {
                    if (id == centre || Failed.Contains(id) || Wanted.ContainsKey(id) || !IsOutdoor(id) || IsInstanceMap(id)) continue;
                    var info = infos.GetMapInformationById(id);
                    if (info == null || info.worldMap != at.worldMap) continue;
                    if (best == 0 || info.hasPriorityOnWorldmap) best = id;
                }
                return best;
            }
            catch { return 0; }
        }

        private static int _playerSeen;
        private static Transform Player()
        {
            if (Alive(_player) && Alive(_playerGo) && ActiveInHierarchyOf(_playerGo)) { _playerSeen = _frame; return _player; }
            _player = null;
            // While a stand-in holds the character's place the new one is looked for in every frame: found up to
            // fourteen frames late, it walked beside its own stand-in meanwhile (the character drawn twice).
            if (_frame % 15 != 0 && _standGo == null) return null;
            var entities = GameObject.Find("entities");
            if (entities == null) return null;
            var t = entities.transform;
            Transform first = null;
            long firstId = 0;
            const string prefix = "entity_character_";
            for (int i = 0; i < t.childCount; i++)
            {
                var c = t.GetChild(i);
                if (!c.name.StartsWith(prefix) || !long.TryParse(c.name.Substring(prefix.Length), out var id) || id <= 0) continue;
                if (id == _playerId) { _playerSeen = _frame; _playerGo = c.gameObject; return _player = c; }
                if (first == null) { first = c; firstId = id; }
            }
            // The known one is not there: for a moment (its entity is being made again), or for good (another
            // character was chosen) and then the first listed is taken.
            if (first == null || (_playerId != 0 && _frame < _playerSeen + 300)) return null;
            _playerId = firstId;
            _playerSeen = _frame;
            _playerGo = first != null ? first.gameObject : null;
            return _player = first;
        }

        /// <summary>Runs after the client's camera code: follow the player, pull back only over drawn maps.</summary>
        private static Vector2? _lookAt;
        internal static void CameraTick()
        {
            if (_mode == 0)
            {
                _camOwned = false; _gameCam = null;
                if (_camBefore.HasValue)
                {
                    foreach (var cam in Camera.allCameras.Where(c => c.orthographic)) cam.transform.position = _camBefore.Value;
                    _camBefore = null;
                }
                return;
            }
            try
            {
                if (_indoor)
                {
                    // No world around: the client frames its map, at its own zoom (it does not set it again itself).
                    if (_camOwned) GiveCameraBack();
                    if (_zoomNow >= 0)
                        foreach (var cam in Camera.allCameras.Where(c => c.orthographic)) cam.orthographicSize = ClientZoom;
                    _zoomNow = -1; _camBefore = null;
                    return;
                }
                // The cameras, their transforms and the aspect are kept: each read comes back boxed through the bridge.
                if (_cams == null || _frame - _camsAt >= 60 || _cams.Any(c => !Alive(c)))
                {
                    _cams = Camera.allCameras.Where(c => c.orthographic).ToArray();
                    _camTs = _cams.Select(c => c.transform).ToArray();
                    _camsAt = _frame;
                    if (_cams.Length > 0) _aspect = _cams[0].aspect;
                }
                var cams = _cams;
                if (cams.Length == 0) return;
                if (_zoomNow < 0) _zoomNow = cams[0].orthographicSize;
                if (!_camBefore.HasValue) _camBefore = PositionOf(_camTs[0]);
                // A long frame (a map loading) must not throw the camera: it eases as if the frame were a short one.
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.05f);
                var pl = Player();
                bool hasPlayer = Alive(pl);
                try { SlideTick(pl); } catch (Exception ex) { _slideStart = -1f; SlideErrors++; SlideError = ex.Message; }
                // The character's stand-in walks across the border: the camera follows it as it follows the player.
                if (StandInPlace(out var standAt))
                {
                    var v = Vec.Mul(Vec.Sub(standAt, _lastPlayer), 1f / dt);
                    if (Vec.Sq(v) < 3000f * 3000f) _heading = Vec.Lerp(_heading, v, 1 - Mathf.Exp(-2f * dt));
                    _lastPlayer = standAt;
                    _hopHoldUntil = 0;
                    _holdGlideUntil = _frame + 30;
                    hasPlayer = true;
                }
                else if (hasPlayer)
                {
                    var pos = Vec.Xy(PositionOf(pl));
                    // Right after a map change the player's object still stands where it stood on the map it left,
                    // one whole map away from where it is now: the camera keeps the point it had until the
                    // client has put the object on the new map.
                    bool stale = _frame < _hopHoldUntil && Vec.Sq(pos, _lastPlayer) > 400f * 400f;
                    // The player walks on meanwhile: the camera goes on at the pace it had (for half a second at most)
                    // instead of stopping for a quarter of a second and then catching up in a lurch.
                    if (stale) { CameraHolds++; if (_frame < _holdGlideUntil) _lastPlayer = Vec.Add(_lastPlayer, Vec.Mul(_heading, dt)); }
                    else
                    {
                        var v = Vec.Mul(Vec.Sub(pos, _lastPlayer), 1f / dt);
                        if (Vec.Sq(v) < 3000f * 3000f) _heading = Vec.Lerp(_heading, v, 1 - Mathf.Exp(-2f * dt));
                        _lastPlayer = pos;
                        _hopHoldUntil = 0;
                        _holdGlideUntil = _frame + 30;
                    }
                }
                _camSawPlayer = hasPlayer;
                // Behind the curtain (Curtain.cs) the camera goes straight to the player, at the chosen zoom.
                float k = CurtainCovers ? 1f : 1 - Mathf.Exp(-6f * dt);
                var cpos = _camOwned ? new Vector3(_camAt.x, _camAt.y, PositionOf(_camTs[0]).z) : PositionOf(_camTs[0]);
                if (_trace && _frame <= _camTraceUntil)
                    TraceMain($"camera late: at {V(cpos)} size {cams[0].orthographicSize:0} player {(pl == null ? "none" : V(pl.position))} last {_lastPlayer} hold {_frame < _hopHoldUntil} lookAt {_lookAt.HasValue}");
                var target = _lookAt.HasValue ? new Vector3(_lookAt.Value.x, _lookAt.Value.y, cpos.z)      // console "look": a fixed point
                           : hasPlayer ? new Vector3(_lastPlayer.x, _lastPlayer.y, cpos.z) : cpos;
                var next = Vec.Lerp(cpos, target, k);
                // The zoom is the player's: the wheel sets it and nothing else moves it. Giving way to maps not
                // drawn yet made the camera rise and fall on its own as the neighbours loaded and dropped.
                float want = _zoom;
                _zoomNow = _zoomNow <= 0 || CurtainCovers ? want : Mathf.Lerp(_zoomNow, want, 1 - Mathf.Exp(-8f * dt));
                HideTransition();
                for (int i = 0; i < cams.Length; i++)
                {
                    var ct = _camTs[i];
                    ct.position = new Vector3(next.x, next.y, PositionOf(ct).z);
                    cams[i].orthographicSize = _zoomNow;
                }
                _camAt = next;
                _camOwned = true;
            }
            catch (Exception ex) { if (_frame % 300 == 0) MelonLogger.Warning("[OpenWorld] camera " + ex.Message); }
        }

        // The client fades out for 250 ms before it loads the next map and in for 250 ms after (a tween on the
        // TransitionContainer's sprite), and loads only once the first one ends: the character stood a quarter of
        // a second at every border with nothing to see, the fade being hidden. Walking into a drawn outdoor
        // neighbour, both tweens are completed at once (their callbacks run, so the load starts that frame).
        internal static bool _fastHop = true, _fastFadeIn = true;
        private static int _fastDoneFor = -1, _fadeInDoneFor = -1;
        private static long _changeTo;
        private static bool _changeOurs;
        private static int _ownLoadFrame = -1000;
        private static bool LoadStarted => _ownLoadFrame >= _changeSentFrame;
        public static int FastTransitions;
        private static void FastTransitionTick(Il2CppCore.Rendering.MapRenderer main)
        {
            if (!_fastHop || _mode == 0 || main == null) return;
            if (!_sendPatched) PatchSend();
            if (_frame - _changeSentFrame > 150) return;
            // The client makes its transition sprite anew with the new map: the fade in plays on the new one.
            if (_transition == null || _transition.Any(r => !Alive(r)))
            {
                var go = GameObject.Find("TransitionContainer(Clone)");
                _transition = go == null ? null : go.GetComponentsInChildren<Renderer>(true).ToArray();
                if (_transition == null) return;
                foreach (var r in _transition) if (EnabledOf(r)) r.enabled = false;
            }
            if (!_changeOurs) return;
            // The fade out: the tween that starts once the client asked for the change (jqk); the load waits for it.
            // The client also tweens that sprite while the character walks to the border (every dozen frames, all
            // hidden): those are left alone. The fade in: only once the new map is loaded and centred (completed
            // before the load ended it made the client ask for the actors of map 0 and say it was ready later);
            // the client says it is ready (kmv) when it ends, and the server sends the actors then.
            bool fadeOut = main.dfkf != _changeTo;
            // The fade out is made a few frames after the request (when the server's answer comes): every tween on
            // the sprite is completed from the request until the load has begun.
            if (fadeOut && _fastDoneFor == _changeSentFrame && LoadStarted) return;
            if (fadeOut ? false
                        : !_fastFadeIn || _fadeInDoneFor == _changeSentFrame || _recentredFrame < _changeSentFrame || _frame <= _recentredFrame) return;
            foreach (var r in _transition)
            {
                if (!Alive(r)) continue;
                int n = Il2CppDG.Tweening.DOTween.Complete(r, true);
                if (n <= 0) continue;
                FastTransitions += n;
                if (fadeOut) _fastDoneFor = _changeSentFrame; else _fadeInDoneFor = _changeSentFrame;
                if (_trace) TraceMain($"transition tween completed ({n}, {(fadeOut ? "fade out" : "fade in")})");
            }
        }

        private static bool _sendPatched;
        private static int _changeSentFrame = -1000;
        public static int ChangesSeen;
        private static void PatchSend()
        {
            _sendPatched = true;
            try
            {
                var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(NoteSend)));
                foreach (var m in typeof(Il2Cpp.ecj).GetMethods().Where(m => m.Name == "vrb" && m.GetParameters().Length == 1))
                    _harmony.Patch(m, prefix: prefix);
                Patched.Add("send");
            }
            catch (Exception ex) { Patched.Add("send:" + ex.Message); }
        }

        // The messages sent since the burst log's last row (its "sent" field).
        private static readonly System.Text.StringBuilder _sentThisFrame = new System.Text.StringBuilder();

        /// <summary>The connection service sends a message: a map change request (jqk) is noted by frame.</summary>
        public static void NoteSend(Il2CppGoogle.Protobuf.IMessage __0)
        {
            try
            {
                if (__0 == null) return;
                if (_burstLeft > 0 && _sentThisFrame.Length < 200) _sentThisFrame.Append(__0.TryCast<Il2CppSystem.Object>()?.GetIl2CppType().Name).Append('@').Append(DateTime.Now.ToString("ss.fff")).Append(',');
                if (_trace && _frame - _changeSentFrame < 200) TraceMain($"send {__0.TryCast<Il2CppSystem.Object>()?.GetIl2CppType().Name}, {_frame - _changeSentFrame} frames after the request");
                var change = __0.TryCast<Il2Cpp.jqk>();
                if (change == null) return;
                // The map asked for (one of the request's two numbers; the other is small or zero).
                long asked = Math.Max(change.fupj, change.fupk);
                _changeSentFrame = _frame; _changeTo = asked > 1000000 ? asked : _hopTo; ChangesSeen++;
                if (_probeScreen.HasValue && _probeAtRequest) _probeFrames = new[] { _frame + 1, _frame + 5 };
                // A hop of the mod's toward a drawn outdoor neighbour (the client's own changes keep their fade).
                _changeOurs = _changeTo != 0 && ByMap.ContainsKey(_changeTo) && IsOutdoor(_changeTo);
                if (_changeOurs) StandInSnapshot(Wanted.TryGetValue(_changeTo, out var toward) ? toward : default(Vector3));
                if (_changeOurs) ActorStandsSnapshot(_centerId);
                if (_changeOurs) ThingStandsSnapshot(_changeTo);
                if (_changeOurs) ThingsLeftSnapshot(_centerId);
                if (_trace) TraceMain("map change asked (jqk)");
                FastBurstTrigger();
            }
            catch { }
        }

        // The map change fades to black over a snapshot of the old map (MapTransition): the world is continuous here.
        private static Renderer[] _transition;
        private static Camera[] _cams;
        private static Transform[] _camTs;
        private static int _camsAt;
        private static void HideTransition()
        {
            if (_transition == null || _transition.Any(r => !Alive(r)))
            {
                if (_frame % 60 != 0) return;
                var go = GameObject.Find("TransitionContainer(Clone)");
                if (go == null) return;
                _transition = go.GetComponentsInChildren<Renderer>(true).ToArray();
            }
            foreach (var r in _transition)
                if (EnabledOf(r)) r.enabled = false;
        }
    }
}
