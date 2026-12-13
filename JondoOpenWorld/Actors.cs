using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// The actors of the drawn neighbours: monsters, NPCs and players. The server describes only the map the
    /// character stands on, so the mod asks it for each neighbour it draws with the client's own map request
    /// (jrh, MapInformationRequest) carrying the neighbour's id; a Jondo server answers with that map's actors
    /// under alias ids, -(1e15 + map * 1e6 + n), and keeps them up to date (Network/OpenWorldView.cs). The client
    /// takes them for actors of its own map and puts each on its cell as if the cell were the current map's: the
    /// mod moves each one by its map's offset and keeps it there while the client walks it along its path.
    /// Minus a map's id ends that map's view, zero ends them all. With the panorama off nothing is asked.
    /// </summary>
    public partial class OpenWorldMod
    {
        private const long AliasBase = 1_000_000_000_000_000, AliasPerMap = 1_000_000;
        private static readonly Vector3 Away = new Vector3(200000f, 200000f, 0f);     // an actor of a map that is not drawn

        private static bool _liveActors = true;
        private static long _viewCentre;
        private static readonly HashSet<long> Viewed = new HashSet<long>();
        private static Transform _entitiesRoot;
        private sealed class AliasActor
        {
            public Transform T;
            public long Map;            // 0: an actor of the current map
            public Vector3 Off, At;     // the offset it carries and where it was left
            public bool Placed;
            public int Order;           // the sorting order its renderers were given
            public Il2CppAnkama.Animations.Animator2D[] Anims;
            public Renderer[] Rends;    // its renderers as last listed, and its child count then
            public int Parts = -1;
            public bool Paused;         // its animators stopped while it is off the screen
            public Il2Cpp.zd Disp;      // its display, as the client's picker knows it (Pick.cs)
            public IntPtr DispPtr;
            public int DispAsked = -1000;
        }

        // An actor's animator builds its sprite's mesh each frame whether it is seen or not: a neighbour's actor
        // off the screen (with a margin as tall as a sprite) has them stopped until it comes back into view.
        private static bool _pauseHidden = true;
        private static float _pauseMargin = 250f;
        public static int ActorsPaused;

        private static void PauseActor(AliasActor a, Transform c, bool pause, bool fresh)
        {
            // Reads through the bridge (a list, "!= null", "enabled") leave boxes in the game's heap: the list is
            // kept and the animators are only written.
            if (a.Anims == null || fresh) a.Anims = c.GetComponentsInChildren<Il2CppAnkama.Animations.Animator2D>(true).ToArray();
            if (pause == a.Paused && !fresh) return;
            a.Paused = pause;
            foreach (var an in a.Anims) if (Alive(an)) an.enabled = !pause;
        }

        private static bool OnScreen(Vector3 at, float margin)
        {
            float halfW = _zoomNow * _aspect + margin, halfH = _zoomNow + margin;
            return _zoomNow > 0 && Math.Abs(at.x - _camAt.x) < halfW && Math.Abs(at.y - _camAt.y) < halfH;
        }
        private static readonly Dictionary<IntPtr, AliasActor> Aliased = new Dictionary<IntPtr, AliasActor>();     // by the actor's object
        private static int _viewReset = -1;
        public static int ActorAsks, ActorsSeen;

        private static void Ask(MapRenderer main, long mapId)
        {
            try
            {
                // The connection service (ecj) wraps a message in its request envelope and sends it (vrb).
                var connection = main?.dfjw?.TryCast<Il2Cpp.ecj>();
                if (connection == null) { if (ActorAsks == 0 && _frame % 300 == 0) MelonLogger.Warning("[OpenWorld] no connection service to ask with"); return; }
                var request = new Il2Cpp.jrh();
                request.fusg = (int)mapId;
                connection.vrb(request.Cast<Il2CppGoogle.Protobuf.IMessage>());
                ActorAsks++;
            }
            catch (Exception ex) { MelonLogger.Warning($"[OpenWorld] ask {mapId}: {ex.Message}"); }
        }

        /// <summary>Asks for every drawn neighbour once per stay on a map, after the map's own actors came.</summary>
        private static void ViewTick(MapRenderer main, bool settled)
        {
            AliasTrialTick();
            if (_viewCentre != main.dfkf)
            {
                if (_keptFor == main.dfkf && _keptFor != 0)
                {
                    // A walk into a neighbour kept the aliases (KeepAliases.cs): the server kept the view around the
                    // new map, the entered map's aliases go, and the map left is asked for as a neighbour.
                    if (_lingerAliases) { _lingerMap = main.dfkf; _lingerFrame = _frame; AliasesLingered++; }
                    else DropAliasesOf(main.dfkf);
                    Viewed.Remove(main.dfkf);
                    foreach (long m in Viewed.ToList())
                        if (!ByMap.TryGetValue(m, out var vr) || vr == null || !Placed.Contains(vr.Pointer)) { Viewed.Remove(m); DropAliasesOf(m); Ask(main, -m); }
                    _keptFor = 0;
                    _viewCentre = main.dfkf; _viewReset = _mainResetFrame;
                }
                // The server ended the view when the client asked for this map.
                else { _viewCentre = main.dfkf; _viewReset = _mainResetFrame; Viewed.Clear(); }
            }
            // A map change resets the client's map before its id changes: that reset is the next map's, which the
            // branch above takes when the id changes. Taken for a reload of the same map, it sent "end every view"
            // (zero) at every border: the server's removals for it held the session's next message, the context
            // ready (kmv), some 200 ms, and the character came back that much later.
            else if (_viewReset != _mainResetFrame && !(_changeTo != 0 && _changeTo != main.dfkf && _frame - _changeSentFrame < 600))
            {
                // The same map loaded again: the client forgot its actors. What the server still holds goes first.
                _viewReset = _mainResetFrame;
                if (Viewed.Count > 0) Ask(main, 0);
                Viewed.Clear();
            }
            if (!_liveActors || !settled || _frame % 10 != 0 || Player() == null) return;
            if (_byView) { ViewByScreen(main); return; }       // the maps on screen only (Visible.cs)
            foreach (var (mapId, r) in ByMap)
                if (r != null && Placed.Contains(r.Pointer) && mapId != main.dfkf && mapId != _handoffId && Viewed.Add(mapId)) Ask(main, mapId);
        }

        /// <summary>A neighbour that is no longer drawn: its actors go.</summary>
        private static void EndView(long mapId)
        {
            var main = Main();
            bool viewed = Viewed.Remove(mapId);
            if (viewed && main != null && main.dfkf == _viewCentre) Ask(main, -mapId);
            if (_keepAliases && main != null && mapId != main.dfkf) DropAliasesOf(mapId);    // the server may have forgotten it already
        }

        private static void EndAllViews()
        {
            var main = Main();
            if (Viewed.Count > 0 && main != null && main.dfkf == _viewCentre) Ask(main, 0);
            Viewed.Clear();
        }

        /// <summary>The map an entity's name says it is an alias of, or 0: entity_character_-1000191105026000007.</summary>
        private static long AliasMapOf(string name)
        {
            for (int i = name.IndexOf('-'); i >= 0 && i + 16 < name.Length; i = name.IndexOf('-', i + 1))
            {
                int end = i + 1;
                while (end < name.Length && char.IsDigit(name[end])) end++;
                if (end - i - 1 >= 16 && long.TryParse(name.Substring(i + 1, end - i - 1), out long v) && v >= AliasBase)
                    return (v - AliasBase) / AliasPerMap;
            }
            return 0;
        }

        /// <summary>
        /// Every frame, after the client moved its entities: each alias stands on its own map, and is drawn with
        /// it. The client gives an entity the render queue of its cell, which sorts it among its own map's decor
        /// once its renderers carry that map's sorting order (Scenery: one order per row of maps).
        /// </summary>
        internal static void ActorTick()
        {
            try { ActorStandsTick(); } catch (Exception ex) { ActorStandsNote = "tick: " + ex.Message; ActorStandsClear(); }
            try { ThingStandsTick(); } catch (Exception ex) { ThingStandsNote = "tick: " + ex.Message; ThingStandsClear(); }
            try { LingerTick(); } catch (Exception ex) { LingerNote = "tick: " + ex.Message; EndLinger(); }
            try
            {
                if (_entitiesRoot == null)
                {
                    if (_frame % 30 != 0) return;
                    var go = GameObject.Find("entities");
                    if (go == null) return;
                    _entitiesRoot = go.transform;
                }
                var kids = ChildrenOf(_entitiesRoot, 30, true);
                int seen = 0, paused = 0;
                for (int i = 0; i < kids.Length; i++)
                {
                    // No "c == null" or GetInstanceID here: each read through the bridge leaves a boxed value in
                    // the game's heap, for every actor in every frame. The object's address is the key.
                    var c = kids[i];
                    var key = c.Pointer;
                    if (!Aliased.TryGetValue(key, out var a))
                    {
                        try { Aliased[key] = a = new AliasActor { T = c, Map = AliasMapOf(c.name) }; } catch { continue; }
                        NewActorsByMap[a.Map] = (NewActorsByMap.TryGetValue(a.Map, out int born) ? born : 0) + 1;
                    }
                    if (a.Map == 0) continue;
                    seen++;
                    // The aliases of the map just entered stand where they stood (the map is the current one now) until
                    // its own actors are drawn.
                    bool linger = a.Map == _lingerMap && _mode != 0;
                    bool drawn = linger || (_mode != 0 && Wanted.ContainsKey(a.Map) && ByMap.TryGetValue(a.Map, out var r) && !ReferenceEquals(r, null) && Placed.Contains(r.Pointer));
                    var want = linger ? default(Vector3) : drawn ? Wanted[a.Map] : Away;
                    Vector3 here;
                    try { here = PositionOf(c); } catch { continue; }
                    var applied = a.Placed ? a.Off : default(Vector3);
                    // Not where it was left: the client put it on its path again in the current map's coordinates
                    // (nearer to its place without the offset), or it moved a step and carries the offset.
                    float moved = a.Placed ? Dist2(here, a.At) : 0f;
                    if (a.Placed && moved > 0.0001f && Dist2(here, a.At.x - a.Off.x, a.At.y - a.Off.y, a.At.z - a.Off.z) < moved)
                        applied = default(Vector3);
                    float dx = want.x - applied.x, dy = want.y - applied.y, dz = want.z - applied.z;
                    if (dx * dx + dy * dy + dz * dz > 0.0001f) { here.x += dx; here.y += dy; here.z += dz; c.position = here; }
                    a.Off = want; a.At = here; a.Placed = true;
                    bool pause = _pauseHidden && _mode != 0 && !(drawn && OnScreen(here, _pauseMargin));
                    if (pause || a.Paused) PauseActor(a, c, pause, (_frame + i) % 300 == 0);
                    if (a.Paused) paused++;
                    // Its parts come and go (an aura, a mount, a quest mark): the order is given again now and then.
                    int order = drawn && _depthByRow ? -CellOf(want).y * 10 : 0;
                    if (order != a.Order || (_frame + i) % 60 == 0)
                    {
                        a.Order = order;
                        int parts = ChildCountOf(c);
                        if (a.Rends == null || parts != a.Parts || (_frame + i) % 300 == 0) { a.Rends = c.GetComponentsInChildren<Renderer>(true).ToArray(); a.Parts = parts; }
                        foreach (var rend in a.Rends) if (Alive(rend)) rend.sortingOrder = order;
                    }
                }
                ActorsSeen = seen; ActorsPaused = paused;
                if (_frame % 600 == 0)
                    foreach (var k in Aliased.Where(kv => kv.Value.T == null).Select(kv => kv.Key).ToList()) Aliased.Remove(k);
            }
            catch (Exception ex) { if (_frame % 300 == 0) MelonLogger.Warning("[OpenWorld] actors: " + ex.Message); }
        }

        // The monsters and NPCs of the map being entered were drawn as a neighbour's (aliases). The aliases went the
        // moment the map became the current one, and the client drew its own actors of the map some four frames
        // later, when the server had described it: every monster of the map blinked at each step into it. Each
        // alias now stays until an actor of the client's own is drawn where it stands, or a second and a half.
        internal static bool _lingerAliases = true;
        private static long _lingerMap;
        private static int _lingerFrame;
        public static int AliasesLingered, AliasesMet, AliasesLingerTimedOut;
        public static string LingerNote = "-";
        private static readonly List<Vector3> OwnActorsAt = new List<Vector3>();
        private static readonly Dictionary<IntPtr, int> LingerMet = new Dictionary<IntPtr, int>();     // alias -> the frame its own actor was first seen drawn

        // The server takes the entered map's aliases away itself, in the same batch that describes the map: the
        // client removed them a frame before it drew its own actors. Its removal of those aliases is held back
        // while they stand in; the mod removes each one when its own actor is drawn.
        private static bool _lingerDropping;
        public static int LingerRemovalsHeld;
        public static bool HoldLingeringAlias(long __0)
        {
            if (_lingerDropping || !_lingerAliases || _mode == 0 || __0 > -AliasBase) return true;
            long map = (-__0 - AliasBase) / AliasPerMap;
            if (map == 0) return true;
            if (map != _lingerMap && !(map == _keptFor && _frame - _changeSentFrame < 600)) return true;
            LingerRemovalsHeld++;
            return false;
        }

        private static void EndLinger()
        {
            if (_lingerMap == 0) return;
            long map = _lingerMap; _lingerMap = 0; LingerMet.Clear();
            try { DropAliasesOf(map); } catch { }
        }

        private static void LingerTick()
        {
            if (_lingerMap == 0) return;
            if (_mode == 0 || _centerId != _lingerMap || !Alive(_entitiesRoot)) { EndLinger(); return; }
            var service = _rpService ?? Main()?.dfjr?.TryCast<Il2Cpp.ekf>();
            if (service == null) { EndLinger(); return; }
            var pl = Player();
            IntPtr player = Alive(pl) ? pl.Pointer : IntPtr.Zero;
            OwnActorsAt.Clear();
            var left = new List<(Transform t, long id)>();
            var kids = ChildrenOf(_entitiesRoot);
            for (int i = 0; i < kids.Length; i++)
            {
                var c = kids[i];
                if (!Alive(c) || c.Pointer == player) continue;
                string name = c.name;
                long map = AliasMapOf(name);
                if (map == _lingerMap)
                {
                    int dash = name.LastIndexOf('-');
                    if (dash >= 0 && long.TryParse(name.Substring(dash), out long id) && id <= -AliasBase) left.Add((c, id));
                }
                else if (map == 0 && c.gameObject.activeInHierarchy && DrawnParts(c).parts > 0) OwnActorsAt.Add(PositionOf(c));
            }
            bool late = _frame > _lingerFrame + 90;
            int met = 0;
            foreach (var (t, id) in left)
            {
                var at = PositionOf(t);
                bool own = false;
                foreach (var o in OwnActorsAt)
                    if ((o.x - at.x) * (o.x - at.x) + (o.y - at.y) * (o.y - at.y) < 40f * 40f) { own = true; break; }
                // The client's actor has its parts a frame before it shows (as the character does): the alias
                // stays that frame more.
                if (own && !late)
                {
                    if (!LingerMet.TryGetValue(t.Pointer, out int since)) { LingerMet[t.Pointer] = _frame; continue; }
                    if (_frame < since + 1) continue;
                }
                if (!own && !late) continue;
                _lingerDropping = true;
                try { service.yyx(id); } finally { _lingerDropping = false; }
                met++;
                if (own) AliasesMet++; else AliasesLingerTimedOut++;
            }
            if (met == left.Count)
            {
                LingerNote = $"t{_frame}: the aliases of {_lingerMap} went {_frame - _lingerFrame} frames after the map became the current one{(late ? " (time ran out)" : "")}";
                if (_trace) TraceMain(LingerNote);
                _lingerMap = 0; LingerMet.Clear();
            }
        }

        /// <summary>queues [map]: the render queues of a map's decor renderers and of everything under "entities".</summary>
        internal static void Queues(string[] a, System.Text.StringBuilder sb)
        {
            long id = a.Length > 1 ? long.Parse(a[1]) : 0;
            var main = Main();
            var r = id == 0 || id == main.dfkf ? main : ByMap.TryGetValue(id, out var x) ? x : null;
            if (r?.dfkh == null) { sb.AppendLine("no such map"); return; }
            sb.AppendLine($"sortable renderer {(r.dfkk == null ? "-" : r.dfkk.gameObject.name)}, records {(r.dfky == null ? -1 : r.dfky.Count)}, submeshes {(r.dfkz == null ? -1 : r.dfkz.Count)}, mesh submeshes {(r.dfkj == null ? -1 : r.dfkj.subMeshCount)}");
            foreach (var rend in r.dfkh.GetComponentsInChildren<Renderer>(true))
            {
                var mats = rend.sharedMaterials;
                var qs = mats.Where(m => m != null).Select(m => m.renderQueue).ToList();
                string list = qs.Count <= 12 ? string.Join(",", qs) : string.Join(",", qs.Take(8)) + " ... " + string.Join(",", qs.Skip(qs.Count - 4));
                sb.AppendLine($"{rend.gameObject.name} parent {rend.transform.parent.name} order {rend.sortingOrder} materials {mats.Length}: {list}");
            }
            if (id != 0) return;
            if (_entitiesRoot == null) return;
            for (int i = 0; i < _entitiesRoot.childCount; i++)
            {
                var c = _entitiesRoot.GetChild(i);
                var rend = c.GetComponent<Renderer>();
                long map = AliasMapOf(c.name);
                var at = c.position - (map != 0 && Wanted.TryGetValue(map, out var off) ? off : default(Vector3));
                int row = Mathf.RoundToInt((483.75f - at.y) / 21.5f), col = Mathf.RoundToInt((at.x + 580.5f - (row & 1) * 43f) / 86f);
                string kind = map != 0 ? "alias of " + map : c.name.StartsWith("entity_character_") && !c.name.Contains("-") ? "player" : c.name.Split('_')[1];
                sb.AppendLine($"  {kind} cell {row * 14 + col} order {(rend == null ? 0 : rend.sortingOrder)} queue {(rend == null || rend.sharedMaterial == null ? -1 : rend.sharedMaterial.renderQueue)}");
            }
        }

        internal static string ActorStats()
        {
            var by = Aliased.Values.Where(a => a.T != null && a.Map != 0).GroupBy(a => a.Map)
                .Select(g => $"{g.Key}:{g.Count()}@{g.First().Order}{(Wanted.ContainsKey(g.Key) ? "" : "(not drawn)")}");
            return $"aliases of the map entered kept until its own actors are drawn {_lingerAliases}: {AliasesLingered} times, {LingerRemovalsHeld} removals held back, {AliasesMet} met, {AliasesLingerTimedOut} timed out, last {LingerNote}; live actors {_liveActors}; kept over map changes {_keepAliases}: {AliasClearsKept} clears, {AliasesKept} aliases kept, {AliasesDroppedOnEntry} dropped on entry {AliasTrialsDropped} dropped after a clear on trial; asks sent {ActorAsks}; view from {_viewCentre} of {Viewed.Count} maps; aliases {ActorsSeen} ({ActorsPaused} off the screen, animators stopped: {_pauseHidden}): {string.Join(" ", by)}";
        }
    }
}
