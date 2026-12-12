using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// The playable pilot. F9 alone turns it off and on; Ctrl+F9 cycles: off -> panorama (the 8 real neighbours drawn around the
    /// current map, camera pulled back) -> wider -> off. On every map change the ring is rebuilt
    /// around the new map. Neighbours come from the maps' own data (ClientMapData.*NeighbourId).
    /// </summary>
    public partial class OpenWorldMod
    {
        private const float MapW = 1204f, MapH = 860f;          // 14 cells of 86, 20 rows of 43
        private static readonly float[] Zooms = { 0f, 900f, 1350f };
        private const float ClientZoom = 500f;      // the client's own camera size, the same on every map
        private static int _mode;
        private static long _centerId;
        private static readonly Dictionary<long, Vector3> Wanted = new Dictionary<long, Vector3>();
        private static readonly Dictionary<long, MapRenderer> ByMap = new Dictionary<long, MapRenderer>();
        private static readonly HashSet<IntPtr> Placed = new HashSet<IntPtr>();
        private static readonly List<Renderer> HiddenMasks = new List<Renderer>();
        private static readonly HashSet<IntPtr> ExtraPtrs = new HashSet<IntPtr>();
        // One load at a time: several LoadMap at once fail in PreloadMetaData.
        private static readonly Queue<long> Pending = new Queue<long>();
        private static MapRenderer _loading;
        private static long _loadingId;
        private static int _loadStep, _loadFrame, _settledFrame;
        private static long _loadStarted;
        private const double LoadTimeoutMs = 15000;
        internal static readonly List<string> FailNotes = new List<string>();
        private static readonly Dictionary<long, int> FailedAt = new Dictionary<long, int>();
        private static readonly Dictionary<long, int> FailCount = new Dictionary<long, int>();

        /// <summary>A map that failed to load is asked for again after a while (about 30 s), three times at most.</summary>
        private static void RetryFailed()
        {
            if (Failed.Count == 0) return;
            foreach (var id in Failed.ToList())
                if (FailedAt.TryGetValue(id, out int at) && _frame - at > 4500 && FailCount.TryGetValue(id, out int n) && n < 3)
                { Failed.Remove(id); FailedAt.Remove(id); }
        }
        private static long _settledId;
        private static bool _settledOnce;
        private static int _ownSeenFrame = -1;   // the first frame the current map registered a thing of its own

        // What the player chose last, kept between runs (UserData/MelonPreferences.cfg, [JondoOpenWorld]):
        // Mode 0 is the game as it is, 1 and 2 the open world at two zooms; LiveActors asks the server for the
        // neighbours' monsters, NPCs and players.
        private static MelonPreferences_Entry<int> _modePref;
        private static MelonPreferences_Entry<bool> _liveActorsPref;
        private static MelonPreferences_Entry<bool> _wholePref;
        private static MelonPreferences_Entry<string> _toggleKeyPref;
        private static string _toggleKey = "F9";
        private static int _lastOnMode = 1;      // the mode the single key turns back on

        private static void LoadPreferences()
        {
            try
            {
                var category = MelonPreferences.CreateCategory("JondoOpenWorld");
                _modePref = category.CreateEntry("Mode", 1, "Mode", "0 = off (the game as it is), 1 = open world, 2 = open world, farther zoom. F9 alone turns it off and on in game, Ctrl+F9 goes through the modes. The server sends this mod only when its owner turns the open world on.");
                _liveActorsPref = category.CreateEntry("LiveActors", true, "LiveActors", "Show the monsters, NPCs and players of the maps around (needs a Jondo server).");
                _wholePref = category.CreateEntry("WholeBuildings", false, "WholeBuildings", "Draw tall buildings whole even where they cover the ground of the map above. Ctrl+F11 in game.");
                _toggleKeyPref = category.CreateEntry("ToggleKey", "F9", "ToggleKey", "The single key that turns the open world off and on in game: F1 to F12, Pause, ScrollLock or Insert.");
                _toggleKey = (_toggleKeyPref.Value ?? "F9").Trim().ToUpperInvariant();
                _liveActors = _liveActorsPref.Value;
                _cropTall = !_wholePref.Value;
                int mode = _modePref.Value;
                if (mode > 0 && mode < Zooms.Length) { _mode = mode; _zoom = Zooms[mode]; _lastOnMode = mode; }
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] preferences: " + ex.Message); }
        }

        private static void SavePreferences()
        {
            try
            {
                if (_modePref == null) return;
                if (_modePref.Value == _mode && _liveActorsPref.Value == _liveActors && _wholePref.Value == !_cropTall) return;
                _modePref.Value = _mode;
                _liveActorsPref.Value = _liveActors;
                _wholePref.Value = !_cropTall;
                MelonPreferences.Save();
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] preferences: " + ex.Message); }
        }

        internal static void SetMode(int mode)
        {
            _mode = mode;
            if (mode > 0) _lastOnMode = mode;
            if (mode == 0) SetHoverCursor(false);
            SavePreferences();
            _zoom = Zooms[_mode];
            _zoomNow = 0;
            _culledSignature = 0;
            MelonLogger.Msg($"[OpenWorld] mode {_mode}");
            if (_mode == 0)
            {
                ShowCentreParticles();
                ClearExtras();
                DropParked("mode off");
                ShowMasks();
                foreach (var cam in Camera.allCameras.Where(c => c.orthographic)) cam.orthographicSize = ClientZoom;
            }
            else _centerId = 0;   // rebuild around the current map
        }

        /// <summary>Ctrl+F9 (which 0) changes the mode, Ctrl+F10 (which 1) turns the neighbours' actors on and off,
        /// Ctrl+F11 (which 2) draws tall buildings whole or ended at their map; the toggle key alone (which 3, F9 unless
        /// the preferences name another) turns the open world off and back on.</summary>
        // Any keyboard: the harness swaps in a virtual one as Keyboard.current, the player has their own. The list
        // is kept (every read through the bridge leaves a box in the game's heap) and the keys are looked at only
        // while Ctrl is down.
        private static UnityEngine.InputSystem.Keyboard[] _keyboards;
        private static int _keyboardsAt = -1000, _hotkeysAt = -1;
        private static readonly bool[] _hotkeys = new bool[4];
        private static bool HotkeyPressed(int which = 0)
        {
            if (_hotkeysAt != _frame)
            {
                _hotkeysAt = _frame;
                _hotkeys[0] = _hotkeys[1] = _hotkeys[2] = _hotkeys[3] = false;
                if (_keyboards == null || _frame - _keyboardsAt >= 120)
                {
                    var found = new List<UnityEngine.InputSystem.Keyboard>();
                    foreach (var device in UnityEngine.InputSystem.InputSystem.devices)
                    {
                        var kb = device.TryCast<UnityEngine.InputSystem.Keyboard>();
                        if (kb != null) found.Add(kb);
                    }
                    _keyboards = found.ToArray();
                    _keyboardsAt = _frame;
                }
                foreach (var kb in _keyboards)
                {
                    try
                    {
                        // A function key types nothing: alone, it does not fire while the player writes in the chat.
                        if (!kb.ctrlKey.isPressed && !kb.altKey.isPressed && !kb.shiftKey.isPressed)
                            _hotkeys[3] |= ToggleKeyOf(kb)?.wasPressedThisFrame ?? false;
                        if (!kb.ctrlKey.isPressed) continue;
                        _hotkeys[0] |= kb.f9Key.wasPressedThisFrame;
                        _hotkeys[1] |= kb.f10Key.wasPressedThisFrame;
                        _hotkeys[2] |= kb.f11Key.wasPressedThisFrame;
                    }
                    catch { _keyboards = null; }
                }
            }
            return _hotkeys[which];
        }

        private static UnityEngine.InputSystem.Controls.KeyControl ToggleKeyOf(UnityEngine.InputSystem.Keyboard kb) => _toggleKey switch
        {
            "F1" => kb.f1Key, "F2" => kb.f2Key, "F3" => kb.f3Key, "F4" => kb.f4Key, "F5" => kb.f5Key, "F6" => kb.f6Key,
            "F7" => kb.f7Key, "F8" => kb.f8Key, "F10" => kb.f10Key, "F11" => kb.f11Key, "F12" => kb.f12Key,
            "PAUSE" => kb.pauseKey, "SCROLLLOCK" => kb.scrollLockKey, "INSERT" => kb.insertKey,
            _ => kb.f9Key,
        };

        internal static void SetLiveActors(bool on)
        {
            _liveActors = on;
            if (!on) EndAllViews(); else _viewCentre = 0;     // ask again for every drawn neighbour
            MelonLogger.Msg($"[OpenWorld] live actors {on}");
            SavePreferences();
        }

        private static bool _indoor;
        private static long _indoorId;

        // A fight is played with the client's own view, as indoors: on a board of its own the map is not outdoors
        // anyway, but a fight on the very map the player stands on must not keep the world around it either. The
        // client makes a "fightEntities" root for the fighters when a fight (played or watched) starts and
        // switches it off (or destroys it) at the end.
        private static bool _fightNow;
        private static GameObject _fightRoot;
        public static int FightsSeen;
        private static bool InFightNow()
        {
            if (_fightRoot != null)
            {
                if (Alive(_fightRoot) && ActiveInHierarchyOf(_fightRoot)) return true;
                _fightRoot = null;
                return false;      // looked for again 20 frames on (Find sees active objects only)
            }
            if (_frame % 20 != 3) return false;
            long t0 = Clock();
            _fightRoot = GameObject.Find("fightEntities");
            Spend("fight.find", t0);
            return _fightRoot != null;
        }

        /// <summary>The world goes as a fight starts, the client framing its map as without the mod, and is built
        /// again round the map the player stands on once it ends.</summary>
        private static void FightTick()
        {
            bool fight = InFightNow();
            if (fight == _fightNow) return;
            _fightNow = fight;
            if (fight)
            {
                FightsSeen++;
                ClearExtras();
                ShowMasks();
                GiveCameraBack();
                _zoomNow = -1; _camBefore = null;
                foreach (var cam in Camera.allCameras.Where(c => c.orthographic)) cam.orthographicSize = ClientZoom;
                _indoor = true; _aloneChecked = true;
            }
            else { _indoorId = 0; _centerId = 0; }
            MelonLogger.Msg($"[OpenWorld] fight {(fight ? "starts: the client's own view" : "ends: the world comes back")}");
        }
        private static bool _aloneChecked;
        private static bool _tracedRendered;
        private static string _tracedStandIn = "";
        // Debugging (console "probechange sx sy"): what covers a screen point just before, just after and a while
        // after the next centre change, logged.
        internal static Vector2? _probeScreen;
        private static int[] _probeFrames = new int[0];
        internal static bool _probeAtRequest;     // console "probechange sx sy req": a few frames after the request too
        private static void ProbeTick()
        {
            if (!_probeScreen.HasValue || Array.IndexOf(_probeFrames, _frame) < 0) return;
            var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
            if (cam == null) return;
            var w = cam.ScreenToWorldPoint(new Vector3(_probeScreen.Value.x, _probeScreen.Value.y, 0));
            var sb = new System.Text.StringBuilder();
            PiecesAt(new[] { "at", w.x.ToString(System.Globalization.CultureInfo.InvariantCulture), w.y.ToString(System.Globalization.CultureInfo.InvariantCulture), "40" }, sb);
            // Where every drawn map stands, and whether it has its place.
            foreach (var (pid, pr) in ByMap)
            {
                if (pr == null) { sb.AppendLine($"  {pid}: no renderer"); continue; }
                var root = pr.dfkh;
                Wanted.TryGetValue(pid, out var woff);
                sb.AppendLine($"  {pid}: placed {Placed.Contains(pr.Pointer)} wanted at {woff.x:0},{woff.y:0} root {(root == null ? "none" : root.name + " at " + root.transform.position.x.ToString("0") + "," + root.transform.position.y.ToString("0") + (root.activeSelf ? "" : " (off)"))}");
            }
            MelonLogger.Msg($"[OpenWorld] probe t{_frame} at ({w.x:0},{w.y:0}) centre {_centerId} ghost {(_ghost != null)}:" + Environment.NewLine + sb);
            if (_probeFrames.Length > 1 && _frame == _probeFrames[_probeFrames.Length - 1]) _probeScreen = null;
        }

        private static readonly HashSet<string> TickFailuresSeen = new HashSet<string>();
        internal static void PanoramaTick()
        {
            try
            {
                long t7 = Clock();
                ProbeTick();
                if (HotkeyPressed()) SetMode((_mode + 1) % 3);
                else if (HotkeyPressed(3)) SetMode(_mode == 0 ? _lastOnMode : 0);
                if (HotkeyPressed(1)) SetLiveActors(!_liveActors);
                if (HotkeyPressed(2)) SetCropTall(!_cropTall);
                if (_mode == 0) return;
                var main = Main();
                if (main == null) return;
                long id = main.dfkf;
                if (WorldHeld(main, id)) return;
                FightTick();
                if (id != _indoorId && !_fightNow)
                {
                    // A map that is not outdoors (sewers, houses, dungeons) has no world around it: the client's
                    // own camera, border arrows, border clicks, masks and fade work there as without the mod.
                    // A dungeon's rooms can be flagged outdoors (Koolich's lair): they share their coordinates with
                    // other maps, which is how an instance map is told apart.
                    _indoorId = id; _indoor = !IsOutdoor(id) || IsInstanceMap(id); _aloneChecked = _indoor;
                    if (_indoor) ShowMasks();
                }
                if (!_aloneChecked && main.currentMapRendered && (main.dfkd ?? main.dfke)?.mapData is { } md)
                {
                    // An outdoor map with no side leading to another outdoor map (the abyssal base's rooms, an island
                    // of one map) has no world around it either.
                    _aloneChecked = true;
                    bool alone = true;
                    foreach (var dir in new[] { 0, 2, 4, 6 })
                    {
                        long n = NeighbourOf(id, dir, dir == 0 ? md.rightNeighbourId : dir == 4 ? md.leftNeighbourId : dir == 6 ? md.topNeighbourId : md.bottomNeighbourId);
                        TakeBorderNeighbour(id, dir, n);
                        if (n > 0 && IsOutdoor(n) && !IsInstanceMap(n)) { alone = false; break; }
                    }
                    if (alone) { _indoor = true; ShowMasks(); MelonLogger.Msg($"[OpenWorld] {id} has no outdoor neighbour: the client's own view"); }
                }
                if (_trace && main.currentMapRendered != _tracedRendered)
                { _tracedRendered = main.currentMapRendered; TraceMain("rendered -> " + _tracedRendered); }
                if (_trace)
                {
                    string st = _handoffId != 0 && ByMap.TryGetValue(_handoffId, out var standIn) ? "stand-in " + _handoffId + " " + RootState(standIn)
                              : _shadow != null ? "shadow " + _shadowId + " " + RootState(_shadow) : "";
                    if (st != _tracedStandIn) { _tracedStandIn = st; TraceMain(st == "" ? "no stand-in or shadow" : st); }
                }
                Spend("head", t7);
                long t8 = Clock();
                if (id != _centerId)
                {
                    if (_trace) TraceMain("centre changes to " + id);
                    if (_probeScreen.HasValue) _probeFrames = new[] { _frame, _frame + 2, _frame + 20 };
                    long ta = Clock();
                    SettleStart(id);
                    _ownSeenFrame = -1;
                    AbortLoad();      // the client's own load must reset its services
                    Spend("centre.abort", ta);
                    ExtraIds.Remove(id); CsrSeen.Remove(id);
                    if (_centerId != 0 && Wanted.TryGetValue(id, out var shift) && IsOutdoor(id)) Recentre(id, shift);
                    else
                    {
                        // Every neighbour is dropped and the world is built again: seen as a jump. Logged with why.
                        if (_centerId != 0)
                            MelonLogger.Msg($"[OpenWorld] centre drop {_centerId} -> {id}: " +
                                            $"{(Wanted.ContainsKey(id) ? "wanted" : "not among the " + Wanted.Count + " maps wanted")}, {(IsOutdoor(id) ? "outdoor" : "indoor")}");
                        ClearExtras(); GiveCameraBack();
                    }
                    _centerId = id;
                    ParkedArrive(id);
                }
                Spend("centre", t8);
                if (!main.currentMapRendered) return;
                long t9 = Clock();
                GhostTick();
                FinishHandoff(main);
                Spend("handoff", t9);
                t9 = Clock();
                ClickTick(main);
                Spend("click", t9);
                if (_indoor) return;
                // The current map registers its own interactives when the server's word on it is handled, a frame
                // or two after it renders, and its actors right after; a neighbour's load starting before that would
                // have them taken for the neighbour's. Settled three frames after the first of them is seen (console
                // "settle"), and in any case 45 frames after the render: counting frames alone made the world
                // wait 0.3 s at 165 fps and 1.5 s at 30 before the first neighbour was even asked for.
                if (_settledId != id) { _settledId = id; _settledFrame = _frame; _settledOnce = false; SettleSaw("rendered"); }
                bool settled = _frame > _settledFrame + 45
                               || (_ownSeenFrame >= _settledFrame && _frame >= _settledFrame + 3 && _frame >= _ownSeenFrame + 3);
                bool justSettled = settled && !_settledOnce;
                if (settled) _settledOnce = true;
                long t1 = Clock();
                long td = Clock();
                if (settled && (justSettled || _frame % 15 == 0) && _handoffId == 0) { RetryFailed(); Discover(main); }
                Spend("loads.discover", td); td = Clock();
                if (settled && _frame % 30 == 7) PruneByView();
                Spend("loads.prune", td);
                bool held = OwnLoadPending();
                if ((settled || _loading != null) && !held) PumpLoads(main);
                if (settled) LoadOwnShadow(id);
                PreGhostTick(main, settled);
                Spend("loads", t1);
                t9 = Clock();
                ViewTick(main, settled);
                Spend("view", t9);
                t9 = Clock();
                HideUnplaced();
                Spend("unplaced", t9);
                foreach (var (mapId, r) in ByMap.ToList())
                    if (!held && Alive(r) && !Placed.Contains(r.Pointer) && r.currentMapRendered && SolidityAsked(r))
                    {
                        PlaceAsked.Remove(r.Pointer);
                        PlaceNow(main, mapId, r);
                        if (mapId == id) { MakeShadow(id); OwnShadowsMade++; }    // the copy of the current map waits for the player to leave
                    }
                t9 = Clock();
                PlaceLateObjects();
                Spend("lateobjects", t9);
                // At once: a map placed or dropped in this frame is never drawn with the old rules.
                t9 = Clock();
                AlphaTick();
                Spend("alpha", t9);
                CullIfChanged(main);
                if (_sceneryPending) { long ts = Clock(); Scenery(main); OverlayOrders(); Spend("scenery.later", ts); }
                t9 = Clock();
                if (_frame % 30 == 0) { HideMasks(); AlignRoots(); ExpireCsr(); }
                // The new map's particles come a few frames after its load: its far clouds drew over the ground
                // until the next pass (Pandala's islands), so they are looked for every few frames after a step.
                else if (_recentredFrame > 0 && _frame - _recentredFrame < 40 && (_frame - _recentredFrame < 8 || _frame % 3 == 0)) AlignRoots();
                if (_frame % 600 == 0) ForgetMoved();
                SweepBakedSlice();
                WheelZoom();
                Spend("upkeep", t9);
            }
            catch (Exception ex)
            {
                // Where it broke, the first time each kind of failure is met (the message alone named no place).
                string where = TickFailuresSeen.Add(ex.GetType().Name + ex.Message) ? " after " + _lastSpent + " at " + ex.StackTrace : "";
                MelonLogger.Warning("[OpenWorld] " + ex.Message + where);
            }
        }

        // A loaded map is drawn once the solidity of its pictures is read. The rules tell a light or a shade (faint:
        // hidden, or faded out before the next map) from a house by it, and the read comes back from the graphics
        // card some frames later: placed at once, a map showed its lights and shades whole meanwhile, a pale veil
        // and a dark box with straight edges over the houses for three frames. Its pictures are asked for when it
        // has rendered, and it waits (hidden, as while it loads) until they are in: a dozen frames at most.
        private static readonly Dictionary<IntPtr, int> PlaceAsked = new Dictionary<IntPtr, int>();
        public static int PlacesHeld;

        private static bool SolidityAsked(MapRenderer r)
        {
            if (PlaceAsked.TryGetValue(r.Pointer, out int at))
            {
                if (AlphaPending.Count == 0 || _frame - at > 12) return true;
                PlacesHeld++;
                return false;
            }
            PlaceAsked[r.Pointer] = _frame;
            if (PlaceAsked.Count > 64) PlaceAsked.Clear();
            try
            {
                foreach (var g in new[] { r.dfkh, r.dfkn })
                {
                    if (g == null) continue;
                    foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(true))
                        foreach (var m in mr.sharedMaterials)
                        {
                            if (m == null || !m.HasProperty("_MainTex")) continue;
                            var tex = m.mainTexture;
                            if (tex != null) AlphaMap(tex);       // asked for when it is not known yet
                        }
                }
            }
            catch { }
            if (AlphaPending.Count == 0) return true;
            PlacesHeld++;
            return false;
        }

        private static void PlaceNow(MapRenderer main, long mapId, MapRenderer r)
        {
            long t2 = Clock();
            SplitByCell(mapId, r);
            Spend("place.split", t2); t2 = Clock();
            Place(r, Wanted[mapId]);
            Placed.Add(r.Pointer);
            _ringVersion++;
            { var cell = CellOf(Wanted[mapId]); NoteLoad($"drawn {mapId} cell {cell.x},{cell.y}"); }
            long t3 = Clock();
            AlignRoots();
            Spend("place.roots", t3);
            t3 = Clock();
            SceneryOf(mapId, r);          // the maps placed before keep theirs: nothing of them moved
            if (main != null && main.dfkh != null) SetDepth(main, 0, _depthByRow);
            Spend("place.scenery", t3);
            // Placed and cut in one frame, a neighbour took 20-27 ms: it stays out of sight this frame and comes
            // in with its cut in the next one (the picture holds as it was meanwhile).
            if (_placeThenCut) { ShowLater.Add(mapId); _placedFrame = _frame; }
            else ShowPlaced(mapId);
            Spend("place", t2);
        }

        internal static bool _placeThenCut = true;
        private static int _placedFrame = -1;
        private static readonly List<long> ShowLater = new List<long>();
        /// <summary>The maps placed in an earlier frame come into sight, as the cut that takes them in runs.</summary>
        private static void ShowPlacedLater()
        {
            if (ShowLater.Count == 0) return;
            foreach (var m in ShowLater)
            {
                ShowPlaced(m);
                // The copy of the map left comes in as its ghost goes, in one frame: drawn together for three
                // frames, every light and shade of the map was drawn twice (a pale veil over some houses, a dark
                // box with straight edges over others, a second after each map change).
                if (m == _ghostId && _ghost != null)
                {
                    GhostSwaps++;
                    if (_trace) TraceMain($"ghost of {m} goes as the map's copy comes into sight");
                    DropGhost();
                }
            }
            ShowLater.Clear();
        }

        private static readonly Dictionary<long, List<Renderer>> HiddenUnplaced = new Dictionary<long, List<Renderer>>();
        public static int UnplacedHidden;

        /// <summary>
        /// A neighbour is built at the origin, over the current map, and stays there for some frames before it
        /// counts as rendered and is put in its place. Until then nothing of it is drawn. Called after every step
        /// of a neighbour's load and at every tick.
        /// </summary>
        internal static void HideUnplaced()
        {
            if (_mode == 0 || ByMap.Count == 0) return;
            Dictionary<string, long> waiting = null;
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || Placed.Contains(r.Pointer)) continue;
                if (mapId == _centerId)
                {
                    // A copy of the current map itself (its shadow being made): its roots share their name with the
                    // client's own, so only the copy's two are kept from being drawn.
                    if (!ExtraPtrs.Contains(r.Pointer)) continue;
                    if (!HiddenUnplaced.TryGetValue(mapId, out var own)) HiddenUnplaced[mapId] = own = new List<Renderer>();
                    foreach (var g in new[] { r.dfkh, r.dfkn })
                        if (g != null)
                            foreach (var rend in g.GetComponentsInChildren<Renderer>(true))
                                if (!rend.forceRenderingOff) { rend.forceRenderingOff = true; own.Add(rend); UnplacedHidden++; }
                    continue;
                }
                if (mapId != _mainTarget) (waiting ??= new Dictionary<string, long>())["map_" + mapId] = mapId;
            }
            if (waiting == null) return;
            try
            {
                var main = Main();
                IntPtr own1 = main != null && main.dfkh != null ? main.dfkh.transform.Pointer : IntPtr.Zero;
                IntPtr own2 = main != null && main.dfkn != null ? main.dfkn.transform.Pointer : IntPtr.Zero;
                foreach (var t in SceneRoots())
                {
                    if (!waiting.TryGetValue(t.name, out long id) || t.Pointer == own1 || t.Pointer == own2) continue;
                    if (!HiddenUnplaced.TryGetValue(id, out var list)) HiddenUnplaced[id] = list = new List<Renderer>();
                    foreach (var rend in t.GetComponentsInChildren<Renderer>(true))
                        if (!rend.forceRenderingOff) { rend.forceRenderingOff = true; list.Add(rend); UnplacedHidden++; }
                }
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] hide unplaced: " + ex.Message); }
        }

        /// <summary>The map has its place (or is dropped): what was kept from being drawn is drawn again.</summary>
        private static void ShowPlaced(long mapId)
        {
            if (!HiddenUnplaced.TryGetValue(mapId, out var list)) return;
            foreach (var rend in list)
                if (rend != null) rend.forceRenderingOff = false;
            HiddenUnplaced.Remove(mapId);
        }

        private static void Queue(MapRenderer main, int mapId, Vector3 offset)
        {
            if (mapId <= 0 || mapId == _centerId || Wanted.ContainsKey(mapId) || !IsOutdoor(mapId)) return;
            Wanted[mapId] = offset;
            Pending.Enqueue(mapId);
        }

        /// <summary>
        /// Maps the client flags indoors that a map's border leads to on foot, one cell on in the same world map
        /// (Sidimote's 172758533 right of 172758021): part of the world around, drawn and walked into like the
        /// outdoor ones. A house, a mine or a dungeon is reached through a door, never by a border.
        /// </summary>
        internal static readonly HashSet<long> BorderReached = new HashSet<long>();

        /// <summary>Takes <paramref name="id"/>, named by <paramref name="from"/>'s side <paramref name="dir"/>, as
        /// reached on foot when it stands one cell that way on the same world map.</summary>
        internal static void TakeBorderNeighbour(long from, int dir, long id)
        {
            if (id <= 0 || BorderReached.Contains(id) || !IsOutdoor(from)) return;
            try
            {
                var infos = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot;
                var to = infos.GetMapInformationById(id);
                var at = infos.GetMapInformationById(from);
                if (to == null || at == null || to.worldMap != at.worldMap) return;
                if ((Convert.ToInt64(to.m_flags) & 2097152) != 0) return;       // outdoors already
                int dx = dir == 0 ? 1 : dir == 4 ? -1 : 0, dy = dir == 2 ? 1 : dir == 6 ? -1 : 0;
                if (to.posX != at.posX + dx || to.posY != at.posY + dy) return;
                BorderReached.Add(id);
                if (IsInstanceMap(id)) { BorderReached.Remove(id); return; }
                MelonLogger.Msg($"[OpenWorld] {id} is flagged indoors but {from}'s border leads there: drawn as the world around");
            }
            catch { }
        }

        internal static bool IsOutdoor(long mapId)
        {
            if (BorderReached.Contains(mapId)) return true;
            try
            {
                var info = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(mapId);
                return info != null && (Convert.ToInt64(info.m_flags) & 2097152) != 0;   // MapInformationFlags.Outdoor
            }
            catch { return false; }
        }

        /// <summary>
        /// Frame N: the renderer is made; N+1 (Unity runs a new script's Start before the next frame's updates):
        /// preload and load; then wait for it, and make the next one in the frame it is drawn. A map took 10
        /// frames of which two were waits (N+2, and the next renderer a frame after the last was drawn): 8 now.
        /// One map at a time all the same: a load's steps cost 3-11 ms each, two at once would stack them.
        /// </summary>
        private static void PumpLoads(MapRenderer main)
        {
            if (_loading != null && _loadStep == 1 && _loading.currentMapRendered) { _loading = null; _suppress = false; }
            if (_loading == null)
            {
                if (Pending.Count == 0) return;
                long tm = Clock();
                _loadingId = Pending.Dequeue();
                NoteLoad($"load of {_loadingId} begins");
                var go = new GameObject($"OpenWorld Map Renderer {_loadingId}");
                _loading = go.AddComponent<MapRenderer>();
                Frozen.Remove(_loading.Pointer);      // an address can come back after a dropped map is collected
                _loading.qcu(main.dfjh, main.dfji, main.dfjj, main.dfjk, main.dfjl, main.dfjn, main.dfjo, main.dfjp, main.dfjq,
                             main.dfjr, main.dfjt, main.dfjy, main.dfjs, main.dfjz, main.dfka, main.dfju, main.dfjx, main.dfjv,
                             main.dfjw, main.dfkb, main.dfjm);
                Extra.Add(_loading);
                ExtraPtrs.Add(_loading.Pointer);
                ByMap[_loadingId] = _loading;
                PatchResets(main, new System.Text.StringBuilder());
                _loadStep = 0; _loadFrame = _frame;
                Spend("loads.make", tm);
                return;
            }
            if (_loadStep == 0 && _frame >= _loadFrame + 1)
            {
                long ts = Clock();
                _clientHeavyFrame = _frame;     // the client's preload runs in this frame: the cut waits for the next
                _loading.qdg(_loadingId);
                Spend("loads.preload", ts); ts = Clock();
                ExtraIds.Add(_loadingId);
                // The shared services' resets run later in the load coroutine: skipped until the neighbour is drawn.
                _suppress = true; _suppressUntil = int.MaxValue;
                _loading.qdh(_loadingId);
                Spend("loads.start", ts);
                _loadStep = 1; _loadFrame = _frame; _loadStarted = Clock();
                return;
            }
            // Given up after a time, not a count of frames: 600 frames were 4 s at 150 fps, and a map dropped
            // then was never asked for again (a hole in the world for the rest of the session). It is asked
            // again a while later (Failed holds it out for a time), and given up for good after a few tries.
            if (_loadStep == 1 && _frame > _loadFrame + 600 && MsSince(_loadStarted) > LoadTimeoutMs)
            {
                string note = $"{_loadingId} after {MsSince(_loadStarted) / 1000:0.0} s, {_frame - _loadFrame} frames ({StepsNote(_loading.Pointer)})";
                MelonLogger.Warning($"[OpenWorld] map {note}: dropped");
                FailNotes.Add(note); if (FailNotes.Count > 8) FailNotes.RemoveAt(0);
                Failed.Add(_loadingId);
                FailedAt[_loadingId] = _frame;
                FailCount[_loadingId] = FailCount.TryGetValue(_loadingId, out var fc) ? fc + 1 : 1;
                AbortLoad();
            }
        }

        internal static MapRenderer CreateExtra(MapRenderer main, long mapId)
        {
            var go = new GameObject($"OpenWorld Map Renderer {mapId}");
            var r = go.AddComponent<MapRenderer>();
            Frozen.Remove(r.Pointer);
            r.qcu(main.dfjh, main.dfji, main.dfjj, main.dfjk, main.dfjl, main.dfjn, main.dfjo, main.dfjp, main.dfjq,
                  main.dfjr, main.dfjt, main.dfjy, main.dfjs, main.dfjz, main.dfka, main.dfju, main.dfjx, main.dfjv,
                  main.dfjw, main.dfkb, main.dfjm);
            Extra.Add(r);
            ExtraPtrs.Add(r.Pointer);
            PatchResets(main, new System.Text.StringBuilder());
            r.qdg(mapId);                       // the game preloads first; LoadMap waits for it
            ExtraIds.Add(mapId);
            _suppress = true; _suppressUntil = _frame + 3;
            r.qdh(mapId);
            return r;
        }

        /// <summary>
        /// A map has more than one root named map_&lt;id&gt;: besides dfkh/dfkn, the display service builds one for its
        /// InteractiveRoot, RefractionRoot and AnimatedObjectRoot, and it can appear after the map rendered.
        /// Left at the origin, a neighbour's leaves, flags and kamas bags play over the centre map.
        /// </summary>
        private static readonly HashSet<IntPtr> TurnedOffKids = new HashSet<IntPtr>();

        /// <summary>
        /// Particles drawn at the ground's queue (Canopea's far clouds, nuages_fond) belong behind the ground: on the
        /// client's map every order is 0, and the farther one (particles stand at z 1000) is drawn first. With the
        /// ground moved to order -1000 (Scenery) they kept 0 and drew over the walkways: they go to -1000 as well.
        /// </summary>
        private static void FarParticlesBehindGround(Transform parent)
        {
            // The ground's queue is given later than the particles appear (piece order) and particles come late:
            // the lists are kept per map, the queues read again at each call (every 30 frames, a few renderers).
            int kids = parent.childCount;
            if (_farParticlesDone != parent.Pointer || _farParticlesKids != kids || _farGround == null)
            {
                _farGround = new List<MeshRenderer>();
                string rootName = parent.parent != null ? parent.parent.name : "";
                foreach (var root in SceneRoots())
                {
                    if (root.name != rootName) continue;
                    foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
                        if (mr.gameObject.name.StartsWith("MergedBackground")) _farGround.Add(mr);
                }
                _farParticles = parent.GetComponentsInChildren<ParticleSystemRenderer>(true).ToList();
                _farParticlesDone = parent.Pointer; _farParticlesKids = kids;
            }
            int groundQueue = int.MinValue;
            foreach (var mr in _farGround)
                if (Alive(mr)) foreach (var m in mr.sharedMaterials) if (m != null) groundQueue = Math.Max(groundQueue, m.renderQueue);
            _farGroundQueue = groundQueue;
            if (groundQueue == int.MinValue) return;
            foreach (var p in _farParticles)
            {
                if (!Alive(p)) continue;
                var m = p.sharedMaterial;
                int order = _depthByRow && m != null && m.renderQueue <= groundQueue ? -1000 : 0;
                if (p.sortingOrder == order) continue;
                p.sortingOrder = order; FarParticlesMoved++;
            }
        }
        private static IntPtr _farParticlesDone;
        private static int _farParticlesKids;
        private static List<MeshRenderer> _farGround;
        private static List<ParticleSystemRenderer> _farParticles;
        public static int _farGroundQueue, FarParticlesMoved;

        private static void AlignRoots()
        {
            if (ByMap.Count == 0) return;
            var wanted = new Dictionary<string, (long id, Vector3 p)>();
            long centre = _centerId;
            foreach (var (mapId, r) in ByMap)
                if (r != null && Placed.Contains(r.Pointer) && mapId != centre) wanted["map_" + mapId] = (mapId, Wanted[mapId]);
            string centreName = "map_" + centre;
            foreach (var t in SceneRoots())
            {
                // The map the player stands on gets back what was turned off while it was a neighbour (its particles).
                if (t.name == centreName)
                {
                    for (int i = 0; i < t.childCount; i++)
                    {
                        var c = t.GetChild(i);
                        if (!c.gameObject.activeSelf && TurnedOffKids.Remove(c.gameObject.Pointer)) c.gameObject.SetActive(true);
                        if (c.name == "ParticlesParent") { FarParticlesBehindGround(c); CentreParticlesInside(c); }
                    }
                    continue;
                }
                if (!wanted.TryGetValue(t.name, out var w)) continue;
                var p = w.p;
                if (!OtherRoots.TryGetValue(w.id, out var list)) OtherRoots[w.id] = list = new List<Transform>();
                if (!list.Any(x => x != null && x.Pointer == t.Pointer)) list.Add(t);
                PlaceRoot(t, p);
                // A neighbour is still scenery: its animated elements place themselves in world space as if on the
                // centre map, and its doors join the centre map's interactive manager. Both stay off.
                for (int i = 0; i < t.childCount; i++)
                {
                    var c = t.GetChild(i);
                    bool? show = c.name == "AnimatedObjectRoot" ? _showAnimated : c.name == "InteractiveRoot" ? _showInteractives
                               : c.name == "ParticlesParent" ? _showParticles : (bool?)null;
                    if (!show.HasValue || c.gameObject.activeSelf == show.Value) continue;
                    if (show.Value) TurnedOffKids.Remove(c.gameObject.Pointer); else TurnedOffKids.Add(c.gameObject.Pointer);
                    c.gameObject.SetActive(show.Value);
                }
            }
        }

        // A neighbour's LateUpdate interleaves the centre map's entities into its own meshes (qdo): skipped.
        public static bool SkipExtraLateUpdate(MapRenderer __instance)
        {
            PatchCalls["SkipExtraLateUpdate"] = PatchCalls.TryGetValue("SkipExtraLateUpdate", out var pc__) ? pc__ + 1 : 1;
            if (!ReferenceEquals(__instance, null) && ExtraPtrs.Contains(__instance.Pointer) && __instance.currentMapRendered) return false;
            ClearQueueList();
            return true;
        }

        // LateUpdate (qdo) collects (queue, material index) pairs in a list that every renderer shares, applies them
        // to its own material array and empties the list at the end. A LateUpdate that fails half way leaves its
        // pairs there: the next renderer applies indices of another map to its own array, fails at the same place,
        // and so does every LateUpdate after it - the current map never orders its entities again (characters and
        // NPCs hidden behind the decor or not drawn). The list is emptied before every LateUpdate.
        private static PropertyInfo _queueProp;
        private static Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase _queueList;
        private static int _queueListAt, _queueSize;
        private static bool _queueSearched;
        public static int StaleQueueClears;
        private static string _queueNote = "";

        private static void ClearQueueList()
        {
            try
            {
                if (!_queueSearched)
                {
                    _queueSearched = true;
                    var t = FindType("hdp");
                    var lists = t == null ? new List<PropertyInfo>() : t.GetProperties(BindingFlags.Static | BindingFlags.Public)
                        .Where(p => p.PropertyType.IsGenericType && p.PropertyType.Name.StartsWith("List")).ToList();
                    _queueProp = lists.FirstOrDefault(p => p.PropertyType.GetGenericArguments()[0].Name.Contains("ValueTuple")) ?? lists.FirstOrDefault();
                    _queueNote = t == null ? "type hdp not found" : $"{lists.Count} candidate(s): " + string.Join(", ", lists.Select(p => p.Name + ":" + p.PropertyType.GetGenericArguments()[0].Name));
                    MelonLogger.Msg("[OpenWorld] queue list " + _queueNote + " -> " + (_queueProp?.Name ?? "none"));
                }
                if (_queueProp == null) return;
                // Twenty times a frame: the list is kept and its size read from its field (List.Count through
                // the bridge comes back boxed in the game's heap). It is read again when it was replaced.
                if (_queueList == null || _frame - _queueListAt >= 300)
                {
                    _queueList = _queueProp.GetValue(null) as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase;
                    _queueListAt = _frame;
                    _queueSize = -1;
                    if (_queueList != null)
                    {
                        IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(IL2CPP.il2cpp_object_get_class(_queueList.Pointer), "_size");
                        if (field != IntPtr.Zero) _queueSize = (int)IL2CPP.il2cpp_field_get_offset(field);
                    }
                }
                if (_queueList == null) return;
                if (_queueSize > 0) { if (Marshal.ReadInt32(_queueList.Pointer, _queueSize) == 0) return; }
                else if ((int)_queueList.GetType().GetProperty("Count").GetValue(_queueList) == 0) return;
                _queueList.GetType().GetMethod("Clear").Invoke(_queueList, null);
                StaleQueueClears++;
            }
            catch (Exception ex) { if (_queueNote.Length < 200) _queueNote += " | " + ex.Message; }
        }

        /// <summary>hdp: the static members of the renderers' shared scratch class.</summary>
        internal static void QueueProbe(System.Text.StringBuilder sb)
        {
            sb.AppendLine($"queue list: {_queueNote}; chosen {_queueProp?.Name ?? "none"}; emptied {StaleQueueClears} times");
            var t = FindType("hdp");
            if (t == null) return;
            foreach (var p in t.GetProperties(BindingFlags.Static | BindingFlags.Public))
            {
                string v;
                try
                {
                    var o = p.GetValue(null);
                    var c = o?.GetType().GetProperty("Count");
                    v = o == null ? "null" : c != null ? "count " + c.GetValue(o) : o.ToString();
                }
                catch (Exception ex) { v = ex.GetType().Name; }
                sb.AppendLine($"  {p.PropertyType.Name}{(p.PropertyType.IsGenericType ? "<" + string.Join(",", p.PropertyType.GetGenericArguments().Select(g => g.Name)) + ">" : "")} {p.Name} = {v}");
            }
        }

        internal static void ClearExtras()
        {
            ForgetShadow(false);      // its renderer is among the extras below
            EndAllViews();
            Orders.Clear();
            DropAllKept();
            Uncull();
            RestoreScenery();
            _culledSignature = 0;
            // The neighbours of a map left for a board or a room are put away, not dropped (Park.cs).
            bool parked = ParkTake();
            var parkedIds = parked ? new HashSet<long>(ParkedMaps.Select(p => p.Id)) : null;
            // The neighbours' other roots (animated elements, interactives) go with them; the centre map's stay.
            long centre = Main()?.dfkf ?? 0;
            var gone = new HashSet<string>(ByMap.Keys.Where(id => id != centre && (parkedIds == null || !parkedIds.Contains(id))).Select(id => "map_" + id));
            if (gone.Count > 0)
                foreach (var t in SceneRoots())
                    if (gone.Contains(t.name)) Bury(t.gameObject);
            foreach (var r in Extra)
            {
                if (r == null) continue;
                if (parked) { if (ParkedPtrs.Contains(r.Pointer)) continue; ForgetBaked(r); }
                Frozen.Add(r.Pointer);
                BuryAssets(r);
                foreach (var g in new[] { r.dfkh, r.dfkn })
                    if (g != null) Bury(g);
                Bury(r.gameObject);
            }
            Extra.Clear(); ExtraIds.Clear(); CsrSeen.Clear(); ExtraPtrs.Clear(); ByMap.Clear(); Wanted.Clear(); Placed.Clear();
            // The parked maps' pictures stay where they were put, and so does what says how far they were moved:
            // forgotten at the board's own clear, they were moved by a whole map again on coming back.
            if (parked || ParkedMaps.Count > 0) KeepParkedOnly(); else { Baked.Clear(); Moved.Clear(); }
            Pending.Clear(); _loading = null; _suppress = false;
            foreach (var (otherId, roots) in OtherRoots)
            {
                if (parked && parkedIds.Contains(otherId)) continue;
                foreach (var t in roots)
                    if (t != null && t.name != "map_" + centre) Bury(t.gameObject);
            }
            OtherRoots.Clear(); Empty.Clear(); DropGhost(); _handoffId = 0; _ringVersion++; _goal = null;
            if (parked) foreach (var k in SkippedDisplayables.Where(kv => !parkedIds.Contains(kv.Value)).Select(kv => kv.Key).ToList()) SkippedDisplayables.Remove(k);
            else SkippedDisplayables.Clear();
            HiddenUnplaced.Clear();
            _ownShadowFor = 0;
        }

        /// <summary>The black bars around the current map hide the neighbours: off while the panorama is on.</summary>
        private static readonly List<Transform> MaskContainers = new List<Transform>();
        private static int _maskSearchFrame = -100000;
        private static void HideMasks()
        {
            // The containers are looked for among every renderer once (and again, now and then, while none is
            // known or one is gone); after that only what hangs from them is read.
            MaskContainers.RemoveAll(t => t == null);
            if (MaskContainers.Count < 2 && _frame > _maskSearchFrame + 600)
            {
                _maskSearchFrame = _frame;
                foreach (var rend in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                    for (var t = rend.transform; t != null; t = t.parent)
                        if (t.name == "WorldMaskContainer" || t.name == "FrustumContainer")
                        {
                            if (!MaskContainers.Any(x => x.Pointer == t.Pointer)) MaskContainers.Add(t);
                            break;
                        }
            }
            foreach (var box in MaskContainers)
                foreach (var rend in box.GetComponentsInChildren<Renderer>(true))
                {
                    var shape = rend.GetComponentInParent<Il2CppCore.Features.Roleplay.World.Frustum.FrustumShape>();
                    if (shape != null && SideShown(shape))
                    {
                        if (HiddenMasks.RemoveAll(h => h != null && h.Pointer == rend.Pointer) > 0) rend.enabled = true;
                        continue;
                    }
                    if (!rend.enabled) continue;
                    rend.enabled = false;
                    HiddenMasks.Add(rend);
                }
        }

        private static void ShowMasks()
        {
            foreach (var rend in HiddenMasks)
                if (rend != null) rend.enabled = true;
            HiddenMasks.Clear();
        }

        // An extra renderer interleaves the current map's entities in LateUpdate (qdo) and can throw:
        // swallow its exceptions only, never the main renderer's.
        public static Exception ExtraLateUpdateFinalizer(MapRenderer __instance, Exception __exception)
        {
            PatchCalls["ExtraLateUpdateFinalizer"] = PatchCalls.TryGetValue("ExtraLateUpdateFinalizer", out var pc__) ? pc__ + 1 : 1;
            if (ReferenceEquals(__instance, null)) return __exception;
            bool extra = ExtraPtrs.Contains(__instance.Pointer);
            if (!extra) try { GiveQueuesBack(); } catch { }
            if (!extra && __exception == null) try { CropsAfterOrder(__instance); } catch { }
            if (__exception == null) return null;
            string who = extra ? "neighbour" : "current";
            LateFailures[who] = LateFailures.TryGetValue(who, out var n) ? n + 1 : 1;
            _lateFailureFrame = _frame;
            if (!LateFailureText.ContainsKey(who)) LateFailureText[who] = __exception.ToString();
            return extra ? null : __exception;
        }

        private static readonly Dictionary<string, int> LateFailures = new Dictionary<string, int>();
        private static readonly Dictionary<string, string> LateFailureText = new Dictionary<string, string>();
        private static int _lateFailureFrame;

        /// <summary>late: how many LateUpdates failed, whose, how long ago, and the first failure of each.</summary>
        internal static void LateStats(System.Text.StringBuilder sb)
        {
            sb.AppendLine($"frame {_frame}, last failure at frame {_lateFailureFrame}");
            foreach (var (who, n) in LateFailures) sb.AppendLine($"{who}: {n}");
            foreach (var (who, text) in LateFailureText) sb.AppendLine($"first of {who}: {(text.Length > 900 ? text.Substring(0, 900) : text)}");
            LateFailures.Clear(); LateFailureText.Clear();
        }

        /// <summary>Ankama's store never opens; a client driven by the harness opens no web page at all.</summary>
        public static bool BlockStoreLinks(string url)
        {
            string host = "";
            try { host = new Uri(url).Host; } catch { }
            bool store = host.EndsWith("store.ankama.com", StringComparison.OrdinalIgnoreCase);
            bool harness = Environment.GetEnvironmentVariable("JONDO_INPUT_PORT") is { Length: > 0 };
            if (!store && !harness) return true;
            MelonLogger.Msg($"[OpenWorld] Browser link not opened: {host}");
            return false;
        }

        private void PatchPilot()
        {
            HarmonyInstance.Patch(typeof(Application).GetMethod(nameof(Application.OpenURL), new[] { typeof(string) }),
                prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(BlockStoreLinks))));
            HarmonyInstance.Patch(typeof(MapRenderer).GetMethod("LateUpdate"),
                prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SkipExtraLateUpdate))),
                finalizer: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(ExtraLateUpdateFinalizer))));
        }
    }
}
