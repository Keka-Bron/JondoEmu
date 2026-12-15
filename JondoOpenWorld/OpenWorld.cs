using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering;

[assembly: MelonInfo(typeof(JondoOpenWorld.OpenWorldMod), "JondoOpenWorld", "1.0.0", "Jondo")]
[assembly: MelonGame("Ankama", "Dofus")]

namespace JondoOpenWorld
{
    /// <summary>
    /// Open world: the maps around the current one are drawn too, with their live actors when the server
    /// sends them, and the camera zooms out. EXPERIMENTAL: the server hands it out only while its owner turns
    /// the open world on in Settings; F9 in game turns it off and on, Ctrl+F9 cycles the modes (0 is the game as it is).
    /// A debug console reads commands from cmd2_&lt;pid&gt;.txt (one per line) and answers in out2_&lt;pid&gt;.txt,
    /// both in JONDO_OPENWORLD_DIR or else UserData\JondoOpenWorld.
    /// </summary>
    public partial class OpenWorldMod : MelonMod
    {
        private static readonly string Dir = Environment.GetEnvironmentVariable("JONDO_OPENWORLD_DIR") is { Length: > 0 } dir
            ? dir : Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "JondoOpenWorld");
        private static readonly List<MapRenderer> Extra = new List<MapRenderer>();
        private static int _frame;
        private string _cmd, _out;

        // LoadMap sends cxi ("a map starts loading"); its listeners egz/eij reset the world services
        // (gaq.Reset), which drops the session. While an extra renderer starts loading, they are skipped.
        private static bool _suppress;
        private static int _suppressUntil;
        private static readonly List<string> Patched = new List<string>();

        // Two maps side by side hold the same animated element in their margins, under the same id. The entity
        // registry refuses the second one with an exception that ends the neighbour's whole load: the map never
        // draws (a black hole in the world) and the client is left waiting for it, with the end of every walk held
        // back until the next map loads (no map change at a border). The second copy is simply not registered.
        public static int DuplicateEntities;
        internal static readonly List<string> Listeners = new List<string>();
        internal static readonly List<string> RefusedNames = new List<string>();
        public static Exception SwallowDuplicateEntity(Exception __exception, object[] __args)
        {
            if (__exception == null || _mode == 0 || ByMap.Count == 0) return __exception;
            DuplicateEntities++;
            try
            {
                string name = "?";
                if (__args != null && __args.Length > 0 && __args[0] is Il2CppCore.Rendering.Entity.Entity e)
                {
                    var sprite = ((Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)e.dgda)?.TryCast<Component>();
                    if (sprite != null) name = sprite.gameObject.name + "@" + sprite.transform.root.name;
                }
                RefusedNames.Add(name);
                if (RefusedNames.Count > 24) RefusedNames.RemoveAt(0);
            }
            catch { }
            return null;
        }

        public static string SkippedWhileLoading = "";
        private static readonly Dictionary<string, int> SkippedCalls = new Dictionary<string, int>();
        public static bool SkipWhileExtraLoads(System.Reflection.MethodBase __originalMethod)
        {
            PatchCalls["SkipWhileExtraLoads"] = PatchCalls.TryGetValue("SkipWhileExtraLoads", out var pc__) ? pc__ + 1 : 1;
            if (!_suppress && _stepExtra == IntPtr.Zero) return true;
            string n = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            SkippedCalls.TryGetValue(n, out int c);
            SkippedCalls[n] = c + 1;
            SkippedWhileLoading = string.Join(" ", SkippedCalls.Select(kv => kv.Key + ":" + kv.Value));
            return false;
        }

        // A neighbour's "map rendered" event (csr) must not reach the game, or ebu sends ContextReadyRequest for that
        // map and the server releases the session. Only that one event: the id stays here from the neighbour's load
        // until its event has gone by. Later the client may load the same map as its own (the player walks into it,
        // and it is in memory, so it renders at once): that event must pass, or the server waits for ever for the
        // client and the new map has no characters at all.
        private static readonly HashSet<long> ExtraIds = new HashSet<long>();
        private static readonly Dictionary<long, int> CsrSeen = new Dictionary<long, int>();
        public static int SkippedCsr;
        private static int _csrTracedFrame = -1;
        public static bool SkipExtraCsr(object[] __args)
        {
            PatchCalls["SkipExtraCsr"] = PatchCalls.TryGetValue("SkipExtraCsr", out var pc__) ? pc__ + 1 : 1;
            if (__args.Length == 0 || !(__args[0] is Il2Cpp.csr e)) return true;
            long id = e.dhgj;
            if (!ExtraIds.Contains(id)) { if (_trace && _csrTracedFrame != _frame) { _csrTracedFrame = _frame; TraceMain($"map rendered event (csr) of {id} passes"); } return true; }
            if (!CsrSeen.TryGetValue(id, out int seen)) CsrSeen[id] = seen = _frame;
            if (_frame <= seen + 2) { SkippedCsr++; return false; }
            ExtraIds.Remove(id); CsrSeen.Remove(id);
            return true;
        }

        /// <summary>The neighbours whose event went by are no longer awaited.</summary>
        private static void ExpireCsr()
        {
            foreach (var (id, seen) in CsrSeen.ToList())
                if (_frame > seen + 2) { ExtraIds.Remove(id); CsrSeen.Remove(id); }
        }

        public override void OnInitializeMelon()
        {
            int pid = Environment.ProcessId;
            _cmd = Path.Combine(Dir, $"cmd2_{pid}.txt");
            _out = Path.Combine(Dir, $"out2_{pid}.txt");
            _harmony = HarmonyInstance;
            LoadPreferences();
            PatchDisplayables(HarmonyInstance);
            PatchSortOrder(HarmonyInstance);
            PatchNeighbourTicks(HarmonyInstance);
            PatchActorMessages(HarmonyInstance);
            PatchMoveTimer(HarmonyInstance);
            PatchGameErrors(HarmonyInstance);
            PatchNeighbourStates(HarmonyInstance);
            PatchBorders(HarmonyInstance);
            PatchCursor(HarmonyInstance);
            PatchLoads(HarmonyInstance);
            try { PatchPilot(); Patched.Add("pilot"); } catch (Exception ex) { Patched.Add("pilot:" + ex.Message); }
            try
            {
                var fin = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SwallowDuplicateEntity)));
                foreach (var m in typeof(Il2Cpp.ehb).GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                    if (m.Name == "xtj") { HarmonyInstance.Patch(m, finalizer: fin); Patched.Add("duplicate:" + m.Name + ":" + m.ReturnType.Name); }
            }
            catch (Exception ex) { Patched.Add("duplicate:" + ex.Message); }
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SkipWhileExtraLoads)));
            var csrPrefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SkipExtraCsr)));
            Type[] coreTypes;
            try { coreTypes = typeof(Il2Cpp.csr).Assembly.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException e) { coreTypes = e.Types.Where(x => x != null).ToArray(); }
            foreach (var t in coreTypes)
                foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                                               System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    var ps = m.GetParameters();
                    // Who listens to the other events a map load posts (listed only).
                    if (ps.Length == 1 && (ps[0].ParameterType == typeof(Il2Cpp.csw) || ps[0].ParameterType == typeof(Il2Cpp.cvk) ||
                                           ps[0].ParameterType == typeof(Il2Cpp.coc) || ps[0].ParameterType == typeof(Il2Cpp.cxi)))
                        Listeners.Add(ps[0].ParameterType.Name + ":" + t.FullName + "." + m.Name);
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(Il2Cpp.csr)) continue;
                    try { HarmonyInstance.Patch(m, prefix: csrPrefix); Patched.Add("csr:" + t.Name + "." + m.Name); }
                    catch (Exception ex) { Patched.Add("csr:" + t.Name + "." + m.Name + ":" + ex.GetType().Name); }
                }
            foreach (var (type, names) in new[] { (typeof(Il2Cpp.egz), new[] { "omr", "xsh", "lia", "jpm", "hft" }),
                                                   (typeof(Il2Cpp.eij), new[] { "gnp", "yix" }) })
                foreach (var name in names)
                {
                    var m = type.GetMethod(name);
                    if (m == null) { Patched.Add(name + ":missing"); continue; }
                    try { HarmonyInstance.Patch(m, prefix: prefix); Patched.Add(name); }
                    catch (Exception ex) { Patched.Add(name + ":" + ex.GetType().Name); }
                }
        }

        // The game's own time in a frame, split at the mod's callbacks: from the mod's LateUpdate to its next Update
        // (rendering, the frame's early phases, scripts that update before the mod's), and from its Update to its
        // LateUpdate (the other scripts' updates, coroutines, animation).
        private static long _updEnd, _lateEnd;
        private static string _burstDir;
        private static int _burstLeft, _burstEvery = 2;
        private static readonly StringBuilder BurstLog = new StringBuilder();

        public override void OnUpdate()
        {
            SamplerEnter();
            try { UpdateBody(); } finally { SamplerLeave(); }
        }

        private void UpdateBody()
        {
            if (_lateEnd > 0) { SplitRender(_lateEnd); Spend("game.render", _lateEnd); }
            _frameEarlyMs = _lateEnd > 0 ? (float)((Clock() - _lateEnd) * 1000.0 / System.Diagnostics.Stopwatch.Frequency) : 0f;
            if (_watchedName != null) WatchObjTick("update");
            PerfFrame();
            TweenTick();
            try { FastTransitionTick(Main()); } catch (Exception ex) { if (_frame % 600 == 0) MelonLoader.MelonLogger.Warning("[OpenWorld] fast transition " + ex.Message); }
            if (_burstLeft > 0)
            {
                if (!_fastBurst && _frame % _burstEvery == 0) ScreenCapture.CaptureScreenshot($"{_burstDir}/b_{_frame:000000}.png");
                // What the last frame showed: the camera as it was drawn against where the mod wanted it.
                try
                {
                    var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                    var cp = cam != null ? PositionOf(cam.transform) : default(Vector3);
                    BurstLog.AppendLine($"{_frame} cam {cp.x:0},{cp.y:0} want {_camAt.x:0},{_camAt.y:0} centre {_centerId} recentred {_recentredFrame} dt {Time.unscaledDeltaTime * 1000f:0} player {_lastPlayer.x:0},{_lastPlayer.y:0} unseen {_frame - _playerSeen}" +
                        $" real {(Alive(_player) ? $"{PositionOf(_player).x:0},{PositionOf(_player).y:0}" : "-")}" +
                        $" stand {(_standGo != null && _standHolding ? $"{PositionOf(_standGo.transform).x:0},{PositionOf(_standGo.transform).y:0}" : "-")}" +
                        $" slide {(_slideStart >= 0f ? $"{(Time.unscaledTime - _slideStart) / _slideLength:0.00}" : "-")} walkon {_frame - _walkOnFrame} pace {WalkPace():0} step {Math.Sqrt(Vec.Sq(_walkVel)):0}" + SpriteSign() + (_sentThisFrame.Length > 0 ? " sent " + _sentThisFrame : ""));
                    _sentThisFrame.Clear();
                }
                catch { }
                if (--_burstLeft == 0)
                {
                    string log = BurstLog.ToString();
                    if (_fastBurst && _fastRing > 0)
                    {
                        // Armed for a long walk, the log holds every frame since: the last ones only.
                        var logLines = log.Split((char)10);
                        int keep = (_fastRing + 1) * _burstEvery + 600;
                        if (logLines.Length > keep) log = string.Join(((char)10).ToString(), logLines, logLines.Length - keep, keep);
                    }
                    System.IO.File.WriteAllText(_burstDir + "/cam.txt", log); BurstLog.Clear();
                }
            }
            if (_fastBurst || FastPending.Count > 0) FastBurstTick();
            if (!_bundlePatched) PatchBundles();
            if (_keepCentreParticles && !_particlesGuarded) GuardParticles();
            if (!_globalsGuarded) GuardGlobals();
            if (_shieldDestroy && !_destroyGuarded) GuardShadowDestroy();
            if (_mode != 0 && !_sentryClosed) QuietErrorReporter();
            if (_allocTrack) AllocMark("game.frame");
            TraceCameraEarly();
            if (_suppress && _frame >= _suppressUntil) _suppress = false;
            long t0 = Clock();
            PanoramaTick();
            Spend("tick", t0);
            t0 = Clock();
            PurgeBuried();
            Spend("purge", t0);
            _updEnd = Clock();
            if (++_frame % 20 != 0 || !File.Exists(_cmd)) return;
            string[] lines;
            try { lines = File.ReadAllLines(_cmd); File.Delete(_cmd); }
            catch { return; }
            var sb = new StringBuilder();
            foreach (var line in lines.Where(l => l.Trim().Length > 0))
            {
                sb.AppendLine("> " + line);
                try { Run(line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries), sb); }
                catch (Exception ex) { sb.AppendLine("ERROR " + ex); }
            }
            File.AppendAllText(_out, sb.ToString());
        }

        private static MapRenderer _main;
        private static MapRenderer Main()
        {
            if (Alive(_main) && !ExtraPtrs.Contains(_main.Pointer)) return _main;
            _main = null;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MapRenderer>())
                if (!Extra.Any(e => e.Pointer == r.Pointer)) return _main = r;
            return null;
        }

        private static string _watchedName, _watchObjState, _watchLastWrite;
        private static Transform _watched;
        private static IntPtr _watchMat;
        /// <summary>Who gives the watched object's material a queue (console "watchobj"): told when the writer or the number changes.</summary>
        internal static void WatchWrite(string who, Material m, int q)
        {
            if (_watchMat == IntPtr.Zero || m.Pointer != _watchMat) return;
            string note = who + " " + q;
            if (note == _watchLastWrite) return;
            _watchLastWrite = note;
            MelonLoader.MelonLogger.Msg($"[OpenWorld] watch t{_frame}: {who} writes queue {q}");
        }
        internal static void WatchObjTick(string where)
        {
            try
            {
                string state;
                if (_watched == null)
                {
                    if (_watchObjState == "destroyed" && _frame % 30 != 0) return;
                    foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                        if (t != null && t.name.Contains(_watchedName)) { _watched = t; break; }
                }
                if (_watched == null || !Alive(_watched)) { _watched = null; state = "destroyed"; }
                else
                {
                    var t = _watched;
                    var path = new StringBuilder(t.name);
                    for (var p = t.parent; p != null; p = p.parent) path.Insert(0, p.name + "#" + (p.GetInstanceID() & 0xffff) + (p.gameObject.activeSelf ? "/" : "(off)/"));
                    var r = t.GetComponent<Renderer>();
                    var mf = t.GetComponent<MeshFilter>();
                    _watchMat = r != null && r.sharedMaterial != null ? r.sharedMaterial.Pointer : IntPtr.Zero;
                    if (r != null && r.sharedMaterial != null) path.Append(" queue " + r.sharedMaterial.renderQueue);
                    state = $"{path} self {t.gameObject.activeSelf} renderer {(r == null ? "none" : (r.enabled ? "on" : "OFF") + (r.forceRenderingOff ? " FORCED OFF" : "") + (r.sharedMaterial == null ? " no material" : " material #" + (r.sharedMaterial.GetInstanceID() & 0xfffff) + " texture " + (r.sharedMaterial.mainTexture == null ? "NONE" : r.sharedMaterial.mainTexture.name + "#" + (r.sharedMaterial.mainTexture.GetInstanceID() & 0xfffff)) + " order " + r.sortingOrder))} mesh {(mf == null ? "no filter" : mf.sharedMesh == null ? "none" : "#" + (mf.sharedMesh.GetInstanceID() & 0xfffff) + " " + mf.sharedMesh.vertexCount + "v")} at {t.position.x:0},{t.position.y:0}";
                }
                if (state == _watchObjState) return;
                _watchObjState = state;
                MelonLoader.MelonLogger.Msg($"[OpenWorld] watch t{_frame} ({where}; reset t{_mainResetFrame}, recentred t{_recentredFrame}, request t{_changeSentFrame}): {state}");
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Msg("[OpenWorld] watch: " + ex.Message); }
        }

        public override void OnLateUpdate()
        {
            SamplerEnter();
            try { LateUpdateBody(); } finally { SamplerLeave(); }
        }

        private void LateUpdateBody()
        {
            if (_allocTrack) AllocMark("game.update");
            if (_updEnd > 0) Spend("game.update", _updEnd);
            CursorTick();
            WatchTick();
            HeldLateTick();
            long t0 = Clock();
            ActorTick(); Spend("late.actors", t0);
            long ti = Clock(); IconTick(); VolumeTick(); Spend("late.icons", ti); VoidTick();
            long t1 = Clock(); OrderTick(); ElementTick(); Spend("late.order", t1);
            if (_watchedName != null) WatchObjTick("late");
            t1 = Clock(); CropTick(); Spend("late.crops", t1); t1 = Clock(); BackdropTick(); Spend("late.backdrops", t1); t1 = Clock(); OverlayTick(); Spend("late.overlays", t1); t1 = Clock(); VeilTick(); Spend("late.veils", t1); t1 = Clock(); ScreenColourTick(); Spend("late.screen", t1); t1 = Clock(); ViewHoleTick(); Spend("late.holes", t1);
            AnimWatchTick();
            WhiteWatchTick();
            SpritesTick();
            ElementsLeftTick();
            try { ModGcTick(); } catch { }
            try { GcTick(); } catch (Exception ex) { if (_gcErrors++ < 3) MelonLogger.Warning("[OpenWorld] gc schedule: " + ex.Message); _gcSchedule = false; }
            t1 = Clock(); CameraTick(); CurtainTick(); AtWatchTick(); Spend("late.camera", t1); t1 = Clock(); GateTick(); Spend("late.gate", t1);
            WatchTick();
            Spend("late", t0);
            _lateEnd = Clock();
        }

        private static bool _resetsPatched;
        private static HarmonyLib.Harmony _harmony;

        /// <summary>
        /// LoadMap starts by clearing the services it was given: evl.yyv on dfjq and dfjr,
        /// MapDisplayService.ven (ezm slot 14) on dfjt, and gaq.Reset on dfjl and dfjm. They are the main
        /// map's own services, so for an extra renderer those calls are skipped while it starts loading.
        /// </summary>
        private static void PatchResets(MapRenderer main, StringBuilder sb)
        {
            PatchActorInfo();
            PatchPick();
            if (_resetsPatched) return;
            _resetsPatched = true;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SkipResetOfExtra)));
            var targets = new (string field, Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase obj, string method)[]
            {
                ("dfjq", main.dfjq, "yyv"), ("dfjr", main.dfjr, "yyv"), ("dfjt", main.dfjt, "ven"),
                ("dfjl", main.dfjl, "Reset"), ("dfjm", main.dfjm, "Reset"),
            };
            var assemblies = AppDomain.CurrentDomain.GetAssemblies().Where(x => x.GetName().Name.StartsWith("Il2Cpp")).ToArray();
            foreach (var (field, obj, method) in targets)
            {
                string cls = obj == null ? "null" : Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(
                    Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(obj.Pointer)) is var p && p != IntPtr.Zero
                        ? System.Runtime.InteropServices.Marshal.PtrToStringAnsi(p) : "?";
                Type t = null;
                foreach (var asm in assemblies)
                {
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); }
                    t = types.FirstOrDefault(x => x.Name == cls && x.GetMethods().Any(mm => mm.Name == method || mm.Name.EndsWith("_" + method)));
                    if (t != null) break;
                }
                var m = t?.GetMethods().FirstOrDefault(mm => mm.Name == method) ?? t?.GetMethods().FirstOrDefault(mm => mm.Name.EndsWith("_" + method));
                string state;
                if (m == null) state = "method not found";
                else
                {
                    try { _harmony.Patch(m, prefix: prefix); state = "patched " + t.FullName + "." + method; }
                    catch (Exception ex) { state = ex.GetType().Name + " " + ex.Message; }
                }
                sb.AppendLine($"reset {field} runtime={cls}: {state}");
            }
        }

        private static string V(Vector3 v) => $"({v.x:0.###},{v.y:0.###},{v.z:0.###})";

        private static void Describe(MapRenderer r, StringBuilder sb, string tag)
        {
            var go = r.gameObject;
            sb.AppendLine($"{tag} '{go.name}' pos={V(go.transform.position)} parent={(go.transform.parent ? go.transform.parent.name : "-")} " +
                          $"mapId={r.dfkf} rendered={r.currentMapRendered} active={go.activeInHierarchy}");
            foreach (var (name, g) in new[] { ("dfkh", r.dfkh), ("dfkn", r.dfkn) })
                if (g != null)
                    sb.AppendLine($"   {name} '{g.name}' pos={V(g.transform.position)} parent={(g.transform.parent ? g.transform.parent.name : "-")} children={g.transform.childCount}");
            var mr = r.dfkk;
            if (mr != null) sb.AppendLine($"   meshRenderer '{mr.gameObject.name}' bounds c={V(mr.bounds.center)} size={V(mr.bounds.size)} enabled={mr.enabled} " +
                                  $"under '{(mr.transform.parent ? mr.transform.parent.name : "-")}' root '{mr.transform.root.name}'");
        }

        private static void Run(string[] a, StringBuilder sb)
        {
            switch (a[0])
            {
                case "list":
                {
                    var main = Main();
                    sb.AppendLine("patched: " + string.Join(",", Patched)); sb.AppendLine("skippedCsr=" + SkippedCsr);
                    if (main != null) Describe(main, sb, "main");
                    for (int i = 0; i < Extra.Count; i++) Describe(Extra[i], sb, $"extra{i}");
                    foreach (var cam in Camera.allCameras)
                        sb.AppendLine($"camera '{cam.name}' pos={V(cam.transform.position)} ortho={cam.orthographic} size={cam.orthographicSize} " +
                                      $"aspect={cam.aspect:0.###} depth={cam.depth} mask={cam.cullingMask} clear={cam.clearFlags}");
                    try
                    {
                        var oxg = typeof(Il2Cpp.oh).GetMethod("oxg");
                        foreach (int c in new[] { 0, 1, 13, 14, 546, 559 })
                            sb.AppendLine($"cell {c} -> {oxg?.Invoke(null, new object[] { c })}");
                    }
                    catch (Exception ex) { sb.AppendLine("cells: " + ex.Message); }
                    break;
                }
                case "load":
                {
                    var main = Main() ?? throw new InvalidOperationException("no MapRenderer");
                    long mapId = long.Parse(a[1]);
                    var go = new GameObject($"OpenWorld Map Renderer {mapId}");
                    var r = go.AddComponent<MapRenderer>();
                    r.qcu(main.dfjh, main.dfji, main.dfjj, main.dfjk, main.dfjl, main.dfjn, main.dfjo, main.dfjp, main.dfjq,
                          main.dfjr, main.dfjt, main.dfjy, main.dfjs, main.dfjz, main.dfka, main.dfju, main.dfjx, main.dfjv,
                          main.dfjw, main.dfkb, main.dfjm);
                    Extra.Add(r);
                    PatchResets(main, sb);
                    // The game preloads the metadata (MapDisplayService.ved -> qdg) and LoadMap waits for it.
                    r.qdg(mapId);
                    ExtraIds.Add(mapId);
                    _suppress = true; _suppressUntil = _frame + 3;
                    r.qdh(mapId);
                    sb.AppendLine($"extra{Extra.Count - 1} loading {mapId}");
                    break;
                }
                case "cull":
                    Cull(Main(), sb);
                    break;
                case "bundles":
                    BundlesCommand(a, sb);
                    break;
                case "sampler":
                    SamplerCommand(a, sb);
                    break;
                case "modgchold":
                    if (a.Length > 1) _modGcHold = a[1] == "1";
                    if (a.Length > 2) _modGcHoldMb = long.Parse(a[2]);
                    if (a.Length > 3) _modGcHoldAfter = int.Parse(a[3]);
                    sb.AppendLine($"mod gc hold {_modGcHold} {_modGcHoldMb} MB, {_modGcHoldAfter} frames after the recentre: {ModGcHolds} held, {ModGcHoldsFailed} failed, {ModGcHoldsRanOut} ran out; collections {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
                    break;
                case "gcsched":
                    GcCommand(a, sb);
                    break;
                case "fadeunder":
                    if (a.Length > 1) { _fadeUnder = a[1] == "1"; foreach (var o in OverlayCopies) o.Shape = 0; _culledSignature = int.MinValue; _cullAgain = true; }
                    sb.AppendLine($"ground fade copies sorted with the ground, a queue after their slot: {_fadeUnder}");
                    break;
                case "fadekeep":
                    if (a.Length > 1) _fadeKeep = a[1] == "1";
                    sb.AppendLine($"ground fade copies kept when unchanged {_fadeKeep}: {FadeKeptN} times");
                    break;
                case "marginidx":
                    // Console "marginidx [0|1]": the margin rule's two piece indexes kept between culls (1) or built at each (0).
                    if (a.Length > 1) _marginReuse = a[1] == "1";
                    sb.AppendLine($"margin indexes kept {_marginReuse}: built {MarginIndexBuilt}, kept {MarginIndexKept}");
                    break;
                case "orphans":
                {
                    // Console "orphans": the materials made at run time that no renderer draws with, by who still holds them.
                    var used = new HashSet<IntPtr>();
                    foreach (var rr in Resources.FindObjectsOfTypeAll<Renderer>()) foreach (var m in rr.sharedMaterials) if (m != null) used.Add(m.Pointer);
                    var held = new Dictionary<IntPtr, string>();
                    void Hold(IntPtr p, string who) { if (!held.ContainsKey(p)) held[p] = who; }
                    foreach (var k in PivotOriginal.Keys) Hold(k, "pivot");
                    foreach (var k in BendOriginal.Keys) Hold(k, "bend");
                    foreach (var k in StencilTouched.Keys) Hold(k, "stencil");
                    foreach (var k in GhostMats.Values) if (k != null) Hold(k.Pointer, "ghost");
                    foreach (var k in Unified.Keys) Hold(k, "unified");
                    foreach (var k in KeywordsTaken.Keys) Hold(k, "keywords");
                    foreach (var v in LayerMats.Values) if (v != null) foreach (var m in v) if (m != null) Hold(m.Pointer, "layermats");
                    foreach (var v in FreeMaterial.Values) if (v != null) Hold(v.Pointer, "free");
                    foreach (var (o, _) in BuriedAssets) if (o != null) Hold(o.Pointer, "buried");
                    var by = new Dictionary<string, int>(); int n = 0;
                    var texNames = new Dictionary<string, int>();
                    foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                    {
                        if (m.GetInstanceID() >= 0 || used.Contains(m.Pointer)) continue;
                        n++;
                        int texes = 0, nulls = 0;
                        foreach (int prop in m.GetTexturePropertyNameIDs())
                        {
                            var t = m.GetTexture(prop);
                            if (t == null) nulls++; else { texes++; string tn = t.name; texNames[tn] = texNames.TryGetValue(tn, out int c0) ? c0 + 1 : 1; }
                        }
                        string k = $"{m.shader?.name ?? "-"} q{m.renderQueue} {(held.TryGetValue(m.Pointer, out var w) ? w : "nobody")} tex {texes}/{texes + nulls}";
                        by[k] = by.TryGetValue(k, out int c) ? c + 1 : 1;
                    }
                    sb.AppendLine($"orphan run-time materials {n}: " + string.Join(", ", by.OrderByDescending(kv => kv.Value).Take(14).Select(kv => $"{kv.Key}: {kv.Value}")));
                    sb.AppendLine("their textures: " + string.Join(", ", texNames.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"'{kv.Key}' {kv.Value}")));
                    // The textures made at run time: those some material still points at, and those none does (with their size).
                    var refd = new HashSet<IntPtr>();
                    foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                        foreach (int prop in m.GetTexturePropertyNameIDs()) { var t = m.GetTexture(prop); if (t != null) refd.Add(t.Pointer); }
                    int rt = 0, unref = 0; long rtBytes = 0, unrefBytes = 0;
                    var unrefNames = new Dictionary<string, int>();
                    foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
                    {
                        if (t.GetInstanceID() >= 0) continue;
                        rt++; long bytes = (long)t.width * t.height * 4; rtBytes += bytes;
                        if (refd.Contains(t.Pointer)) continue;
                        unref++; unrefBytes += bytes;
                        string tn = t.name.Length > 24 ? t.name.Substring(0, 24) : t.name; unrefNames[tn] = unrefNames.TryGetValue(tn, out int c1) ? c1 + 1 : 1;
                    }
                    sb.AppendLine($"run-time textures {rt} ({rtBytes / 1048576} MB), on no material {unref} ({unrefBytes / 1048576} MB): " +
                                  string.Join(", ", unrefNames.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"'{kv.Key}' {kv.Value}")));
                    sb.AppendLine($"held: pivot {PivotOriginal.Count} bend {BendOriginal.Count} stencil {StencilTouched.Count} ghost {GhostMats.Count} unified {Unified.Count} keywords {KeywordsTaken.Count} layermats {LayerMats.Count} free {FreeMaterial.Count} buried {BuriedAssets.Count}");
                    break;
                }
                case "matnames":
                {
                    // Console "matnames": the live materials by name, most first (a leak shows as one name in thousands).
                    var all = Resources.FindObjectsOfTypeAll<Material>();
                    var byName = new Dictionary<string, int>();
                    foreach (var m in all) { string n = m.name; byName[n] = byName.TryGetValue(n, out int k) ? k + 1 : 1; }
                    sb.AppendLine($"materials {all.Length}: " + string.Join(", ", byName.OrderByDescending(kv => kv.Value).Take(15).Select(kv => $"'{kv.Key}' {kv.Value}")));
                    // Those no renderer draws with, by their main texture's name and queue.
                    var used = new HashSet<IntPtr>();
                    foreach (var rr in Resources.FindObjectsOfTypeAll<Renderer>()) foreach (var m in rr.sharedMaterials) if (m != null) used.Add(m.Pointer);
                    var orphans = new Dictionary<string, int>(); int orphanCount = 0, negative = 0;
                    foreach (var m in all)
                    {
                        if (used.Contains(m.Pointer)) continue;
                        orphanCount++; if (m.GetInstanceID() < 0) negative++;
                        var t = m.HasProperty("_MainTex") ? m.mainTexture : null;
                        string k = $"{m.name}|{(t != null ? t.name : "-")}|q{m.renderQueue}";
                        orphans[k] = orphans.TryGetValue(k, out int n2) ? n2 + 1 : 1;
                    }
                    sb.AppendLine($"unused {orphanCount} (made at run time {negative}): " + string.Join(", ", orphans.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} {kv.Value}")));
                    break;
                }
                case "unloads":
                    UnloadCommand(a, sb);
                    break;
                case "warmup":
                {
                    // Console "warmup": every variant of every loaded shader made ready for the GPU now.
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Shader.WarmupAllShaders();
                    sb.AppendLine($"shaders warmed in {sw.ElapsedMilliseconds} ms");
                    break;
                }
                case "loadprio":
                    // Console "loadprio [0-4 priority] [upload slice ms] [upload buffer MB]": how much of a frame the
                    // engine gives to finishing background loads.
                    if (a.Length > 1) Application.backgroundLoadingPriority = (ThreadPriority)int.Parse(a[1]);
                    if (a.Length > 2) QualitySettings.asyncUploadTimeSlice = int.Parse(a[2]);
                    if (a.Length > 3) QualitySettings.asyncUploadBufferSize = int.Parse(a[3]);
                    sb.AppendLine($"background loading {Application.backgroundLoadingPriority}, upload slice {QualitySettings.asyncUploadTimeSlice} ms, " +
                                  $"buffer {QualitySettings.asyncUploadBufferSize} MB, persistent {QualitySettings.asyncUploadPersistentBuffer}");
                    break;
                case "stencil":
                    StencilCommand(a, sb);
                    break;
                case "recull":
                    Uncull();
                    Cull(Main(), sb);
                    break;
                case "pipeline":
                {
                    var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                    if (a.Length > 1) UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching = a[1] != "0";
                    sb.AppendLine($"pipeline {(rp == null ? "built-in" : rp.name + " " + rp.GetIl2CppType().FullName)}; srp batching {UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching}; " +
                                  $"graphics {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName}; instancing {SystemInfo.supportsInstancing}");
                    break;
                }
                case "unify":
                    if (a.Length > 1)
                    {
                        _unify = a[1] != "0"; if (a.Length > 2) { Ununify(); _unifyWhat = a[2]; }
                        if (!_unify) Ununify();
                        else foreach (var g in Gates.Values) Unify(g.Rend);
                    }
                    sb.AppendLine(GateReport());
                    break;
                case "timescale":
                    if (a.Length > 1) Time.timeScale = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
                    sb.AppendLine($"timeScale {Time.timeScale}");
                    break;
                case "loading":
                    if (a.Length > 1) Application.backgroundLoadingPriority = (UnityEngine.ThreadPriority)int.Parse(a[1]);
                    if (a.Length > 2) UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds = ulong.Parse(a[2]) * 1000UL;
                    sb.AppendLine($"background loading {Application.backgroundLoadingPriority}; gc {UnityEngine.Scripting.GarbageCollector.GCMode} incremental {UnityEngine.Scripting.GarbageCollector.isIncremental} " +
                                  $"slice {UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds / 1000} us; heap {GC.GetTotalMemory(false) / 1048576} MB managed (mod)");
                    break;
                case "nupdate":
                    if (a.Length > 1) _skipNeighbourUpdate = a[1] == "1";
                    sb.AppendLine(NeighbourTicksNote());
                    break;
                case "modcost":
                    ModCostCommand(a, sb);
                    break;
                case "allocprobe":
                    AllocProbeCommand(a, sb);
                    break;
                case "alloc":
                    // The report covers what was tracked so far; "alloc 1" then starts afresh, "alloc 0" stops.
                    sb.AppendLine(AllocReport());
                    if (a.Length > 1) { _allocTrack = a[1] != "0"; AllocBy.Clear(); _allocSince = Clock(); _heapLast = 0; }
                    break;
                case "mathtest":
                {
                    int n = 2000; float acc = 0; var v = new Vector3(1.5f, 2.5f, 3f); var w = new Vector2(3f, 4f);
                    long Heap() => Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
                    void T(string what, Action f) { long h0 = Heap(); for (int i = 0; i < n; i++) f(); sb.Append($"{what} {(Heap() - h0) / (double)n:0} B; "); }
                    T("RoundToInt", () => acc += Mathf.RoundToInt(acc * 0.001f));
                    T("FloorToInt", () => acc += Mathf.FloorToInt(acc * 0.001f));
                    T("Lerp", () => acc += Mathf.Lerp(0f, 1f, 0.5f));
                    T("Clamp", () => acc += Mathf.Clamp(acc, 0f, 1f));
                    T("Exp", () => acc += Mathf.Exp(-0.1f));
                    T("MoveTowards", () => acc += Mathf.MoveTowards(0f, 1f, 0.1f));
                    T("v3+", () => { var x = v + v; acc += x.x; });
                    T("v3-", () => { var x = v - v; acc += x.x; });
                    T("v3*", () => { var x = v * 2f; acc += x.x; });
                    T("v3.sqrMagnitude", () => acc += v.sqrMagnitude);
                    T("v3.magnitude", () => acc += v.magnitude);
                    T("v3.Lerp", () => acc += Vector3.Lerp(v, v, 0.5f).x);
                    T("v2.magnitude", () => acc += w.magnitude);
                    T("v2-", () => acc += (w - w).x);
                    T("v2 from v3", () => acc += ((Vector2)v).x);
                    T("new v3", () => acc += new Vector3(1, 2, 3).x);
                    T("Time.unscaledDeltaTime", () => acc += Time.unscaledDeltaTime);
                    T("Time.frameCount", () => acc += Time.frameCount);
                    sb.AppendLine($"({acc:0})");
                    break;
                }
                case "tickbench":
                {
                    // tickbench actors|order|crops|gate|camera|lateobjects [n]: the game heap each call of a tick grows by.
                    int n = a.Length > 2 ? int.Parse(a[2]) : 200;
                    Action f = (a.Length > 1 ? a[1] : "") switch
                    {
                        "actors" => ActorTick, "order" => OrderTick, "crops" => CropTick, "gate" => () => { _gateDirty = true; GateTick(); },
                        "camera" => CameraTick, "anim" => AnimWatchTick, _ => null
                    };
                    if (f == null) { sb.AppendLine("tickbench actors|order|crops|gate|camera|anim [n]"); break; }
                    long h0 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size(); long c0 = Clock();
                    for (int i = 0; i < n; i++) f();
                    long h1 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
                    sb.AppendLine($"{a[1]}: {(h1 - h0) / (double)n:0} B and {(Clock() - c0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / n:0.000} ms a call over {n}");
                    break;
                }
                case "boxtest":
                {
                    int n = a.Length > 1 ? int.Parse(a[1]) : 10000;
                    var t = _entitiesRoot ?? Camera.main?.transform;
                    if (t == null) { sb.AppendLine("nothing to test on"); break; }
                    long h0 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size(); int sum = 0;
                    for (int i = 0; i < n; i++) sum += t.childCount;
                    long h1 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size(); float fx = 0;
                    for (int i = 0; i < n; i++) fx += t.position.x;
                    long h2 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size(); int nul = 0;
                    for (int i = 0; i < n; i++) if (t == null) nul++;
                    long h3 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
                    for (int i = 0; i < n; i++) if (t.gameObject.activeSelf) nul++;
                    long h4 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
                    sb.AppendLine($"bytes per call: childCount {(h1 - h0) / (double)n:0.0}, position {(h2 - h1) / (double)n:0.0}, == null {(h3 - h2) / (double)n:0.0}, gameObject.activeSelf {(h4 - h3) / (double)n:0.0}");
                    long f0 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size(); int fs = 0; float ff = 0; int alive = 0;
                    for (int i = 0; i < n; i++) fs += ChildCountOf(t);
                    long f1 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
                    for (int i = 0; i < n; i++) ff += PositionOf(t).x;
                    long f2 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
                    for (int i = 0; i < n; i++) if (Alive(t)) alive++;
                    long f3 = Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_get_used_size();
                    var lp = LocalPositionOf(t); var lw = t.localPosition; var pw = t.position;
                    sb.AppendLine($"fast ({FastNote}): childCount {(f1 - f0) / (double)n:0.0} B (same {fs == sum}), position {(f2 - f1) / (double)n:0.0} B (same {Math.Abs(ff - fx) < 1f}), alive {(f3 - f2) / (double)n:0.0} B ({alive == n}); " +
                                  $"local {lp} vs {lw}; world {PositionOf(t)} vs {pw}");
                    break;
                }
                case "patchlist":
                case "unpatch":
                {
                    // patchlist: every patched method with its parameter types; unpatch NAME: takes the mod's patch
                    // method NAME off every method it is on (a probe: restart the client afterwards).
                    foreach (var m in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
                    {
                        var info = HarmonyLib.Harmony.GetPatchInfo(m);
                        var mine = info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers).Select(x => x.PatchMethod).ToList();
                        if (a[0] == "unpatch")
                        {
                            foreach (var pm in mine.Where(x => a.Length > 1 && x.Name == a[1]))
                            { new HarmonyLib.Harmony(info.Owners.First()).Unpatch(m, pm); sb.AppendLine("unpatched " + m.DeclaringType?.Name + "." + m.Name); break; }
                            continue;
                        }
                        sb.AppendLine($"{m.DeclaringType?.Name}.{m.Name}({string.Join(", ", m.GetParameters().Select(x => x.ParameterType.Name))}) <- {string.Join(",", mine.Select(x => x.Name))}");
                    }
                    break;
                }
                case "patchcalls":
                    sb.AppendLine($"frame {_frame}: " + string.Join(" ", PatchCalls.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
                    PatchCalls.Clear();
                    break;
                case "lively":
                {
                    int lively = 0, objs = 0; var names = new Dictionary<string, int>();
                    foreach (var (ptr, c) in Containers)
                        if (c.lively)
                        {
                            lively++; objs += c.count;
                            string n = NameOf.TryGetValue(ptr, out var nm) ? nm : "?";
                            names[n] = names.TryGetValue(n, out int k) ? k + c.count : c.count;
                        }
                    sb.AppendLine($"containers {Containers.Count}, lively {lively} with {objs} objects: " + string.Join(" ", names.OrderByDescending(x => x.Value).Take(10).Select(x => $"{x.Key}:{x.Value}")));
                    break;
                }
                case "gate":
                    if (a.Length > 1)
                    {
                        bool on = a[1] != "0";
                        if (!on && _gate) GiveSubmeshesBack();
                        _gate = on; _culledSignature = 0;
                        if (a.Length > 2) _gatePad = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                        _gateDirty = true;
                    }
                    sb.AppendLine(GateReport());
                    break;
                case "uncull":
                    Uncull();
                    sb.AppendLine("restored");
                    break;
                case "svc":
                    Services(sb);
                    break;
                case "disp":
                    DisplayableStats(sb);
                    break;
                case "icons":
                    if (a.Length > 1) _fixIcons = a[1] == "1";
                    sb.AppendLine($"icons over their entities {_fixIcons}: {_iconContainers.Length} listed, {IconsPlaced} moves, {IconErrors} errors; lost quest marks hidden {MarksHidden}, still hidden {LostMarks.Count}; centre particles kept {ParticleSaves}");
                    break;
                case "iconprobe":
                {
                    // Console "iconprobe": the entity icon containers and what their fields hold.
                    var type = typeof(Il2CppCore.Services.Entities.EntityIconService.Icons.EntityIconContainer);
                    var props = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
                    sb.AppendLine("fields: " + string.Join(" ", props.Select(p => p.PropertyType.Name + " " + p.Name)));
                    foreach (var c in UnityEngine.Object.FindObjectsOfType<Il2CppCore.Services.Entities.EntityIconService.Icons.EntityIconContainer>())
                    {
                        var vals = new List<string>();
                        foreach (var p in props)
                        {
                            try
                            {
                                var v = p.GetValue(c);
                                vals.Add(p.Name + "=" + (v is Component comp ? comp.name + "@" + comp.transform.position : v is UnityEngine.Object uo ? uo.name : v?.ToString() ?? "null"));
                            }
                            catch (Exception ex) { vals.Add(p.Name + "!" + ex.GetType().Name); }
                        }
                        string ent = "-";
                        try
                        {
                            var e = c.dnre;
                            if (e != null)
                            {
                                var parts = new List<string>();
                                foreach (var ep in e.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                                {
                                    var tn = ep.PropertyType;
                                    if (tn != typeof(Transform) && tn != typeof(GameObject) && tn != typeof(long) && tn != typeof(double) && tn != typeof(short)) continue;
                                    try { var v = ep.GetValue(e); parts.Add(ep.Name + "=" + (v is Transform tt ? tt.name + "@" + tt.position : v is GameObject g ? g.name + "@" + g.transform.position : v?.ToString())); }
                                    catch { }
                                }
                                ent = string.Join(" ", parts);
                            }
                        }
                        catch (Exception ex) { ent = ex.GetType().Name; }
                        sb.AppendLine($"container at {c.transform.position} parent {c.transform.parent?.name}: entity {ent} id {c.fjyy} " + string.Join(" ", vals.Where(v => !v.StartsWith("dnqw") && !v.StartsWith("dnqx") && !v.StartsWith("dnqu"))));
                    }
                    break;
                }
                case "volumes":
                    VolumesCommand(a, sb);
                    break;
                case "burst":
                    // Console "burst <folder> <frames> <every>": the game's frame every few frames, named by frame,
                    // to look for black or broken frames while the character crosses into another map.
                    _burstDir = a[1]; _burstLeft = a.Length > 2 ? int.Parse(a[2]) : 300; _burstEvery = a.Length > 3 ? Math.Max(1, int.Parse(a[3])) : 2;
                    // "fast [scale]" after them: copied on the graphics card and written when the burst ends (Burst.cs).
                    if (a.Length > 4 && a[4] == "fast")
                    {
                        _fastScale = a.Length > 5 ? Math.Max(1, int.Parse(a[5])) : 2; _fastName = _frame;
                        // "ring <after>": the last <frames> pictures before a map change is asked, and <after> past it.
                        _fastRingAfter = a.Length > 7 && a[6] == "ring" ? int.Parse(a[7]) : 0;
                        _fastRing = _fastRingAfter > 0 ? (_burstLeft + _fastRingAfter) / _burstEvery : 0;
                        if (_fastRing > 0) _burstLeft = 60000;       // given up after that many frames with no map change
                        StartFastBurst();
                    }
                    else _fastBurst = false;
                    sb.AppendLine($"burst into {_burstDir}: {_burstLeft} frames, one in {_burstEvery}{(_fastBurst ? $", fast at 1/{_fastScale}" : "")}; last fast burst: {GrabsDone} grabbed, {GrabsLost} lost {GrabNote}");
                    break;
                case "shot":
                    // The game's own frame: window captures can return a stale picture.
                    ScreenCapture.CaptureScreenshot(a[1]);
                    sb.AppendLine("shot " + a[1]);
                    break;
                case "sprites":
                {
                    // Console "sprites <name part>": active sprite renderers whose sprite name holds the part.
                    string part = a.Length > 1 ? a[1] : "quest";
                    foreach (var sr in UnityEngine.Object.FindObjectsOfType<SpriteRenderer>())
                    {
                        var sp = sr.sprite;
                        if (sp == null || sp.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string path = sr.name;
                        for (var up = sr.transform.parent; up != null && path.Length < 140; up = up.parent) path = up.name + "/" + path;
                        var at = sr.transform.position;
                        sb.AppendLine($"{path} sprite {sp.name} at {at.x:0},{at.y:0} enabled {sr.enabled} active {sr.gameObject.activeInHierarchy} size {sr.bounds.size.x:0}x{sr.bounds.size.y:0} queue {(sr.sharedMaterial != null ? sr.sharedMaterial.renderQueue : -1)} layer {sr.sortingLayerName}");
                    }
                    break;
                }
                case "findgo":
                {
                    // Console "findgo <name part|*> [x y radius]": active objects by name, or near a world point.
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    string part = a.Length > 1 ? a[1] : "*";
                    bool near = a.Length > 4;
                    float fx = near ? float.Parse(a[2], inv) : 0, fy = near ? float.Parse(a[3], inv) : 0, fr = near ? float.Parse(a[4], inv) : 0;
                    int shown = 0;
                    foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
                    {
                        string n = t.name;
                        // "@Type": objects with a component whose type name contains Type.
                        if (part.StartsWith("@"))
                        {
                            string want = part.Substring(1);
                            if (!t.GetComponents<Component>().Any(c => c != null && c.GetIl2CppType().Name.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                        }
                        else if (part != "*" && n.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var at = t.position;
                        if (near && (Math.Abs(at.x - fx) > fr || Math.Abs(at.y - fy) > fr)) continue;
                        if (!t.gameObject.activeInHierarchy) continue;
                        string path = n;
                        for (var up = t.parent; up != null && path.Length < 160; up = up.parent) path = up.name + "/" + path;
                        var comps = string.Join(",", t.GetComponents<Component>().Select(c => c.GetIl2CppType().Name).Where(x => x != "Transform" && x != "RectTransform"));
                        string extra = "";
                        var sr = t.GetComponent<SpriteRenderer>();
                        if (sr != null) extra = $" sprite {(sr.sprite != null ? sr.sprite.name : "none")} enabled {sr.enabled} order {sr.sortingOrder} layer {sr.sortingLayerName} alpha {sr.color.a:0.00} queue {(sr.sharedMaterial != null ? sr.sharedMaterial.renderQueue : -1)} size {sr.bounds.size.x:0}x{sr.bounds.size.y:0} scale {t.lossyScale.x:0.00} visible {sr.isVisible} golayer {t.gameObject.layer} masked {sr.maskInteraction} shader {(sr.sharedMaterial != null ? sr.sharedMaterial.shader.name : "-")}";
                        var mr = sr == null ? t.GetComponent<MeshRenderer>() : null;
                        if (mr != null && t.position == Vector3.zero && part != "*")
                        {
                            var bb = mr.bounds;
                            extra = $" bounds {bb.center.x:0},{bb.center.y:0} size {bb.size.x:0}x{bb.size.y:0} enabled {mr.enabled} visible {mr.isVisible} queue {(mr.sharedMaterial != null ? mr.sharedMaterial.renderQueue : -1)}";
                        }
                        var psr = t.GetComponent<ParticleSystemRenderer>();
                        if (psr != null)
                        {
                            var pm = psr.sharedMaterial; var bb = psr.bounds;
                            extra = $" enabled {psr.enabled} visible {psr.isVisible} order {psr.sortingOrder} layer {psr.sortingLayerName} queue {(pm != null ? pm.renderQueue : -1)} material {(pm != null ? pm.name : "-")} stencil {(pm != null && pm.HasProperty("_StencilComp") ? pm.GetFloat("_StencilComp") + "/" + pm.GetFloat("_StencilRef") : "-")} bounds {bb.center.x:0},{bb.center.y:0} size {bb.size.x:0}x{bb.size.y:0}";
                        }
                        var cam = t.GetComponent<Camera>();
                        if (cam != null) extra = $" mask {cam.cullingMask:X} size {cam.orthographicSize:0} depth {cam.depth} enabled {cam.enabled} clear {cam.clearFlags} background {cam.backgroundColor}";
                        sb.AppendLine($"{path} at {at.x:0},{at.y:0},{at.z:0} [{comps}]{extra}");
                        if (++shown >= 60) break;
                    }
                    break;
                }
                case "tree":
                    Tree(a[1], a.Length > 2 ? int.Parse(a[2]) : 2, sb);
                    break;
                case "globals":
                    Globals(sb, a.Length > 1);
                    break;
                case "shader":
                    ShaderProps(sb);
                    break;
                case "mesh":
                    MeshProbe(a, sb);
                    break;
                case "walk":
                    _goal = new Vector3(float.Parse(a[1]), float.Parse(a[2]), 0); _hopTo = 0; _aim = false;
                    if (Il2Cpp.oh.oxa(_goal.Value) >= 0) { _hopTo = Main().dfkf; sb.AppendLine("inside the current map"); }
                    else { Hop(Main()); sb.AppendLine($"hop to {_hopTo} goal {_goal}"); }
                    break;
                case "scenery":
                    SceneryCommand(a, sb);
                    break;
                case "pivots":
                    PivotCheck(sb);
                    break;
                case "anim":
                    AnimProbe(a, sb);
                    break;
                case "matset":
                    MatSet(a, sb);
                    break;
                case "mats":
                    MatsProbe(sb);
                    break;
                case "bgcolor":
                {
                    // bgcolor r g b: the main camera's clear colour (what shows where no map draws)
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var camGo = GameObject.Find("MainRenderCamera(Clone)");
                    var c = camGo != null ? camGo.GetComponent<Camera>() : null;
                    if (c == null) { sb.AppendLine("no camera"); break; }
                    if (a.Length > 3) c.backgroundColor = new Color(float.Parse(a[1], inv), float.Parse(a[2], inv), float.Parse(a[3], inv), 1f);
                    if (a.Length == 2 && a[1] == "rim") { _voidRim = !_voidRim; _voidFor = 0; }
                    else if (a.Length == 2) _voidFill = a[1] == "1";
                    sb.AppendLine($"background {c.backgroundColor}; map's own {_mainBackground}; fill voids {_voidFill} rim {_voidRim}: {VoidNote}");
                    break;
                }
                case "placecut":
                    // placecut [0|1]: a neighbour is placed in one frame and cut and shown in the next
                    if (a.Length > 1) _placeThenCut = a[1] == "1";
                    sb.AppendLine($"place, then cut in the next frame: {_placeThenCut}");
                    break;
                case "hold":
                    // hold [0|1]: while the client loads its own map, no neighbour load starts and none is placed
                    if (a.Length > 1) _holdForMain = a[1] == "1";
                    sb.AppendLine($"neighbours held while the client loads its own map: {_holdForMain}");
                    break;
                case "movecost": MoveCostCommand(a, sb); break;
                case "gameerrors": GameErrorsCommand(a, sb); break;
                case "sigwhy":
                    if (a.Length > 1 && a[1] == "clear") { Array.Clear(SigWhy, 0, SigWhy.Length); sb.AppendLine("cleared"); break; }
                    sb.AppendLine($"layers whose signature changed, by the first part that did: head {SigWhy[0]}, near maps {SigWhy[1]}, faint pieces {SigWhy[2]}, stretches below {SigWhy[3]}, tall cuts {SigWhy[4]}; never ruled {SigWhy[5]}");
                    break;
                case "nearwhy":
                    if (a.Length > 1 && a[1] == "clear") { Array.Clear(NearWhy, 0, NearWhy.Length); NearWhyMaps.Clear(); sb.AppendLine("cleared"); break; }
                    if (a.Length > 1) _nearWhy = a[1] == "1";
                    sb.AppendLine($"near-maps changes ({_nearWhy}): came {NearWhy[0]}, went {NearWhy[1]}, moved {NearWhy[2]}, ground flipped {NearWhy[3]}, of them the main map {NearWhy[4]}, nothing seen {NearWhy[5]}");
                    foreach (var kv in NearWhyMaps.OrderByDescending(k => k.Value).Take(a.Length > 2 ? int.Parse(a[2]) : 12)) sb.AppendLine($"  {kv.Value} {kv.Key}");
                    break;
                case "handoffcut":
                    if (a.Length > 1) _handoffWaitsCut = a[1] == "1";
                    if (a.Length > 2) _handoffCutWaitMost = int.Parse(a[2]);
                    sb.AppendLine($"handoff waits for the current map's cut {_handoffWaitsCut} (at most {_handoffCutWaitMost} frames): {HandoffCutWaits} frames waited, {HandoffOrderWaits} for the order, {HandoffsHeld} handoffs; last cull left {_centreLeft} current layers (frame {_centreLeftFrame})");
                    break;
                case "centrewaits":
                    if (a.Length > 1) _centreWaits = a[1] == "1";
                    sb.AppendLine($"the client's held new map is culled within the budget {_centreWaits} ({CentreCullsSpread} culls so far)");
                    break;
                case "cullhist":
                    if (a.Length > 1 && a[1] == "clear") { CullHist.Clear(); sb.AppendLine("cleared"); break; }
                    foreach (var line in CullHist.Skip(Math.Max(0, CullHist.Count - (a.Length > 1 ? int.Parse(a[1]) : 400)))) sb.AppendLine(line);
                    break;
                case "aliaslooks":
                    if (a.Length > 1) _aliasLooks = a[1] == "1";
                    sb.AppendLine($"aliases keep their looks at the client's own load {_aliasLooks}: emptying skipped {LooksKept} times, {AliasLooksKept} looks not built again");
                    break;
                case "methods":
                {
                    // Console "methods TYPE.METHOD" (METHOD "*" for all, with the properties): every overload's parameters and return type (TYPE without Il2Cpp).
                    int dot = a[1].LastIndexOf('.');
                    string tn = a[1].Substring(0, dot), mn = a[1].Substring(dot + 1);
                    var type = AppDomain.CurrentDomain.GetAssemblies().Select(x => { try { return x.GetType("Il2Cpp" + tn) ?? x.GetType("Il2Cpp." + tn); } catch { return null; } }).FirstOrDefault(t => t != null);
                    if (type == null) { sb.AppendLine("no type " + tn); break; }
                    foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly).Where(x => x.Name == mn || mn == "*"))
                        sb.AppendLine($"  {m.ReturnType.Name} {m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.FullName))})");
                    foreach (var f in type.GetProperties().Where(x => mn == "*").Take(60)) sb.AppendLine($"  prop {f.PropertyType.Name} {f.Name}");
                    break;
                }
                case "cullbudget":
                    if (a.Length > 1) _cullBudgetMs = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 2) _cutWaitsForPreload = a[2] == "1";
                    if (a.Length > 3) _heavyMs = float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 4) _handoffLater = a[4] != "0";
                    if (a.Length > 5) _cullWaitMost = int.Parse(a[5]);
                    sb.AppendLine($"handoff a frame after the recentre {_handoffLater}: {HandoffsLater} times, {LayersHeld} layers kept out of sight for a frame, {HandoffOrderWaits} frames more for the client's order; last {HandoffNote}");
                    sb.AppendLine($"long frames: over {_heavyMs} ms before the mod's turn a cut waits, {_cullWaitMost} frames at most (so far {CullsWaitedHeavy}) and the walk after a map change too ({WalksWaitedHeavy})");
                    sb.AppendLine($"cull budget {_cullBudgetMs} ms (waits for a preload {_cutWaitsForPreload}); culls cut {CullsCut}, layers put off {LayersPutOff}, cuts put off for a preload {CutsAfterPreload}");
                    break;
                case "keepaliases":
                    if (a.Length > 1) _keepAliases = a[1] == "1";
                    try
                    {
                        var mm = Main();
                        foreach (var (fname, svc) in new (string, Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)[] { ("dfjq", mm?.dfjq), ("dfjr", mm?.dfjr) })
                        {
                            var k = svc?.TryCast<Il2Cpp.ekf>();
                            var rp = svc?.TryCast<Il2CppCore.Services.Entities.RoleplayEntitiesService.RoleplayEntitiesService>();
                            string cls = svc == null ? "" : System.Runtime.InteropServices.Marshal.PtrToStringAnsi(Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(svc.Pointer)));
                            long minId = 0; int aliasCount = 0;
                            if (rp != null) foreach (var kv in rp.dnil) { if (kv.Key < minId) minId = kv.Key; if (kv.Key <= -AliasBase) aliasCount++; }
                            sb.AppendLine($"{fname} runtime {cls} rp {(rp != null)} dnil {(rp == null ? -1 : rp.dnil.Count)} aliases there {aliasCount}");
                            sb.AppendLine($"{fname}: {(svc == null ? "null" : svc.GetType().Name)} ekf {(k != null)} entities {(k == null ? -1 : k.dobi.dggf.Count)} ids {(k == null ? -1 : k.dobi.dggg.Count)} first {(k == null || k.dobi.dggf.Count == 0 ? "" : k.dobi.dggf[0].dgdl.ToString())}");
                        }
                    }
                    catch (Exception ex) { sb.AppendLine("services: " + ex.Message); }
                    sb.AppendLine(ActorStats());
                    break;
                case "keepparticles":
                    if (a.Length > 1) _keepCentreParticles = a[1] == "1";
                    sb.AppendLine($"keep the current map's particles while a neighbour loads: {_keepCentreParticles} (saved {ParticleSaves}); far particles put behind the ground {FarParticlesMoved}, ground queue {_farGroundQueue}");
                    break;
                case "setglobals":
                    SetGlobalsCommand(a, sb);
                    break;
                case "texavg":
                    TextureMeans(a, sb);
                    break;
                case "matidx":
                    MatIndex(a, sb);
                    break;
                case "mat":
                    MatAt(a, sb);
                    break;
                case "wind":
                    WindProbe(a, sb);
                    break;
                case "hdp":
                    QueueProbe(sb);
                    break;
                case "block":
                    BlockSet(a, sb);
                    break;
                case "late":
                    LateStats(sb);
                    break;
                case "shader2":
                {
                    var sh = Main().dfkh.GetComponentsInChildren<MeshRenderer>(true).First(r => r.gameObject.name == "Layer_0").sharedMaterial.shader;
                    for (int i = int.Parse(a[1]); i < sh.GetPropertyCount(); i++) sb.Append(sh.GetPropertyName(i)).Append(':').Append(sh.GetPropertyType(i).ToString()[0]).Append(' ');
                    sb.AppendLine();
                    break;
                }
                case "cams":
                    Cams(sb);
                    break;
                case "roots":
                    Roots(sb);
                    break;
                case "bench":
                {
                    var mm = Main();
                    var mesh = mm.dfkh.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh).Where(x => x != null).OrderByDescending(x => x.vertexCount).First();
                    double Ms(long t) => (Clock() - t) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    long t0 = Clock(); var raw = mesh.vertices; double a1 = Ms(t0);
                    t0 = Clock(); var managed = (Vector3[])raw; double a2 = Ms(t0);
                    t0 = Clock(); var back = (Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>)managed; double a3 = Ms(t0);
                    t0 = Clock(); mesh.vertices = back; double a4 = Ms(t0);
                    t0 = Clock(); var uv = Managed(mesh.uv); double a5 = Ms(t0);
                    t0 = Clock(); var tris = SubIndices(mesh, 0); double a6 = Ms(t0);
                    t0 = Clock(); var mats = mm.dfkk.sharedMaterials; double a7 = Ms(t0);
                    t0 = Clock(); mesh.RecalculateBounds(); double a8 = Ms(t0);
                    sb.AppendLine($"mesh {mesh.vertexCount} vertices: read {a1:0.00} ms, to managed {a2:0.00}, to il2cpp {a3:0.00}, write {a4:0.00}, uv read+convert {a5:0.00}, triangles {a6:0.00} ({tris.Length}), " +
                                  $"materials {a7:0.00} ({mats.Length}), bounds {a8:0.00}");
                    sb.AppendLine($"cull cache misses (most submeshes {_maxSubs}): " + string.Join("; ", PieceMisses));
                    break;
                }
                case "view":
                    ViewCommand(a, sb);
                    break;
                case "rootcheck":
                {
                    long t0 = Clock();
                    var slow = UnityEngine.Object.FindObjectsOfType<Transform>().Where(t => t.parent == null).Select(t => t.Pointer).ToHashSet();
                    double msSlow = (Clock() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    t0 = Clock();
                    var fast = SceneRoots();
                    double msFast = (Clock() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    var fastSet = fast.Select(t => t.Pointer).ToHashSet();
                    sb.AppendLine($"whole search: {slow.Count} active roots in {msSlow:0.0} ms; scene roots: {fast.Count} in {msFast:0.0} ms; active roots missing from the scene roots {slow.Count(p => !fastSet.Contains(p))}; " +
                                  $"map roots {fast.Count(t => t.name.StartsWith("map_") || t.name.StartsWith("shadow_"))}");
                    break;
                }
                case "ents":
                    Ents(sb);
                    break;
                case "probe":
                    ProbeType(a[1], sb);
                    break;
                case "matshare": SharedMaterials(sb); break;
                case "ghostcheck": GhostCheck(sb); break;
                case "ghostruntime":
                    if (a.Length > 1) { _ghostRuntime = a[1] != "0"; if (_ghost == null) FreeGhostCache(); }
                    sb.AppendLine($"ghost copies of textures made at run time: {_ghostRuntime}");
                    break;
                case "backdrops": BackdropList(sb); break;
                case "sortorder": sb.AppendLine($"sort order: threw {SortOrderFailures}, skipped {SortOrderSkips}, known dead {DeadSorters.Count}"); break;
                case "frames":
                    // frames [0|1] [reach]: foreground pieces reaching past their map (the one-map screen's frame) hidden
                    if (a.Length > 1) _hideFrames = a[1] != "0";
                    if (a.Length > 2) _frameReach = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    _culledSignature = int.MinValue;
                    sb.AppendLine($"frames hidden {_hideFrames}, reach {_frameReach}");
                    break;
                case "rendoff":
                {
                    // "rendoff <mapId> <name prefix>": that map's renderers of that name turned off, or back on.
                    long id = long.Parse(a[1]);
                    var r = id == Main().dfkf ? Main() : ByMap.TryGetValue(id, out var nb) ? nb : null;
                    if (r == null || r.dfkh == null) { sb.AppendLine("no such map"); break; }
                    foreach (var rend in r.dfkh.GetComponentsInChildren<Renderer>(true))
                        if (rend.gameObject.name.StartsWith(a[2])) { rend.enabled = !rend.enabled; sb.AppendLine($"{rend.gameObject.name} on {rend.enabled}"); }
                    break;
                }
                case "cropwatch": _cropWatchPiece = int.Parse(a[1]); _cropWatch = a.Length > 2 ? int.Parse(a[2]) : 20; sb.AppendLine($"copies' materials followed {CropMaterialsFollowed}"); break;
                case "atwatch":
                    // Console "atwatch x y [frames] [min size]": from the next change of the current map, every frame, what
                    // "at" tells of that point (in the new map's frame); "atwatch" alone prints it.
                    if (a.Length > 2) { _atWatchArgs = new[] { "at", a[1], a[2], a.Length > 4 ? a[4] : "300" }; _atWatchFrames = a.Length > 3 ? int.Parse(a[3]) : 40; _atWatchFrom = _centerId; AtWatchLines.Clear(); sb.AppendLine($"armed from {_centerId}"); }
                    else { foreach (var l in AtWatchLines) sb.AppendLine(l); sb.AppendLine($"{AtWatchLines.Count} lines"); AtWatchLines.Clear(); }
                    break;
                case "at":
                    PiecesAt(a, sb);
                    break;
                case "members":
                {
                    // Console "members [methods]": what the client's map renderer holds (names and types), to look for data.
                    var mt = typeof(MapRenderer);
                    var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
                    if (a.Length > 2 && a[1] == "takes")
                    {
                        // "members takes Name": every method of the client with a parameter of that type (who handles a message).
                        string wanted = a[2];
                        var asm = typeof(Il2Cpp.ehl).Assembly;
                        Type[] types;
                        try { types = asm.GetTypes(); }
                        catch (System.Reflection.ReflectionTypeLoadException rex) { types = rex.Types; }
                        catch (Exception ex) { sb.AppendLine("types: " + ex.Message); types = new Type[0]; }
                        int looked = 0, found = 0;
                        foreach (var t in types)
                        {
                            try
                            {
                                if (t == null || t.Name == wanted) continue;
                                looked++;
                                foreach (var m in t.GetMethods(flags))
                                {
                                    try
                                    {
                                        var ps = m.GetParameters();
                                        bool takes = false;
                                        foreach (var p in ps) if (p.ParameterType.Name == wanted) takes = true;
                                        if (!takes) continue;
                                        found++;
                                        sb.AppendLine($"  {t.FullName}.{m.Name}({string.Join(", ", ps.Select(p => p.ParameterType.Name))}) -> {m.ReturnType.Name}");
                                    }
                                    catch { }
                                }
                            }
                            catch { }
                        }
                        sb.AppendLine($"{asm.GetName().Name}: {looked} types looked at, {found} methods take {wanted}");
                    }
                    else if (a.Length > 2 && a[1] == "type")
                    {
                        // "members type Name [Name...]": the same for any type of the client, found by its short or full name.
                        foreach (string wantedName in a.Skip(2))
                            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                            {
                                Type[] types;
                                try { types = asm.GetTypes(); }
                                catch (System.Reflection.ReflectionTypeLoadException rex) { types = rex.Types; }
                                catch { continue; }
                                foreach (var t in types)
                                {
                                    if (t == null || (t.Name != wantedName && t.FullName != wantedName && !t.FullName.EndsWith("." + wantedName) && !t.FullName.EndsWith("+" + wantedName))) continue;
                                    sb.AppendLine($"== {t.FullName} : {t.BaseType?.FullName} [{string.Join(", ", t.GetInterfaces().Select(i => i.Name).Take(6))}]");
                                    foreach (var p in t.GetProperties(flags)) sb.AppendLine($"  {p.PropertyType} {p.Name}");
                                    foreach (var f in t.GetFields(flags)) if (!f.Name.StartsWith("NativeFieldInfoPtr") && !f.Name.StartsWith("NativeMethodInfoPtr")) sb.AppendLine($"  field {f.FieldType} {f.Name}");
                                    foreach (var m in t.GetMethods(flags))
                                        if (!m.IsSpecialName) sb.AppendLine($"  {m.ReturnType.Name} {m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})");
                                }
                            }
                    }
                    else if (a.Length > 1)
                        foreach (var m in mt.GetMethods(flags))
                        {
                            if (m.IsSpecialName) continue;
                            sb.AppendLine($"{m.ReturnType.Name} {m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})");
                        }
                    else
                        foreach (var p in mt.GetProperties(flags))
                            sb.AppendLine($"{p.PropertyType} {p.Name}");
                    break;
                }
                case "sorted":
                {
                    // Console "sorted map [from count]": the client's own list of the sortable pieces of a map (five numbers each).
                    long sm = long.Parse(a[1]);
                    var smain = Main();
                    MapRenderer sr = smain != null && smain.dfkf == sm ? smain : ByMap.TryGetValue(sm, out var sn) ? sn : null;
                    if (sr == null) { sb.AppendLine("map not drawn"); break; }
                    int from = a.Length > 2 ? int.Parse(a[2]) : 0, count = a.Length > 3 ? int.Parse(a[3]) : 40;
                    foreach (var (label, list) in new[] { ("dfky", sr.dfky), ("dflg", sr.dflg) })
                    {
                        if (list == null) { sb.AppendLine($"{label}: none"); continue; }
                        sb.AppendLine($"{label}: {list.Count} entries");
                        var line = new StringBuilder();
                        for (int i2 = from; i2 < list.Count && i2 < from + count; i2++)
                        {
                            var e = list[i2];
                            line.Append(e == null ? "null " : $"[{e.ebct} {e.ebcu} {e.ebcv} {e.ebcw} {e.ebcx}] ");
                        }
                        sb.AppendLine(line.ToString());
                    }
                    try { sb.AppendLine($"dfkz (submesh descriptors): {sr.dfkz?.Count ?? -1}; dfla (cached materials): {sr.dfla?.Count ?? -1}; dflb {sr.dflb?.Count ?? -1}; dflc {sr.dflc?.Count ?? -1}; dfld {sr.dfld?.Count ?? -1}; dfle {sr.dfle?.Count ?? -1}; dflf {sr.dflf?.Length ?? -1}; dfkq {MapRenderer.dfkq} dfkr {MapRenderer.dfkr} dfks {MapRenderer.dfks} dfki {sr.dfki}"); }
                    catch (Exception ex) { sb.AppendLine("lists: " + ex.Message); }
                    break;
                }
                case "cells":
                {
                    // Console "cells map": the cell of every sortable piece as the map's own data tells it, and (on the
                    // current map) where the client put each thing that stands on it among those pieces.
                    long sm = long.Parse(a[1]);
                    var smain = Main();
                    MapRenderer sr = smain != null && smain.dfkf == sm ? smain : ByMap.TryGetValue(sm, out var sn) ? sn : null;
                    var smd = sr == null ? null : sr.dfkd ?? sr.dfke ?? sr.dfkt;
                    var els = smd?.elementIndices;
                    if (els == null) { sb.AppendLine("no element list"); break; }
                    int n = els.Count, backStart = 0, backCell = 0, lastStart = -1, lastCell = -1, firstStart = n > 0 ? els[0].ebcv : -1;
                    var starts = new List<(int start, int count, int cell, int nth, int mat)>();
                    for (int i2 = 0; i2 < n; i2++)
                    {
                        var e = els[i2];
                        if (e.ebcv < lastStart) backStart++;
                        if (e.ebct < lastCell) backCell++;
                        lastStart = e.ebcv; lastCell = e.ebct;
                        starts.Add((e.ebcv, e.ebcw, e.ebct, e.ebcu, e.ebcx));
                    }
                    var smesh = sr.dfkj;
                    sb.AppendLine($"{n} elements, first index {firstStart}, last ends {(n > 0 ? starts[n - 1].start + starts[n - 1].count : -1)}, mesh indices {(smesh != null ? Indices(smesh).Length : -1)}; out of order by index {backStart}, by cell {backCell}; metadata of {(sr.dfkd != null ? "dfkd" : sr.dfke != null ? "dfke" : "dfkt")}");
                    sb.AppendLine("first: " + string.Join(" ", starts.Take(12).Select(x => $"[c{x.cell}.{x.nth} {x.start}+{x.count} m{x.mat}]")));
                    if (sr != smain || smesh == null) break;
                    var smats = sr.dfkk.sharedMaterials;
                    var subs = new List<(int start, int q)>();
                    for (int s2 = 0; s2 < smesh.subMeshCount && s2 < smats.Length; s2++)
                        if (smats[s2] != null) subs.Add((smesh.GetSubMesh(s2).indexStart, smats[s2].renderQueue));
                    void Tell(Transform t2, string kind)
                    {
                        var r2 = t2.GetComponentInChildren<Renderer>(true);
                        if (r2 == null || r2.sharedMaterial == null) return;
                        int q2 = r2.sharedMaterial.renderQueue;
                        int at = int.MaxValue;
                        foreach (var (st, sq) in subs) if (sq > q2 && st < at) at = st;
                        int before = -1, after = -1;
                        foreach (var x in starts) { if (x.start < at) before = Math.Max(before, x.cell); else if (after < 0) after = x.cell; }
                        sb.AppendLine($"  {kind} {t2.name} cell by place {GameCellAt(t2.position.x, t2.position.y)} queue {q2}: pieces before it reach cell {before}, the next piece is of cell {after}");
                    }
                    foreach (var g in new[] { smain.dfkh, smain.dfkn })
                        if (g != null)
                            for (int i2 = 0; i2 < g.transform.childCount; i2++)
                            {
                                var c2 = g.transform.GetChild(i2);
                                if (c2.name != "AnimatedObjectRoot" && c2.name != "InteractiveRoot") continue;
                                for (int k2 = 0; k2 < c2.childCount; k2++) Tell(c2.GetChild(k2), c2.name == "InteractiveRoot" ? "interactive" : "animated");
                            }
                    if (_entitiesRoot != null)
                        for (int i2 = 0; i2 < _entitiesRoot.childCount && i2 < 40; i2++)
                        {
                            var c2 = _entitiesRoot.GetChild(i2);
                            if (!Aliased.TryGetValue(c2.Pointer, out var al) || al.Map == 0) Tell(c2, "entity");
                        }
                    break;
                }
                case "sortables":
                {
                    // Console "sortables map": what the client sorts among the pieces (its own list on the current map), and
                    // for each thing that stands on the map which of its components tells its place in that order.
                    long sm = long.Parse(a[1]);
                    var smain = Main();
                    MapRenderer sr = smain != null && smain.dfkf == sm ? smain : ByMap.TryGetValue(sm, out var sn) ? sn : null;
                    if (sr == null) { sb.AppendLine("map not drawn"); break; }
                    string Zd(Il2Cpp.zd z) => $"id {z.dfdx} dfdy {z.dfdy} dfdz {z.dfdz} fhll {z.fhll} dfee {z.dfee} flags {(z.fhlo ? 1 : 0)}{(z.fhlp ? 1 : 0)}{(z.fhlv ? 1 : 0)}{(z.dfeb ? 1 : 0)}{(z.dfec ? 1 : 0)}{(z.dfed ? 1 : 0)}{(z.dfef ? 1 : 0)} at {z.dfdw.x:0},{z.dfdw.y:0}";
                    foreach (var (label, list) in new[] { ("dflb", sr.dflb), ("dfld", sr.dfld) })
                    {
                        if (list == null) { sb.AppendLine($"{label}: none"); continue; }
                        sb.AppendLine($"{label}: {list.Count}");
                        int shown = 0;
                        for (int i2 = 0; i2 < list.Count && shown < 14; i2++)
                        {
                            var z = list[i2];
                            if (z == null) continue;
                            if (a.Length > 2 ? !a.Skip(2).Contains(z.dfdx.ToString()) : i2 > 3) continue;
                            sb.AppendLine($"  {label}[{i2}] {Zd(z)}"); shown++;
                        }
                    }
                    var (ra, rb) = MapRoots(sr);
                    foreach (var root in new[] { ra, rb })
                    {
                        if (!Alive(root)) continue;
                        foreach (var c2 in ChildrenOf(root))
                        {
                            string nm = NameCached(c2);
                            if (nm != "AnimatedObjectRoot" && nm != "InteractiveRoot") continue;
                            foreach (var o2 in ChildrenOf(c2))
                            {
                                var line = new StringBuilder($"  {nm[0]} {o2.name} cell by place {GameCellAt(o2.localPosition.x, o2.localPosition.y)}:");
                                foreach (var comp in o2.GetComponents<Component>())
                                {
                                    if (comp == null) continue;
                                    string tn = comp.GetIl2CppType().Name;
                                    line.Append(" " + tn);
                                    try { var z = comp.TryCast<Il2Cpp.zd>(); if (z != null) line.Append($" <{Zd(z)}>"); } catch (Exception ex) { line.Append(" <" + ex.GetType().Name + ">"); }
                                }
                                sb.AppendLine(line.ToString());
                            }
                        }
                    }
                    break;
                }
                case "watchobj":
                {
                    // Console "watchobj text": logs, frame by frame, every change in how that object is shown (hidden, moved
                    // to another parent, renderer or material off, destroyed), until "watchobj" alone.
                    _watchedName = a.Length > 1 ? a[1] : null; _watched = null; _watchObjState = null;
                    sb.AppendLine(_watchedName == null ? "watch ended" : "watching " + _watchedName);
                    break;
                }
                case "usables":
                    if (a.Length > 1) _showStated = a[1] != "0";
                    if (a.Length > 2) { _thingStands = a[2] != "0"; if (!_thingStands) ThingStandsClear(); }
                    sb.AppendLine(ElementStats());
                    sb.AppendLine(ThingStandStats());
                    break;
                case "whites":
                {
                    // Console "whites [all]": the things of the drawn maps (interactive and animated objects) that
                    // draw with no picture: a white box where a door or a barrel should be.
                    bool every = a.Length > 1;
                    int things = 0, blank = 0;
                    var wmain = Main();
                    var wmaps = ByMap.Select(kv => (id: kv.Key, r: kv.Value)).ToList();
                    if (wmain != null && !wmaps.Any(x => x.id == wmain.dfkf)) wmaps.Add((wmain.dfkf, wmain));
                    foreach (var (wid, wr) in wmaps)
                    {
                        if (wr == null) continue;
                        var wroots = new List<Transform>();
                        foreach (var g in new[] { wr.dfkh, wr.dfkn }) if (g != null && !wroots.Any(x => x.Pointer == g.transform.Pointer)) wroots.Add(g.transform);
                        if (OtherRoots.TryGetValue(wid, out var wother)) foreach (var o in wother) if (o != null && !wroots.Any(x => x.Pointer == o.Pointer)) wroots.Add(o);
                        foreach (var root in wroots)
                            foreach (var rend in root.GetComponentsInChildren<Renderer>(true))
                            {
                                var par = rend.transform.parent;
                                string under = null;
                                for (var p = par; p != null && under == null; p = p.parent) if (p.name == "InteractiveRoot" || p.name == "AnimatedObjectRoot") under = p.name;
                                if (under == null) continue;
                                things++;
                                var m = rend.sharedMaterial;
                                Texture tex = null; try { tex = m != null ? m.mainTexture : null; } catch { }
                                bool white = m == null || tex == null;
                                if (white) blank++;
                                if (!white && !every) continue;
                                var kinds = string.Join(",", rend.gameObject.GetComponents<Component>().Select(c => c == null ? "?" : c.GetIl2CppType().Name));
                                sb.AppendLine($"  {wid} {under}/{rend.gameObject.name} {(m == null ? "NO MATERIAL" : tex == null ? "NO PICTURE (" + m.shader.name + ")" : tex.name + " " + tex.width + "x" + tex.height)} on {rend.enabled && rend.gameObject.activeInHierarchy} at {rend.bounds.center.x:0},{rend.bounds.center.y:0} [{kinds}]");
                            }
                    }
                    sb.AppendLine($"{things} things, {blank} with no picture");
                    break;
                }
                case "curtain":
                    CurtainCommand(a, sb);
                    break;
                case "park": ParkCommand(a, sb); break;
                case "settle": SettleCommand(a, sb); break;
                case "holdworld":
                    // Console "holdworld [0|1]": the map left stays drawn while the client loads a board, a house or a dungeon room.
                    if (a.Length > 1) _holdWorld = a[1] == "1";
                    sb.AppendLine($"hold the world {_holdWorld}: {WorldsHeld} times by its shadow, {WorldsGhosted} by a ghost, {WorldsNotHeld} not held, {WorldHoldsTimedOut} given up, {WorldsReleasedLate} let go in the frame the board came; fights seen {FightsSeen}");
                    foreach (var line in HeldLog) sb.AppendLine("  " + line);
                    break;
                case "animstate":
                    AnimStateCommand(a, sb);
                    break;
                case "findobj":
                {
                    // Console "findobj text": every object whose name holds the text, shown or not: where it hangs and how.
                    int found = 0;
                    foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                    {
                        if (t == null || !t.name.Contains(a[1])) continue;
                        if (++found > 12) break;
                        var path = new StringBuilder(t.name);
                        for (var p = t.parent; p != null; p = p.parent) path.Insert(0, p.name + (p.gameObject.activeSelf ? "/" : "(off)/"));
                        var r = t.GetComponent<Renderer>();
                        var mf = t.GetComponent<MeshFilter>();
                        sb.AppendLine($"{path} self {t.gameObject.activeSelf} shown {t.gameObject.activeInHierarchy} at {t.position.x:0},{t.position.y:0} scale {t.lossyScale.x:0.##} renderer {(r == null ? "none" : (r.enabled ? "on" : "off") + (r.forceRenderingOff ? " forced off" : "") + " queue " + (r.sharedMaterial != null ? r.sharedMaterial.renderQueue.ToString() : "no material") + " order " + r.sortingOrder)} mesh {(mf == null ? "no filter" : mf.sharedMesh == null ? "none" : mf.sharedMesh.vertexCount + "v")}");
                    }
                    sb.AppendLine($"{found} found");
                    break;
                }
                case "statics":
                {
                    // Console "statics map": the map data's own word on where its interactive and animated things sort.
                    long sm = long.Parse(a[1]);
                    var smain = Main();
                    MapRenderer sr = smain != null && smain.dfkf == sm ? smain : ByMap.TryGetValue(sm, out var sn) ? sn : null;
                    var data = sr == null ? null : (sr.dfkd ?? sr.dfke ?? sr.dfkt)?.mapData;
                    if (data == null) { sb.AppendLine("no map data"); break; }
                    var inter = data.interactiveElements;
                    sb.AppendLine($"interactive {inter?.Count ?? -1}, bounding boxes {data.boundingBoxes?.Count ?? -1}, animated {data.animatedElements?.Count ?? -1}, sortable {data.sortableElements?.Count ?? -1}");
                    if (inter != null)
                        for (int i2 = 0; i2 < inter.Count; i2++)
                        {
                            var e = inter[i2]?.TryCast<Il2CppEditor.AleCore.Data.ClientInteractiveElementTransform>();
                            sb.AppendLine(e == null ? $"  interactive [{i2}] of another kind: {(inter[i2] == null ? "null" : new Il2CppSystem.Object(inter[i2].Pointer).GetIl2CppType().FullName)} id {(inter[i2] == null ? 0 : inter[i2].interactionId)}" : $"  interactive {e.interactionId} cell {e.cellId} inner {e.innerCellRenderOrder} gfx {e.gfxId} at {e.transform.m31:0.##},{e.transform.m32:0.##}");
                        }
                    if (data.boundingBoxes != null)
                        for (int i2 = 0; i2 < data.boundingBoxes.Count && i2 < 12; i2++)
                        {
                            var e = data.boundingBoxes[i2];
                            sb.AppendLine($"  box {e.interactionId} cell {e.cellId} inner {e.innerCellRenderOrder} gfx {e.gfxId}");
                        }
                    if (data.animatedElements != null)
                        for (int i2 = 0; i2 < data.animatedElements.Count; i2++)
                        {
                            var e = data.animatedElements[i2];
                            sb.AppendLine($"  animated gfx {e.gfxId} cell {e.cellId} inner {e.innerCellRenderOrder} at {e.transform.m31:0.##},{e.transform.m32:0.##} scale {e.transform.m11:0.##},{e.transform.m22:0.##}");
                        }
                    Wanted.TryGetValue(sm, out var soff);
                    var (ra, rb) = MapRoots(sr);
                    foreach (var root in new[] { ra, rb })
                    {
                        if (!Alive(root)) continue;
                        foreach (var c2 in ChildrenOf(root))
                        {
                            string nm = NameCached(c2);
                            if (nm != "AnimatedObjectRoot" && nm != "InteractiveRoot") continue;
                            foreach (var o2 in ChildrenOf(c2))
                                sb.AppendLine($"  object {nm[0]} {o2.name} local {o2.localPosition.x:0.##},{o2.localPosition.y:0.##} world-origin {o2.position.x - (sr == smain ? 0 : soff.x):0.##},{o2.position.y - (sr == smain ? 0 : soff.y):0.##}");
                        }
                    }
                    break;
                }
                case "elems":
                    ElementsCommand(a, sb);
                    break;
                case "cursorcost":
                    CursorCostCommand(a, sb);
                    break;
                case "cursortest":
                {
                    // Console "cursortest [n]": how long the game's change of pointer picture takes (hand on, hand off).
                    int cn = a.Length > 1 ? int.Parse(a[1]) : 4;
                    var cline = new StringBuilder();
                    for (int ci = 0; ci < cn; ci++)
                    {
                        long c0 = Clock();
                        Il2CppCore.UILogic.DofusCursor.SetCursor(Il2CppCore.UILogic.CursorLayerEnum.Frustum, Il2CppCore.UILogic.CursorType.Link, Il2CppCore.UILogic.CursorStateEnum.None, null);
                        double on = MsSince(c0); c0 = Clock();
                        Il2CppCore.UILogic.DofusCursor.RemoveCursor(Il2CppCore.UILogic.CursorLayerEnum.Frustum, null);
                        cline.Append($"{on:0.0}/{MsSince(c0):0.0} ");
                    }
                    sb.AppendLine("pointer picture set/removed, ms: " + cline);
                    break;
                }
                case "texs":
                {
                    // Console "texs map [layer]": the picture each submesh of a map's layer draws (name, size, id).
                    long tm = long.Parse(a[1]);
                    string tl = a.Length > 2 ? a[2] : "Layer_0";
                    var tmain = Main();
                    MapRenderer tr = a.Length > 3 && _shadowId == tm ? _shadow : tmain != null && tmain.dfkf == tm && !ByMap.ContainsKey(tm) ? tmain : ByMap.TryGetValue(tm, out var tn) ? tn : _shadowId == tm ? _shadow : null;
                    if (tr == null || tr.dfkh == null) { sb.AppendLine("map not there"); break; }
                    foreach (var trend in tr.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (trend.gameObject.name != tl) continue;
                        var tmats = WholeMaterials(trend);
                        var got = trend.sharedMaterials;
                        var tline = new StringBuilder();
                        int nulls = 0;
                        for (int ti = 0; ti < tmats.Length; ti++)
                        {
                            var tmat = tmats[ti];
                            if (ReferenceEquals(tmat, null)) { tline.Append($"{ti}:- "); continue; }
                            Texture tx = null; try { tx = tmat.mainTexture; } catch { }
                            if (tx == null) { nulls++; tline.Append($"{ti}:NULL "); continue; }
                            tline.Append($"{ti}:{tx.name}/{tx.width}x{tx.height}/{tx.GetInstanceID()}{(ReferenceEquals(got[ti], null) ? "g" : "")} ");
                        }
                        sb.AppendLine($"{tl} of {tm}: {tmats.Length} materials, {nulls} with no picture");
                        sb.AppendLine(tline.ToString());
                    }
                    break;
                }
                case "subs":
                {
                    // Console "subs map": the sortable mesh's submeshes (where each starts in the index buffer, its queue)
                    // and what stands on the map, each with its cell and queue: the order the map is drawn in.
                    long sm = long.Parse(a[1]);
                    var smain = Main();
                    MapRenderer sr = smain != null && smain.dfkf == sm ? smain : ByMap.TryGetValue(sm, out var sn) ? sn : null;
                    if (sr == null || sr.dfkj == null || sr.dfkk == null) { sb.AppendLine("map not drawn"); break; }
                    var smesh = sr.dfkj; var smats = sr.dfkk.sharedMaterials;
                    var sidx = Indices(smesh);
                    long hash = 17; foreach (int ix in sidx) hash = unchecked(hash * 1000003 + ix);
                    sb.AppendLine($"{smesh.subMeshCount} submeshes, {sidx.Length} indices (hash {hash & 0xffffff:x}), {smesh.vertexCount} vertices, {smats.Length} materials");
                    var line = new StringBuilder();
                    for (int s2 = 0; s2 < smesh.subMeshCount; s2++)
                    {
                        var d = smesh.GetSubMesh(s2);
                        line.Append($"{d.indexStart}+{d.indexCount}@{(s2 < smats.Length && smats[s2] != null ? smats[s2].renderQueue : -1)} ");
                    }
                    sb.AppendLine(line.ToString());
                    Wanted.TryGetValue(sm, out var soff);
                    GatherActors(sm, sr, sr == smain ? Vector3.zero : soff);
                    if (sr == smain)
                    {
                        OrderActors.Clear();
                        foreach (var g in new[] { smain.dfkh, smain.dfkn })
                            if (g != null)
                                for (int i2 = 0; i2 < g.transform.childCount; i2++)
                                {
                                    var c2 = g.transform.GetChild(i2);
                                    if (c2.name != "AnimatedObjectRoot" && c2.name != "InteractiveRoot") continue;
                                    for (int k2 = 0; k2 < c2.childCount; k2++) { var o2 = c2.GetChild(k2); OrderActors.Add((o2, SortKey(o2.position.x, o2.position.y))); }
                                }
                    }
                    foreach (var (t2, cell2) in OrderActors.OrderBy(x => x.cell))
                    {
                        var r2 = t2.GetComponentInChildren<Renderer>(true);
                        sb.AppendLine($"  {t2.name} key {cell2} at {t2.position.x - (sr == smain ? 0 : soff.x):0},{t2.position.y - (sr == smain ? 0 : soff.y):0} queue {(r2 != null && r2.sharedMaterial != null ? r2.sharedMaterial.renderQueue : -1)}");
                    }
                    break;
                }
                case "paint":
                {
                    // Console "paint map layer piece": that piece drawn in magenta (to tell which piece a picture shows).
                    long pm = long.Parse(a[1]); int pc = int.Parse(a[3]);
                    var pmain = Main();
                    GameObject proot = pmain != null && pmain.dfkf == pm ? pmain.dfkh : ByMap.TryGetValue(pm, out var pr) && pr != null ? pr.dfkh : null;
                    if (proot == null) { sb.AppendLine("map not drawn"); break; }
                    foreach (var mf in proot.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.gameObject.name != a[2]) continue;
                        var mesh = mf.sharedMesh;
                        if (mesh == null || !mesh.isReadable) continue;
                        int n = mesh.vertexCount;
                        var comp = Components(n, Indices(mesh));
                        var cols = Colors(mesh, n);
                        int painted = 0;
                        for (int v = 0; v < n; v++) if (comp[v] == pc) { cols[v] = new Color(1f, 0f, 1f, 1f); painted++; }
                        mesh.colors = cols;
                        sb.AppendLine($"{painted} vertices of piece {pc} painted in {mf.gameObject.name} of {pm}");
                    }
                    break;
                }
                case "why":
                {
                    // Console "why x y [min size]": every layer is ruled again and tells what it does with the pieces that
                    // cover that point; "why" alone prints what was told (a second or two later) and ends the watch.
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (a.Length > 2)
                    {
                        _whyAt = new Vector2(float.Parse(a[1], inv), float.Parse(a[2], inv));
                        _whyMin = a.Length > 3 ? float.Parse(a[3], inv) : 100f;
                        WhyNotes.Clear(); _whyOn = true; _whyEpoch++; _ringVersion++;
                        sb.AppendLine($"watching {_whyAt.x:0},{_whyAt.y:0}: ask again with no arguments");
                    }
                    else
                    {
                        foreach (var note in WhyNotes.Distinct()) sb.AppendLine(note);
                        sb.AppendLine($"{WhyNotes.Count} notes");
                        _whyOn = false; WhyNotes.Clear();
                    }
                    break;
                }
                case "probechange":
                    _probeScreen = new Vector2(float.Parse(a[1]), float.Parse(a[2]));
                    _probeFrames = new[] { _frame + 1 };     // and a first look now
                    _probeAtRequest = a.Length > 3 && a[3] == "req";
                    sb.AppendLine("probe at the next centre change");
                    break;
                case "sig":
                {
                    // sig <Type> [method...]: the signatures of a client type's methods
                    var t = FindType(a[1]);
                    if (t == null) { sb.AppendLine("no such type"); break; }
                    foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                                                   System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                        if (a.Length == 2 ? !m.IsSpecialName : a.Skip(2).Contains(m.Name))
                            sb.AppendLine($"{m.ReturnType.Name} {m.Name}({string.Join(", ", m.GetParameters().Select(q => q.ParameterType.Name + " " + q.Name))})");
                    break;
                }
                case "objs":
                    ObjectRoots(sb);
                    break;
                case "listeners":
                    foreach (var l in Listeners) sb.AppendLine("  " + l);
                    break;
                case "keep":
                    _keepObjects = a.Length < 2 || a[1] != "0";
                    sb.AppendLine($"keep neighbours' objects at the client's resets: {_keepObjects}");
                    break;
                case "depthcheck":
                    DepthCheck(sb);
                    break;
                case "order":
                    if (a.Length > 1 && a[1] == "check") { _keysCheck = !_keysCheck; sb.AppendLine($"keys checked against the old reading: {_keysCheck}; checked {KeysChecked}, differ {KeysDiffer}"); break; }
                    // "order data 0|1": the neighbours ordered by the maps' own data (1), or by the pieces' boxes as before (0).
                    if (a.Length > 2 && a[1] == "data") { _orderByData = a[2] != "0"; Orders.Clear(); CellTables.Clear(); StaticKeys.Clear(); sb.AppendLine(OrderStats()); break; }
                    if (a.Length > 1) { _orderNeighbours = a[1] != "0"; Orders.Clear(); if (a.Length > 2) _pieceUp = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture); }
                    sb.AppendLine(OrderStats());
                    break;
                case "queues":
                    Queues(a, sb);
                    break;
                case "aliases":
                    AliasList(sb);
                    break;
                case "aliasinfo":
                    AliasInfo(a, sb);
                    break;
                case "hoverprobe":
                    HoverProbe(a, sb);
                    break;
                case "infowatch":
                    InfoWatch(a, sb);
                    break;
                case "frustum":
                {
                    // frustum [side] [OnMouseEnter|OnMouseUpAsButton|...]: the client's border shapes (side, collider,
                    // whether the mod leaves the side to the client); with a side and an event, Unity's call is played
                    // on that shape (the harness pointer does not reach Unity's OnMouse events).
                    foreach (var shape in UnityEngine.Object.FindObjectsOfType<Il2CppCore.Features.Roleplay.World.Frustum.FrustumShape>(true))
                    {
                        int side = (int)shape.dxpw;
                        var col = shape.GetComponent<BoxCollider2D>();
                        sb.AppendLine($"side {side} active {shape.gameObject.activeInHierarchy} open {SideOpen(shape)} shown {SideShown(shape)} collider {(col == null ? "none" : col.bounds.center + " " + col.bounds.size)}");
                        if (a.Length > 2 && int.Parse(a[1]) == side)
                        {
                            var m = shape.GetType().GetMethod(a[2], System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                            if (m == null) sb.AppendLine("no method " + a[2]);
                            else { m.Invoke(shape, null); sb.AppendLine("played " + a[2] + " on side " + side); }
                        }
                    }
                    break;
                }
                case "borderscan":
                {
                    // Console "borderscan [world]": maps flagged indoors that an outdoor map's scroll passage leads to,
                    // one cell on in the same world map (what TakeBorderNeighbour draws).
                    int world = a.Length > 1 ? int.Parse(a[1]) : 1, found = 0, seen = 0;
                    var infos = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot;
                    var coordsRoot = Il2CppCore.DataCenter.DataCenterModule.mapsCoordinatesDataRoot;
                    var hits = new System.Text.StringBuilder();
                    for (int x = -100; x <= 100; x++)
                        for (int y = -100; y <= 100; y++)
                        {
                            var co = coordsRoot?.GetMapsCoordinateByCoords(x, y);
                            if (co?.mapIds == null) continue;
                            foreach (long from in co.mapIds)
                            {
                                var fi = infos.GetMapInformationById(from);
                                if (fi == null || fi.worldMap != world || (Convert.ToInt64(fi.m_flags) & 2097152) == 0 || IsInstanceMap(from)) continue;
                                seen++;
                                foreach (int dir in new[] { 0, 2, 4, 6 })
                                {
                                    long to = NeighbourOf(from, dir, 0);
                                    if (to <= 0) continue;
                                    var ti = infos.GetMapInformationById(to);
                                    if (ti == null || ti.worldMap != world || (Convert.ToInt64(ti.m_flags) & 2097152) != 0) continue;
                                    int dx = dir == 0 ? 1 : dir == 4 ? -1 : 0, dy = dir == 2 ? 1 : dir == 6 ? -1 : 0;
                                    if (ti.posX != x + dx || ti.posY != y + dy || IsInstanceMap(to)) continue;
                                    if (++found <= 40) hits.Append($" {from}->{to}({ti.posX},{ti.posY} sub {ti.subAreaId})");
                                }
                            }
                        }
                    sb.AppendLine($"{found} indoor maps reached by a border from {seen} outdoor maps of world {world}:{hits}");
                    // Indoor maps of that world (not instances) standing next to an outdoor one, passage or not.
                    int near = 0, scrolls = 0;
                    var nh = new System.Text.StringBuilder();
                    for (int x = -100; x <= 100; x++)
                        for (int y = -100; y <= 100; y++)
                        {
                            var co = coordsRoot?.GetMapsCoordinateByCoords(x, y);
                            if (co?.mapIds == null) continue;
                            foreach (long id in co.mapIds)
                            {
                                var ii = infos.GetMapInformationById(id);
                                if (ii == null || ii.worldMap != world) continue;
                                bool outd = (Convert.ToInt64(ii.m_flags) & 2097152) != 0;
                                if (outd) { if (Il2CppCore.DataCenter.DataCenterModule.mapScrollActionsDataRoot?.GetMapScrollActionById(id) != null) scrolls++; continue; }
                                if (IsInstanceMap(id) || co.mapIds.Count > 1) continue;
                                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                                {
                                    var nc = coordsRoot.GetMapsCoordinateByCoords(x + dx, y + dy);
                                    bool any = false;
                                    if (nc?.mapIds != null)
                                        foreach (long o in nc.mapIds)
                                        {
                                            var oi = infos.GetMapInformationById(o);
                                            if (oi != null && oi.worldMap == world && (Convert.ToInt64(oi.m_flags) & 2097152) != 0) any = true;
                                        }
                                    if (!any) continue;
                                    if (++near <= 60) nh.Append($" {id}({x},{y} sub {ii.subAreaId})");
                                    break;
                                }
                            }
                        }
                    sb.AppendLine($"{scrolls} outdoor maps with scroll passages; {near} lone indoor maps next to an outdoor one:{nh}");
                    break;
                }
                case "borders":
                {
                    // borders: per side, the neighbour, whether the mod draws it, and the walkable cells that change map.
                    var m = Main();
                    var data = m == null ? null : (m.dfkd ?? m.dfke)?.mapData;
                    if (data == null) { sb.AppendLine("no map"); break; }
                    try
                    {
                        var mi = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(m.dfkf);
                        sb.AppendLine($"map {m.dfkf} indoor {_indoor} at {mi?.posX},{mi?.posY} world {mi?.worldMap}");
                    }
                    catch { sb.AppendLine($"map {m.dfkf} indoor {_indoor}"); }
                    foreach (var (dir, name) in new[] { (0, "right"), (2, "bottom"), (4, "left"), (6, "top") })
                    {
                        long nid = NeighbourOf(m.dfkf, dir, (dir == 0 ? data.rightNeighbourId : dir == 4 ? data.leftNeighbourId : dir == 6 ? data.topNeighbourId : data.bottomNeighbourId));
                        bool drawn = ByMap.TryGetValue(nid, out var nr) && nr != null && Placed.Contains(nr.Pointer);
                        var cells = new System.Collections.Generic.List<int>();
                        int i = -1;
                        foreach (var cell in data.cellsData)
                        {
                            i++;
                            if (cell == null || !cell.mov) continue;
                            int row = i / 14, col = i % 14, d = (int)cell.mapChangeData;
                            bool edge = dir switch { 0 => col == 13 && (d & 131) != 0, 4 => col == 0 && (d & 56) != 0, 6 => row <= 1 && (d & 224) != 0, _ => row >= 38 && (d & 14) != 0 };
                            if (edge) cells.Add(i);
                        }
                        string where = "";
                        try
                        {
                            var ni = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(nid);
                            if (ni != null) where = $" at {ni.posX},{ni.posY} world {ni.worldMap} border-reached {BorderReached.Contains(nid)}";
                            else
                            {
                                // Not a map the client knows: what stands one cell that way instead.
                                var mi = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(m.dfkf);
                                int ox = dir == 0 ? 1 : dir == 4 ? -1 : 0, oy = dir == 2 ? 1 : dir == 6 ? -1 : 0;
                                var co = Il2CppCore.DataCenter.DataCenterModule.mapsCoordinatesDataRoot?.GetMapsCoordinateByCoords(mi.posX + ox, mi.posY + oy);
                                where = " unknown; there:";
                                if (co?.mapIds != null)
                                    foreach (long o in co.mapIds)
                                    {
                                        var oi = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(o);
                                        where += $" {o}(w{oi?.worldMap} out {IsOutdoor(o)} inst {IsInstanceMap(o)})";
                                    }
                            }
                        }
                        catch { }
                        sb.AppendLine($"{name}: {nid} outdoor {IsOutdoor(nid)} failed {Failed.Contains(nid)} drawn {drawn}{where} cells {string.Join(",", cells)}");
                    }
                    break;
                }
                case "animwatch":
                    AnimWatch(a, sb);
                    break;
                case "elementsprites":
                    SpritesCommand(sb);
                    break;
                case "whitewatch":
                    WhiteWatch(a, sb);
                    break;
                case "behind":
                    // behind [alpha]: how translucent a whole tall piece turns with the character behind it (1: never)
                    if (a.Length > 1) { _behindAlpha = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture); _ringVersion++; }
                    sb.Append(Behind());
                    break;
                case "cursor":
                    sb.AppendLine(CursorState());
                    break;
                case "actorparts":
                {
                    var counts = new Dictionary<string, int>();
                    int n = 0;
                    foreach (var al in Aliased.Values)
                    {
                        if (al.T == null || al.Map == 0) continue;
                        n++;
                        foreach (var c in al.T.GetComponentsInChildren<Component>(true))
                        {
                            var name = c.GetIl2CppType().FullName + (c.TryCast<Behaviour>() is Behaviour b ? (b.enabled ? "" : " (off)") : "");
                            counts[name] = counts.TryGetValue(name, out int k) ? k + 1 : 1;
                        }
                    }
                    sb.AppendLine($"{n} neighbour actors");
                    foreach (var kv in counts.OrderByDescending(x => x.Value)) sb.AppendLine($"  {kv.Value} {kv.Key}");
                    break;
                }
                case "mapanim":
                {
                    // mapanim 0|1: the animators of every drawn neighbour's objects off or on (a probe).
                    bool on = a.Length > 1 && a[1] == "1"; int n = 0; var kinds = new Dictionary<string, int>();
                    foreach (var (mapId, r) in ByMap)
                    {
                        if (!Alive(r) || mapId == _centerId) continue;
                        var (ra, rb) = MapRoots(r);
                        foreach (var root in new[] { ra, rb })
                            if (Alive(root))
                                foreach (var an in root.GetComponentsInChildren<Il2CppAnkama.Animations.Animator2D>(true)) { an.enabled = on; n++; }
                        foreach (var root in new[] { ra, rb })
                            if (Alive(root))
                                foreach (var c in root.GetComponentsInChildren<Behaviour>(true))
                                { var k = c.GetIl2CppType().Name; kinds[k] = kinds.TryGetValue(k, out int x) ? x + 1 : 1; }
                    }
                    sb.AppendLine($"{n} map animators {(on ? "on" : "off")}; behaviours: " + string.Join(" ", kinds.OrderByDescending(x => x.Value).Select(x => $"{x.Key}:{x.Value}")));
                    break;
                }
                case "actoranim":
                {
                    bool on = a.Length > 1 && a[1] == "1"; int n = 0;
                    foreach (var al in Aliased.Values)
                        if (al.T != null && al.Map != 0)
                            foreach (var an in al.T.GetComponentsInChildren<Il2CppAnkama.Animations.Animator2D>(true)) { an.enabled = on; n++; }
                    sb.AppendLine($"{n} animators {(on ? "on" : "off")}");
                    break;
                }
                case "actors":
                    if (a.Length > 1) SetLiveActors(a[1] == "1");
                    if (a.Length > 2) _pauseHidden = a[2] != "0";
                    if (a.Length > 3) _pauseMargin = float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                    sb.AppendLine($"pause margin {_pauseMargin}; " + ActorStats());
                    break;
                case "movestate":
                {
                    var mv = Movement();
                    if (mv == null) { sb.AppendLine("no movement service"); break; }
                    foreach (var pr in typeof(Il2Cpp.eoo).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        var pt = pr.PropertyType;
                        if (!pt.IsPrimitive && !pt.IsEnum) continue;
                        try { sb.AppendLine($"{pr.Name} = {pr.GetValue(mv)}"); } catch { }
                    }
                    sb.AppendLine($"goal {_goal} hopTo {_hopTo} suppress {_suppress} loading {_loadingId} pending {Pending.Count} calls skipped while loading: {SkippedWhileLoading}");
                    sb.AppendLine(PhysicsState(mv.dpkb));
                    sb.AppendLine($"duplicate entities let through {DuplicateEntities}; failed maps {string.Join(",", Failed)}; failures: {string.Join(" | ", FailNotes)}");
                    sb.AppendLine(LoadStats() + $"; hops given up {HopsGivenUp}");
                    break;
                }
                case "ahead":
                    _loadAhead = a[1] == "1";
                    sb.AppendLine("ahead " + _loadAhead);
                    break;
                case "tall":
                    Tall(a, sb);
                    break;
                case "crops":
                    CropList(sb);
                    break;
                case "standin":
                {
                    // Console "standin": the character's stand-in at a map change, and what the character is made of now.
                    if (a.Length > 1) _standOwnTextures = a[1] != "0";
                    if (a.Length > 2) _standWaitsWhole = a[2] != "0";
                    sb.AppendLine($"stand-in {_standIn} (own pictures {_standOwnTextures}, waits for the whole character {_standWaitsWhole}): made {StandIns}, shown {StandInsShown}, " +
                                  $"waited for the new character {StandInsWaited} times (given up {StandInsGivenUp}); last {StandInNote}");
                    var pl = Player();
                    if (!Alive(pl)) { sb.AppendLine("no character"); break; }
                    int depth0 = 0; for (var up = pl; up != null; up = up.parent) depth0++;
                    foreach (var tr in pl.GetComponentsInChildren<Transform>(true))
                    {
                        int depth = 0; for (var up = tr; up != null; up = up.parent) depth++;
                        var go = tr.gameObject;
                        var rend = go.GetComponent<Renderer>();
                        var mf = go.GetComponent<MeshFilter>();
                        string what = tr.Pointer == pl.Pointer ? "(character)" : go.name;
                        var line = new StringBuilder($"  {new string(' ', (depth - depth0) * 2)}{what} active {go.activeInHierarchy} scale {tr.lossyScale.x:0.##},{tr.lossyScale.y:0.##}");
                        if (rend != null)
                        {
                            line.Append($" | {rend.GetIl2CppType().Name} enabled {rend.enabled} off {rend.forceRenderingOff} order {rend.sortingOrder} block {rend.HasPropertyBlock()}");
                            if (mf != null && mf.sharedMesh != null) line.Append($" verts {mf.sharedMesh.vertexCount} ranges {mf.sharedMesh.subMeshCount}");
                            foreach (var m in rend.sharedMaterials)
                            {
                                if (m == null) { line.Append(" [null]"); continue; }
                                line.Append($" [{m.shader.name} q{m.renderQueue}");
                                foreach (int prop in m.GetTexturePropertyNameIDs())
                                {
                                    var tex = m.GetTexture(prop);
                                    if (tex != null) line.Append($" {tex.GetIl2CppType().Name}:{tex.name}:{tex.width}x{tex.height}");
                                }
                                line.Append(']');
                            }
                        }
                        foreach (var c in go.GetComponents<Component>())
                        {
                            string tn = c.GetIl2CppType().Name;
                            if (tn != "Transform" && tn != "MeshFilter" && tn != "MeshRenderer") line.Append(" +" + tn);
                        }
                        sb.AppendLine(line.ToString());
                    }
                    break;
                }
                case "stands":
                    // Console "stands [0|1]": the copies of the actors of the map left, while the server's are awaited.
                    if (a.Length > 1) { _actorStands = a[1] != "0"; if (!_actorStands) ActorStandsClear(); }
                    sb.AppendLine($"actor stand-ins {_actorStands}: taken {ActorStandsMade} actors, shown {ActorStandsShown} times, met by the server's {ActorStandsMet}, timed out {ActorStandsTimedOut}; last {ActorStandsNote}");
                    break;
                case "loadlog":
                    foreach (var line in LoadLog) sb.AppendLine(line);
                    if (a.Length > 1 && a[1] == "clear") LoadLog.Clear();
                    break;
                case "texinfo":
                {
                    // texinfo <name part>: the current map's textures of that name, and how they are held
                    var mm = Main();
                    var seen = new HashSet<IntPtr>();
                    foreach (var g in new[] { mm.dfkh, mm.dfkn })
                    {
                        if (g == null) continue;
                        foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(true))
                        {
                            var ms = mr.sharedMaterials;
                            for (int k = 0; k < ms.Length; k++)
                            {
                                var m = ms[k];
                                if (m == null) continue;
                                foreach (int prop in m.GetTexturePropertyNameIDs())
                                {
                                    var t = m.GetTexture(prop);
                                    if (t == null || !t.name.Contains(a[1]) || !seen.Add(t.Pointer)) continue;
                                    var t2 = t.TryCast<Texture2D>();
                                    sb.AppendLine($"{mr.gameObject.name} slot {k} q {m.renderQueue}: '{t.name}' id {t.GetInstanceID()} {t.width}x{t.height} {t.graphicsFormat} mips {t.mipmapCount}" +
                                                  (t2 != null ? $" readable {t2.isReadable} streaming {t2.streamingMipmaps} loaded mip {t2.loadedMipmapLevel} wanted {t2.requestedMipmapLevel} format {t2.format}" : $" type {t.GetIl2CppType().Name}") +
                                                  $"; block on the renderer {mr.HasPropertyBlock()}; ghost copy {(GhostTextures.TryGetValue(t.Pointer, out var gc) ? (gc != null ? gc.name : "failed") : "none yet")}");
                                }
                            }
                        }
                    }
                    sb.AppendLine($"ghost textures copied so far {GhostTexturesCopied}, materials prepared {GhostMaterialsPrepared}; {LastShadowError}");
                    break;
                }
                case "perf":
                    if (a.Length > 1) _slowMs = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
                    sb.AppendLine(FrameStats());
                    { int g = GameCollections(), m = System.GC.CollectionCount(0); sb.AppendLine($"collections since the last perf: game {g - _gcAtPerf}, mod {m - _modGcAtPerf}"); _gcAtPerf = g; _modGcAtPerf = m; }
                    sb.AppendLine($"meshes shifted since the last perf {BufferShifts - _shiftsAtPerf} ({ShiftedVerts - _vertsAtPerf} vertices), written {BufferWrites - _writesAtPerf}");
                    _shiftsAtPerf = BufferShifts; _vertsAtPerf = ShiftedVerts; _writesAtPerf = BufferWrites;
                    sb.AppendLine($"slow frames (over {_slowMs} ms): {SlowFrames.Count}");
                    foreach (var line in SlowFrames) sb.AppendLine(line);
                    SlowFrames.Clear();
                    sb.AppendLine("actor messages: " + string.Join(" ", ActorMessages));
                    ActorMessages.Clear();
                    break;
                case "textures":
                {
                    long id = long.Parse(a[1]);
                    var mm = Main();
                    var r = mm != null && mm.dfkf == id ? mm : ByMap.TryGetValue(id, out var x) ? x : null;
                    sb.AppendLine(r == null ? "not drawn" : TexturesOf(r.dfkh));
                    break;
                }
                case "meshes":
                    MeshCount(sb);
                    break;
                case "matstats":
                    MatStats(a, sb);
                    break;
                case "motion":
                    MotionStats(sb);
                    break;
                case "variants":
                    Variants(a, sb);
                    break;
                case "batch":
                    BatchEstimate(sb);
                    break;
                case "fps":
                    if (a.Length > 1) Application.targetFrameRate = int.Parse(a[1]);
                    if (a.Length > 2) QualitySettings.vSyncCount = int.Parse(a[2]);
                    sb.AppendLine($"targetFrameRate {Application.targetFrameRate} vSyncCount {QualitySettings.vSyncCount} refresh {Screen.currentResolution.refreshRate}");
                    break;
                case "rends":
                    RendSwitch(a, sb);
                    break;
                case "draws":
                    Draws(sb);
                    break;
                case "volume":
                    Volumes(sb);
                    break;
                case "unloadwatch":
                    PatchUnloadWatch(sb);
                    break;
                case "watchdestroy":
                    if (a.Length > 1) _entityStacks = int.Parse(a[1]);
                    PatchDestroyWatch(sb);
                    break;
                case "trace":
                    if (a.Length > 1) _trace = a[1] == "1";
                    sb.AppendLine("trace " + _trace);
                    break;
                case "shadow":
                    if (a.Length > 1) _keepShadow = a[1] == "1";
                    if (a.Length > 2) _adoptObjects = a[2] == "1";
                    if (a.Length > 3) _shieldRename = a[3] == "1";
                    if (a.Length > 4) _shieldDestroy = a[4] == "1";
                    sb.AppendLine(ShadowStats());
                    break;
                case "cropoff":
                {
                    // "cropoff x y": the crops whose box holds the world point, listed; "cropoff x y k" turns the k-th off/on.
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    float px = float.Parse(a[1], inv), py = float.Parse(a[2], inv);
                    var hit = Crops.Where(c => Alive(c.Rend)).Where(c => { var bd = c.Rend.bounds; return px >= bd.min.x && px <= bd.max.x && py >= bd.min.y && py <= bd.max.y; }).ToList();
                    for (int k = 0; k < hit.Count; k++)
                    {
                        var c = hit[k]; var bd = c.Rend.bounds;
                        if (a.Length > 3 && int.Parse(a[3]) == k) c.Rend.enabled = !c.Rend.enabled;
                        sb.AppendLine($"{k}: x {bd.min.x:0}..{bd.max.x:0} y {bd.min.y:0}..{bd.max.y:0} tall {c.Tall} alpha {c.Alpha:0.00} piece {c.Piece} layer {(c.Layer != null ? c.Layer.name : "-")} map {(c.Layer != null ? c.Layer.transform.root.name : "-")} queue {c.Rend.sharedMaterial?.renderQueue} order {c.Rend.sortingOrder} slayer {c.Rend.sortingLayerID} z {c.Go.transform.position.z:0.##} sub {c.Sub} on {c.Rend.enabled}");
                    }
                    break;
                }
                case "groundfade":
                    // "groundfade [0|1] [band] [solid] [opaque 0|1] [whole share]": ground faded out past its map over the map drawn before it.
                    if (a.Length > 1) _groundFade = a[1] == "1";
                    if (a.Length > 2) _groundFadeBand = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 3) _groundFadeSolid = float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 4) _groundFadeOpaque = a[4] == "1";
                    if (a.Length > 5) WholeMapPiece = float.Parse(a[5], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 1) { _culledSignature = int.MinValue; _cullAgain = true; }
                    sb.AppendLine(OverlayStats());
                    break;
                case "overlays":
                    // "overlays [0|1] [band] [max] [size]": translucent ground pieces faded out before shared edges.
                    if (a.Length > 1) _featherOverlays = a[1] == "1";
                    if (a.Length > 2) _overlayBand = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 3) _overlayFeatherMax = float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 4) _overlayFeatherSize = float.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 1) { _culledSignature = int.MinValue; _cullAgain = true; }
                    sb.AppendLine(OverlayStats());
                    break;
                case "pieces":
                    Pieces(a, sb);
                    break;
                case "rules":
                    SetRules(a, sb);
                    break;
                case "scalewatch":
                    // "scalewatch 0|1": through a crossing the maps beside are ordered again as soon as the new map's scale changes.
                    if (a.Length > 1) _scaleWatch = a[1] == "1";
                    sb.AppendLine(OrderStats());
                    break;
                case "phantommargins":
                    // "phantommargins 0|1": a piece based in the map just left (drawn by its ghost) is hidden as a margin.
                    if (a.Length > 1) { _phantomMargins = a[1] == "1"; _culledSignature = int.MinValue; _cullAgain = true; }
                    sb.AppendLine($"phantom margins hidden {_phantomMargins}");
                    break;
                case "lonemargins":
                    // "lonemargins 0|1": a margin piece whose base map draws nothing there is drawn by its own map (Cull.cs).
                    if (a.Length > 1) { _orphanMargins = a[1] == "1"; _culledSignature = int.MinValue; }
                    sb.AppendLine($"orphan margins drawn {_orphanMargins}: {OrphanMargins} so far, {MarginsKept} margin pieces kept");
                    break;
                case "pano":
                    // With no number it says the mode it is in, as the other switches do.
                    if (a.Length > 1) SetMode(int.Parse(a[1]));
                    sb.AppendLine("mode " + _mode);
                    break;
                case "create":
                {
                    var main = Main() ?? throw new InvalidOperationException("no MapRenderer");
                    var go = new GameObject("OpenWorld Map Renderer");
                    var r = go.AddComponent<MapRenderer>();
                    if (a.Length < 2 || a[1] != "noinject")
                        r.qcu(main.dfjh, main.dfji, main.dfjj, main.dfjk, main.dfjl, main.dfjn, main.dfjo, main.dfjp, main.dfjq,
                              main.dfjr, main.dfjt, main.dfjy, main.dfjs, main.dfjz, main.dfka, main.dfju, main.dfjx, main.dfjv,
                              main.dfjw, main.dfkb, main.dfjm);
                    Extra.Add(r);
                    PatchResets(main, sb);
                    sb.AppendLine($"extra{Extra.Count - 1} created");
                    break;
                }
                case "preload":
                    Extra[int.Parse(a[1])].qdg(long.Parse(a[2]));
                    sb.AppendLine("preload sent");
                    break;
                case "loadmap":
                    ExtraIds.Add(long.Parse(a[2]));
                    _suppress = true; _suppressUntil = _frame + 3;
                    Extra[int.Parse(a[1])].qdh(long.Parse(a[2]));
                    sb.AppendLine("loadmap sent");
                    break;
                case "scan":
                {
                    // Renderers whose bounds touch (x, y): name, path, kind, sorting, material/shader.
                    float x = float.Parse(a[1]), y = float.Parse(a[2]);
                    var pt = new Vector3(x, y, 0);
                    foreach (var rend in UnityEngine.Object.FindObjectsOfType<Renderer>())
                    {
                        var b = rend.bounds;
                        if (!rend.enabled || !rend.gameObject.activeInHierarchy) continue;
                        if (x < b.min.x || x > b.max.x || y < b.min.y || y > b.max.y) continue;
                        string path = rend.gameObject.name;
                        for (var t = rend.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                        var mat = rend.sharedMaterial;
                        sb.AppendLine($"{rend.GetIl2CppType().Name} {path} layer={rend.gameObject.layer} sort={rend.sortingLayerName}:{rend.sortingOrder} " +
                                      $"q={(mat ? mat.renderQueue : -1)} shader={(mat && mat.shader ? mat.shader.name : "-")} c={V(b.center)} size={V(b.size)}");
                    }
                    break;
                }
                case "hide":
                {
                    // Disable the renderers whose hierarchy path contains the text.
                    int n = 0;
                    foreach (var rend in UnityEngine.Object.FindObjectsOfType<Renderer>())
                    {
                        string path = rend.gameObject.name;
                        for (var t = rend.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                        if (path.Contains(a[1])) { rend.enabled = false; n++; }
                    }
                    sb.AppendLine($"hidden {n}");
                    break;
                }
                case "elements":
                {
                    // elements <n|-1> <file>: every decor element of a renderer's map with the world bounds of its
                    // vertices in the merged layer mesh (cumulative sprite vertex counts, in wrapper order).
                    var r = int.Parse(a[1]) < 0 ? Main() : Extra[int.Parse(a[1])];
                    var md = r.dfkd ?? r.dfke ?? r.dfkt;
                    var data = md.mapData;
                    var w = new StringBuilder();
                    w.AppendLine($"#map {r.dfkf} pos {V(r.gameObject.transform.position)} top {data.topNeighbourId} bottom {data.bottomNeighbourId} left {data.leftNeighbourId} right {data.rightNeighbourId}");
                    var root = r.dfkh;
                    foreach (var (layer, list, meshName) in new[] {
                        ("bg", md.backgroundElementTransformWrappers, "MergedBackground"),
                        ("so", md.sortableElementTransformWrappers, "Layer_0"),
                        ("fg", md.foregroundElementTransformWrappers, "MergedForeground") })
                    {
                        var child = root != null ? root.transform.Find(meshName) : null;
                        var mf = child != null ? child.GetComponent<MeshFilter>() : null;
                        var mesh = mf != null ? mf.sharedMesh : null;
                        Vector3[] verts = mesh != null && mesh.isReadable ? Managed(mesh.vertices) : null;
                        int total = 0, count = list == null ? 0 : list.Count;
                        for (int i = 0; i < count; i++)
                        {
                            var et = list[i].ebcy;
                            int n = md.spriteDetails.ContainsKey(et.gfxId) ? md.spriteDetails[et.gfxId].vertices.Count : -1;
                            string bounds = "-";
                            if (verts != null && n > 0 && total + n <= verts.Length)
                            {
                                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                                for (int k = total; k < total + n; k++)
                                {
                                    var wp = child.TransformPoint(verts[k]);
                                    x0 = Math.Min(x0, wp.x); y0 = Math.Min(y0, wp.y); x1 = Math.Max(x1, wp.x); y1 = Math.Max(y1, wp.y);
                                }
                                bounds = $"{x0:0.#} {y0:0.#} {x1:0.#} {y1:0.#}";
                            }
                            var tr = et.transform;
                            string cell = et.TryCast<Il2CppEditor.AleCore.Data.ClientSortableElementTransform>() is { } se ? se.cellId.ToString() : "-";
                            w.AppendLine($"{layer} {i} gfx {et.gfxId} t {tr.m11:0.###} {tr.m12:0.###} {tr.m21:0.###} {tr.m22:0.###} {tr.m31:0.#} {tr.m32:0.#} " +
                                         $"flags {(list[i].ebcz ? 1 : 0)}{(list[i].ebda ? 1 : 0)}{(list[i].ebdb ? 1 : 0)} cell {cell} v {total} {n} b {bounds}");
                            if (n > 0) total += n;
                        }
                        w.AppendLine($"#{layer} elements {count} sumVerts {total} meshVerts {(mesh != null ? mesh.vertexCount : -1)} readable {(mesh != null && mesh.isReadable)}");
                    }
                    File.WriteAllText(a[2], w.ToString());
                    sb.AppendLine("written " + a[2]);
                    break;
                }
                case "move":
                {
                    var r = Extra[int.Parse(a[1])];
                    var p = new Vector3(float.Parse(a[2]), float.Parse(a[3]), 0f);
                    Place(r, p);
                    Describe(r, sb, "moved");
                    break;
                }
                case "look":
                    _lookAt = a.Length > 2 ? new Vector2(float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture)) : (Vector2?)null;
                    sb.AppendLine("look " + (_lookAt.HasValue ? _lookAt.Value.ToString() : "at the player"));
                    break;
                case "zoomto":
                    _zoom = float.Parse(a[1]);
                    sb.AppendLine("zoom " + _zoom);
                    break;
                case "zoom":
                    foreach (var cam in Camera.allCameras.Where(c => c.orthographic))
                        cam.orthographicSize = float.Parse(a[1]);
                    sb.AppendLine("ok");
                    break;
                case "prepcut":
                    // prepcut [0|1|2]: the shadow cut as the current map off, in the client's first load step, or in the frame after it
                    if (a.Length > 1) { _shadowCentreCut = a[1] != "0"; _prepareCutLater = a[1] == "2"; }
                    sb.AppendLine($"shadow cut as the current map {_shadowCentreCut}, in the frame after the first load step {_prepareCutLater}");
                    break;
                case "standpace":
                    // standpace [slowest share of the walk's pace] [most units/s the arrival slide adds] [walks past 0/1] [coast s] [walks its poses 0/1] [walk-on share when late] [longest slide s]
                    if (a.Length > 1) _standSlowest = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 2) _slideRate = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 3) _standOvershoot = a[3] != "0";
                    if (a.Length > 4) _slideCoastMost = float.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 5) _standWalks = a[5] != "0";
                    if (a.Length > 6) _standTail = float.Parse(a[6], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 7) _slideMost = float.Parse(a[7], System.Globalization.CultureInfo.InvariantCulture);
                    sb.AppendLine($"walks on at {_standTail:0.00} of the pace when the character is late ({StandTailFrames} frames so far), slides last {_slideMost:0.0} s at most");
                    sb.AppendLine($"stand-in at least {_standSlowest:0.00} of the walk's pace (now {WalkPace():0} units/s), slide adds at most {_slideRate:0} units/s; stand-in missing {_standMissing:0.00} s, walk restarts {_walkRestart:0.00} s after; walks past the arrival cell {_standOvershoot} (last {_standGoesOn}), slide coasted {SlideCoastFrames} frames (at most {_slideCoastMost:0.00} s); stand-in walks its poses {_standWalks}: {StandInsWalked} walked, {StandPosesShown} poses shown, {PosesKept} kept");
                    break;
                case "fasthop":
                    // fasthop [0|1] [arrival wait in frames]: the client's map change fades skipped on a walk into a drawn neighbour
                    if (a.Length > 1) _fastHop = a[1] != "0";
                    if (a.Length > 2) _arriveWait = int.Parse(a[2]);
                    if (a.Length > 3) _fastFadeIn = a[3] != "0";
                    if (a.Length > 4) { _slideArrival = a[4] != "0"; if (a.Length > 5) _slideSeconds = float.Parse(a[5], System.Globalization.CultureInfo.InvariantCulture); }
                    if (a.Length > 6) _slideCutOnWalk = a[6] == "cut";
                    if (a.Length > 7) _standIn = a[7] != "0";
                    // 0 off, 1 cut in the client's first load step, 2 cut in the frame after it
                    if (a.Length > 8) { _shadowCentreCut = a[8] != "0"; _prepareCutLater = a[8] == "2"; }
                    if (a.Length > 9) _standInEarly = a[9] != "0";
                    if (a.Length > 10) _standGlideSeconds = float.Parse(a[10], System.Globalization.CultureInfo.InvariantCulture);
                    sb.AppendLine($"fast hop {_fastHop}, arrival wait {_arriveWait} frames, fade in skipped {_fastFadeIn}, transitions completed {FastTransitions}, map changes asked {ChangesSeen}; arrival slide {_slideArrival} {_slideSeconds:0.00} s, slides {Slides}, cut by a walk {SlidesCut} (cut on walk {_slideCutOnWalk}), followed the client {SlideFollows}; shadow cut as centre {_shadowCentreCut} ({ShadowCentreCuts}); character stand-in {_standIn} (at the request {_standInEarly}, walks on {_standGlideSeconds} s): {StandIns} made, {StandInsShown} shown, {StandInNote}; calls {SlideCalls}, errors {SlideErrors} ({SlideError}); last jump {SlideLastJump}");
                    break;
                case "particles":
                    ParticleReport(sb);
                    break;
                case "movenearer":
                    // Console "movenearer [0|1]": a map drawn far off that a nearer cell names comes there (maps that loop).
                    if (a.Length > 1) _moveNearer = a[1] == "1";
                    sb.AppendLine($"move nearer {_moveNearer}: {MapsMoved} maps moved");
                    break;
                case "holes":
                    // holes [0]: squares of the world in view with a map not drawn yet (ViewHoles.cs); 0 starts again
                    ViewHolesCommand(a, sb);
                    break;
                case "veil":
                    // veil [0|1] [band] [order] [trace] [screen 0|1] [flip 0|1] [wander]: the veils over the empty squares around the drawn maps (Veil.cs)
                    if (a.Length > 1) _veil = a[1] != "0";
                    if (a.Length > 2) _veilBand = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 3) _veilOrder = int.Parse(a[3]);
                    if (a.Length > 4) _veilTrace = a[4] != "0";
                    if (a.Length > 5) { _veilScreen = a[5] != "0"; ScreenColours.Clear(); }
                    if (a.Length > 6) { _screenFlip = a[6] != "0"; ScreenColours.Clear(); }
                    if (a.Length > 7) _veilWander = float.Parse(a[7], System.Globalization.CultureInfo.InvariantCulture);
                    if (a.Length > 1) { _veilColourFor = 0; _veilSignature = null; _culledSignature = int.MinValue; if (!_veil) ClearVeils(); }
                    sb.AppendLine($"veil {_veil}: {VeilNote}; screen {ScreenNote}");
                    break;
                case "tweens":
                    _tweenFrames = a.Length > 1 ? int.Parse(a[1]) : 600; TweensSeen.Clear();
                    sb.AppendLine($"tweens logged for {_tweenFrames} frames");
                    break;
                case "rects":
                {
                    // rects: every drawn map's own rectangle on screen (pixels from the top left), to tell which map a
                    // patch of the picture belongs to.
                    var camGo = GameObject.Find("MainRenderCamera(Clone)");
                    var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
                    var main = Main();
                    if (cam == null || main == null) { sb.AppendLine("no camera or map"); break; }
                    var list = new List<(long id, Vector3 o)> { (main.dfkf, main.gameObject.transform.position) };
                    foreach (var (mapId, r) in ByMap)
                        if (r != null && Placed.Contains(r.Pointer) && mapId != main.dfkf) list.Add((mapId, Wanted[mapId]));
                    foreach (var (id, o) in list)
                    {
                        var b = OwnRect(o);
                        var p0 = cam.WorldToScreenPoint(new Vector3(b.xMin, b.yMax, 0)); var p1 = cam.WorldToScreenPoint(new Vector3(b.xMax, b.yMin, 0));
                        sb.AppendLine($"{id}{(id == main.dfkf ? " centre" : "")} x {p0.x:0}..{p1.x:0} y {Screen.height - p0.y:0}..{Screen.height - p1.y:0}");
                    }
                    break;
                }
                case "campos":
                    foreach (var cam in Camera.allCameras.Where(c => c.orthographic))
                    {
                        var p = cam.transform.position;
                        cam.transform.position = new Vector3(float.Parse(a[1]), float.Parse(a[2]), p.z);
                    }
                    sb.AppendLine("ok");
                    break;
                case "clear":
                    foreach (var r in Extra)
                    {
                        foreach (var g in new[] { r.dfkh, r.dfkn })
                            if (g != null) UnityEngine.Object.Destroy(g);
                        UnityEngine.Object.Destroy(r.gameObject);
                    }
                    Extra.Clear();
                    sb.AppendLine("cleared");
                    break;
                default:
                    sb.AppendLine("unknown");
                    break;
            }
        }

        /// <summary>For the burst log: each part of the character's sprite this frame (its mesh and vertex count:
        /// the client rewrites the same mesh for every pose).</summary>
        private static string SpriteSign()
        {
            try
            {
                if (!Alive(_player)) return " sprite -";
                var sb = new System.Text.StringBuilder(" sprite");
                foreach (var mr in _player.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (mr == null || !mr.enabled) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    var sm = mf != null ? mf.sharedMesh : null;
                    sb.Append($" {(sm == null ? 0 : (long)sm.Pointer & 0xFFFFF):x}/{(sm == null ? 0 : sm.vertexCount)}");
                }
                return sb.ToString();
            }
            catch (Exception ex) { return " sprite ! " + ex.GetType().Name; }
        }
    }
}
