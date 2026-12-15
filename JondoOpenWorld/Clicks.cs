using System;
using System.Linq;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Clicks on a drawn neighbour. The client picks cells only on the current map (oh.oxa assumes its grid at the
    /// origin) and walks only inside it, so the mod walks the way the client does at a border: it asks the border
    /// service for the border cell facing the click (enp.baal), posts the change toward that neighbour (enp.baap:
    /// walk there, then change map), and once the neighbour is the current map it walks to the clicked cell
    /// (RoleplayMovementService eoo.bajr). A target two maps away takes two hops. The border arrows, highlight and
    /// border clicks of the client are off while the panorama is on.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static Vector3? _goal;          // clicked point, in the current map's coordinates
        private static bool _aim;               // the click was on a neighbour's actor: _goal is where it stands
        private static long _hopTo, _hopFrom;
        private static int _hopFrame, _arrivedFrame = -1;
        // Frames after the arrival before the walk goes on (was 20: ~140 ms standing; 2 left the character standing
        // two of the crossing's long frames after its stand-in had walked onto the arrival cell).
        private static int _arriveWait = 0;
        private static Vector2 _hopAt;
        private static float _hopStillSince;
        public static int HopsGivenUp;

        internal static void PatchBorders(HarmonyLib.Harmony h)
        {
            var t = FindType("FrustumShape");
            if (t == null) { Patched.Add("borders: FrustumShape not found"); return; }
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(BordersOff)));
            var hover = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(BorderHoverOff)));
            // The exit always runs: it only takes the highlight down.
            foreach (var name in new[] { "OnMouseEnter", "OnMouseOver", "OnMouseUpAsButton", "OnMouseDown", "OnMouseUp" })
            {
                var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) continue;
                try { h.Patch(m, prefix: name == "OnMouseEnter" || name == "OnMouseOver" ? hover : prefix); Patched.Add("border:" + name); }
                catch (Exception ex) { Patched.Add("border:" + name + ":" + ex.Message); }
            }
        }

        public static bool BordersOff(Il2CppCore.Features.Roleplay.World.Frustum.FrustumShape __instance)
            {
                PatchCalls["BordersOff"] = PatchCalls.TryGetValue("BordersOff", out var pc__) ? pc__ + 1 : 1;
                return _mode == 0 || _indoor || SideOpen(__instance);
            }

        /// <summary>The border's highlight and arrow (pointer over the side): shown only where the side leads to a map
        /// the mod never draws (a cave, a house). Toward an outdoor neighbour still loading they showed the client's
        /// "change map" arrow and a lighter band at the edge of the open view; the click there still works.</summary>
        public static bool BorderHoverOff(Il2CppCore.Features.Roleplay.World.Frustum.FrustumShape __instance)
        {
            PatchCalls["BorderHoverOff"] = PatchCalls.TryGetValue("BorderHoverOff", out var pc__) ? pc__ + 1 : 1;
            return _mode == 0 || _indoor || SideShown(__instance);
        }

        /// <summary>Whether the side's arrow and band are the client's to show: its neighbour is a map the mod never
        /// draws (not outdoors, an instance, or one that failed to load).</summary>
        internal static bool SideShown(Il2CppCore.Features.Roleplay.World.Frustum.FrustumShape shape)
        {
            try
            {
                if (_mode == 0 || _indoor) return true;
                int dir = (int)shape.dxpw;
                if (dir != 0 && dir != 2 && dir != 4 && dir != 6) return false;
                var data = Main() is { } main ? (main.dfkd ?? main.dfke)?.mapData : null;
                if (data == null) return false;
                long id = NeighbourOf(Main().dfkf, dir, (dir == 0 ? data.rightNeighbourId : dir == 4 ? data.leftNeighbourId : dir == 6 ? data.topNeighbourId : data.bottomNeighbourId));
                return id > 0 && (!IsOutdoor(id) || IsInstanceMap(id) || Failed.Contains(id));
            }
            catch { return false; }
        }

        /// <summary>
        /// A border side whose neighbour the mod does not draw (none outdoors, not loaded yet, or a map that is not
        /// outdoors: a cave, the sewers, a house) is left to the client: its arrow, highlight and click change map
        /// the client's way. The shape's side (rc) uses the mod's numbering: 0 right, 2 bottom, 4 left, 6 top; the
        /// corners stay off outdoors.
        /// </summary>
        internal static bool SideOpen(Il2CppCore.Features.Roleplay.World.Frustum.FrustumShape shape)
        {
            try
            {
                if (_mode == 0 || _indoor) return true;
                int dir = (int)shape.dxpw;
                if (dir != 0 && dir != 2 && dir != 4 && dir != 6) return false;
                var data = Main() is { } main ? (main.dfkd ?? main.dfke)?.mapData : null;
                if (data == null) return false;
                long id = NeighbourOf(Main().dfkf, dir, (dir == 0 ? data.rightNeighbourId : dir == 4 ? data.leftNeighbourId : dir == 6 ? data.topNeighbourId : data.bottomNeighbourId));
                return id > 0 && !(ByMap.TryGetValue(id, out var r) && r != null && Placed.Contains(r.Pointer));
            }
            catch { return false; }
        }

        internal static void ClickTick(Il2CppCore.Rendering.MapRenderer main)
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            HoverTick(mouse);
            if (!ReferenceEquals(mouse, null) && mouse.leftButton.wasReleasedThisFrame)
            {
                var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                if (cam != null)
                {
                    var sp = mouse.position.ReadValue();
                    var w = cam.ScreenToWorldPoint(new Vector3(sp.x, sp.y, 0));
                    w.z = 0;
                    var feet = AliasAt(w);                              // a neighbour's actor drawn under the pointer
                    if (feet.HasValue && Il2Cpp.oh.oxa(feet.Value) < 0) { _goal = feet; _aim = true; _hopTo = 0; Hop(main); }
                    else if (Il2Cpp.oh.oxa(w) >= 0) _goal = null;      // the client handles its own map
                    else if (DrawnAt(w)) { _goal = w; _aim = false; _hopTo = 0; Hop(main); }
                }
            }
            if (_goal != null && _hopTo != 0 && main.dfkf != _hopTo) WatchHop(main);
            if (_goal == null || main.dfkf != _hopTo || !main.currentMapRendered) return;
            // Arrived on the hop's map: wait for the character to be shown, then go on.
            if (_arrivedFrame < 0) _arrivedFrame = _frame;
            if (Player() == null || _frame < _arrivedFrame + _arriveWait) return;
            // The client's path and first step cost 7 ms: not in a frame that is long already.
            if (_heavyMs > 0 && _frameEarlyMs > _heavyMs && _frame < _arrivedFrame + _arriveWait + 4) { WalksWaitedHeavy++; return; }
            int cell = Il2Cpp.oh.oxa(_goal.Value);
            // A click on an actor: act on it as a click on it would here, once the map's own actors are shown.
            if (_aim && cell >= 0)
            {
                var acted = ActOn(main, _goal.Value);
                if (acted == null && _frame < _arrivedFrame + 90) return;
                if (acted == true) { _arrivedFrame = -1; _goal = null; _aim = false; return; }
            }
            _arrivedFrame = -1; _aim = false;
            if (cell >= 0)
            {
                var move = Movement();
                if (move != null)
                {
                    move.bajm();
                    move.bajr(Il2CppCore.PathFinding.WorldData.MapPoint.bjgb(cell));
                    _walkOnFrame = _frame;      // a cut that can wait leaves this frame to the client's path
                }
                MelonLogger.Msg($"[OpenWorld] walk to cell {cell} of {main.dfkf}");
                _goal = null;
            }
            else Hop(main);
        }

        // The pointer over a drawn neighbour shows the hand the client shows over the cells of the current map (CursorType.Link):
        // the client sets its own only inside its grid, so the neighbours kept the plain arrow and looked dead.
        private static bool _hoverCursor;

        private static Vector2 _hoverAt, _hoverCam;
        private static int _hoverUntil;

        private static void HoverTick(UnityEngine.InputSystem.Mouse mouse)
        {
            if (ReferenceEquals(mouse, null) || _frame % 3 != 0) return;
            bool want = false, known = false;
            AliasActor under = null;
            Vector3 at = default;
            try
            {
                var sp = mouse.position.ReadValue();
                // The pointer and the camera stood still: the answer has not changed (the lookups below walk
                // every drawn neighbour's actors and maps).
                if (sp.x == _hoverAt.x && sp.y == _hoverAt.y && _camAt.x == _hoverCam.x && _camAt.y == _hoverCam.y && _frame < _hoverUntil) return;
                // An actor under the pointer may walk away from it: looked at again sooner.
                _hoverAt = sp; _hoverCam = _camAt; _hoverUntil = _frame + (_hoverAlias != null ? 9 : 30);
                var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                if (cam != null && !_indoor)
                {
                    var w = cam.ScreenToWorldPoint(new Vector3(sp.x, sp.y, 0));
                    w.z = 0;
                    at = w; known = true;
                    under = AliasUnder(w);
                    want = Il2Cpp.oh.oxa(w) < 0 && (under != null || DrawnAt(w));
                }
            }
            catch { want = false; under = null; }
            SetHoverCursor(want);
            SetHoverAlias(under, at, known);
        }

        internal static void SetHoverCursor(bool on)
        {
            if (on == _hoverCursor) return;
            _hoverCursor = on;
            try
            {
                if (on) Il2CppCore.UILogic.DofusCursor.SetCursor(Il2CppCore.UILogic.CursorLayerEnum.Frustum,
                            Il2CppCore.UILogic.CursorType.Link, Il2CppCore.UILogic.CursorStateEnum.None, null);
                else Il2CppCore.UILogic.DofusCursor.RemoveCursor(Il2CppCore.UILogic.CursorLayerEnum.Frustum, null);
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] cursor: " + ex.Message); }
        }

        /// <summary>The cursor layers the client holds now, top first: console "cursor".</summary>
        internal static string CursorState()
        {
            try
            {
                var layers = Il2CppCore.UILogic.DofusCursor.GetActiveLayers();
                var parts = new System.Collections.Generic.List<string>();
                foreach (var kv in layers) { var c = kv.Value?.GetCursor(); parts.Add($"{kv.Key}:{(c == null ? "-" : c.cursorType + "/" + c.cursorState)}"); }
                return $"hover {_hoverCursor}; layers {string.Join(" ", parts)}";
            }
            catch (Exception ex) { return "cursor: " + ex.Message; }
        }

        /// <summary>
        /// A hop that will not end is forgotten: the client went to some other map, or the character stands still
        /// short of the next map (the walk to the border was refused or cut). The goal would otherwise act at some
        /// later arrival, and the border change would stay armed.
        /// </summary>
        private static void WatchHop(Il2CppCore.Rendering.MapRenderer main)
        {
            bool elsewhere = main.dfkf != _hopFrom;
            var pl = Player();
            if (!elsewhere && Alive(pl))
            {
                var at = Vec.Xy(PositionOf(pl));
                if (Vec.Sq(at, _hopAt) > 0.01f) { _hopAt = at; _hopStillSince = Time.unscaledTime; }
                if (Time.unscaledTime < _hopStillSince + 6f) return;
            }
            else if (!elsewhere) return;
            HopsGivenUp++;
            MelonLogger.Msg($"[OpenWorld] hop toward {_hopTo} given up ({(elsewhere ? "the client is on another map" : "the character stands still")})");
            _goal = null;
            if (!elsewhere) try { Movement()?.bajm(); } catch { }
        }

        private static bool DrawnAt(Vector3 w)
        {
            var c = CellAt(w.x, w.y);
            return ByMap.Any(kv => kv.Value != null && Placed.Contains(kv.Value.Pointer) && CellOf(Wanted[kv.Key]) == c);
        }

        /// <summary>
        /// One map toward the goal, along the shortest chain of drawn maps whose borders can be walked across
        /// (a map edge with no walkable cell that changes map is a wall: the way goes round it).
        /// </summary>
        private static void Hop(Il2CppCore.Rendering.MapRenderer main)
        {
            var g = _goal.Value;
            var border = Border();
            var (dir, next) = FirstStep(main, CellAt(g.x, g.y));
            if (next <= 0 || border == null)
            {
                MelonLogger.Msg($"[OpenWorld] no way on foot from {main.dfkf} to the map at {CellAt(g.x, g.y)}");
                _goal = null; return;
            }
            int cell = BorderCell(main, dir, new Vector2(g.x, g.y));
            if (cell < 0) { MelonLogger.Warning($"[OpenWorld] no border cell toward {next}"); _goal = null; return; }
            HoldModGc();
            border.baap(next, cell);
            _hopTo = next; _hopFrom = main.dfkf; _hopFrame = _frame; _arrivedFrame = -1;
            _hopStillSince = Time.unscaledTime;
            MelonLogger.Msg($"[OpenWorld] hop toward {next} by border cell {cell}");
        }

        private static readonly (int dir, int x, int y)[] Sides = { (0, 1, 0), (4, -1, 0), (6, 0, 1), (2, 0, -1) };

        /// <summary>The first step (direction and map) of the shortest walkable chain of drawn maps to the target cell of the grid.</summary>
        private static (int dir, long next) FirstStep(Il2CppCore.Rendering.MapRenderer main, (int x, int y) target)
        {
            var at = new System.Collections.Generic.Dictionary<(int, int), Il2CppCore.Rendering.MapRenderer> { [(0, 0)] = main };
            foreach (var kv in ByMap)
                if (kv.Value != null && Placed.Contains(kv.Value.Pointer) && Wanted.TryGetValue(kv.Key, out var off)) at[CellOf(off)] = kv.Value;
            var first = new System.Collections.Generic.Dictionary<(int, int), (int dir, long next)> { [(0, 0)] = (-1, 0) };
            var queue = new System.Collections.Generic.Queue<(int x, int y)>();
            queue.Enqueue((0, 0));
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                if (c == target) return first[c];
                var data = (at[c].dfkd ?? at[c].dfke)?.mapData;
                if (data == null) continue;
                foreach (var (dir, dx, dy) in Sides)
                {
                    var n = (c.x + dx, c.y + dy);
                    if (first.ContainsKey(n) || !at.TryGetValue(n, out var there)) continue;
                    long id = NeighbourOf(at[c].dfkf, dir, (dir == 0 ? data.rightNeighbourId : dir == 4 ? data.leftNeighbourId : dir == 6 ? data.topNeighbourId : data.bottomNeighbourId));
                    if (id <= 0 || there.dfkf != id || BorderCell(at[c], dir, default(Vector2)) < 0) continue;
                    first[n] = c == (0, 0) ? (dir, id) : first[c];
                    queue.Enqueue(n);
                }
            }
            return (-1, 0);
        }

        /// <summary>
        /// The walkable cell of the current map's edge nearest to the point, among those that change map that way
        /// (mapChangeData: right 1/2/128, bottom 2/4/8, left 8/16/32, top 32/64/128). The grid is 14 x 40 cells of
        /// 86 x 43, odd rows half a cell to the right.
        /// </summary>
        private static int BorderCell(Il2CppCore.Rendering.MapRenderer main, int dir, Vector2 goal)
        {
            var data = (main.dfkd ?? main.dfke)?.mapData;
            if (data == null || data.cellsData == null) return -1;
            int best = -1, i = -1;
            float bestD = float.MaxValue;
            foreach (var cell in data.cellsData)
            {
                i++;
                if (cell == null || !cell.mov) continue;
                int row = i / 14, col = i % 14, d = (int)cell.mapChangeData;
                bool edge = dir switch
                {
                    0 => col == 13 && (d & (1 | 2 | 128)) != 0,
                    4 => col == 0 && (d & (8 | 16 | 32)) != 0,
                    6 => row <= 1 && (d & (32 | 64 | 128)) != 0,
                    _ => row >= 38 && (d & (2 | 4 | 8)) != 0,
                };
                if (!edge) continue;
                var c = new Vector2(-580.5f + col * 86f + (row % 2) * 43f, 483.75f - row * 21.5f);
                float dist = Vec.Sq(c, goal);
                if (dist < bestD) { bestD = dist; best = i; }
            }
            return best;
        }

        /// <summary>The player's physics as the client's end-of-walk check sees it: is it on the cell?</summary>
        internal static string PhysicsState(int cell)
        {
            try
            {
                var pl = Player();
                if (pl == null) return "no player";
                var ent = pl.GetComponent<Il2CppCore.Rendering.Entity.Entity>();
                if (ent == null) return "no Entity component on " + pl.name;
                var pp = typeof(Il2CppCore.Rendering.Entity.Entity).GetProperties().FirstOrDefault(q => q.PropertyType == typeof(Il2CppCore.Rendering.Entity.Physics.EntityPhysics));
                var ph = pp?.GetValue(ent) as Il2CppCore.Rendering.Entity.Physics.EntityPhysics;
                if (ph == null) return "no physics";
                var sb = new System.Text.StringBuilder($"player at {pl.position.x:0.#},{pl.position.y:0.#} On({cell}) {ph.On(cell, false)} ignoring hitbox {ph.On(cell, true)}");
                foreach (var pr in typeof(Il2CppCore.Rendering.Entity.Physics.EntityPhysics).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    if (pr.PropertyType.IsPrimitive)
                        try { sb.Append($" {pr.Name}={pr.GetValue(ph)}"); } catch { }
                return sb.ToString();
            }
            catch (Exception ex) { return "physics: " + ex.Message; }
        }

        private static Il2Cpp.enp _border;
        private static Il2Cpp.enp Border()
        {
            if (_border != null) return _border;
            var t = FindType("InteractiveCellManager");
            var o = t == null ? null : UnityEngine.Object.FindObjectOfType(Il2CppInterop.Runtime.Il2CppType.From(t));
            if (o == null) return null;
            var icm = Activator.CreateInstance(t, o.Pointer);
            var svc = t.GetProperty("dfak")?.GetValue(icm) as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase;
            return svc == null ? null : _border = new Il2Cpp.enp(svc.Pointer);
        }

        private static Il2Cpp.eoo _move;
        private static Il2Cpp.eoo Movement()
        {
            if (_move != null) return _move;
            var t = FindType("GameCompositor");
            var comp = t == null ? null : UnityEngine.Object.FindObjectOfType(Il2CppInterop.Runtime.Il2CppType.From(t));
            if (comp == null) return null;
            var ptr = comp.Pointer;
            var gc = Activator.CreateInstance(t, ptr);
            var dict = t.GetProperty("dxnx")?.GetValue(gc);
            if (dict == null) return null;
            var values = dict.GetType().GetProperty("Values").GetValue(dict);
            var en = values.GetType().GetMethod("GetEnumerator").Invoke(values, null);
            var moveNext = en.GetType().GetMethod("MoveNext");
            var current = en.GetType().GetProperty("Current");
            while ((bool)moveNext.Invoke(en, null))
            {
                var v = current.GetValue(en) as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase;
                if (v != null && v.Cast<Il2CppSystem.Object>().GetIl2CppType().Name == "eoo")
                    return _move = new Il2Cpp.eoo(v.Pointer);
            }
            return null;
        }
    }
}
