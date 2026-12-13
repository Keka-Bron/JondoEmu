using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MelonLoader;
using MelonLoader.NativeUtils;
using UnityEngine;
using Il2CppInterop.Runtime;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Who is loading. A map load is three coroutines of MapRenderer: PreloadMetaData, LoadMap and
    /// HandleMapMetadataLoaded. Run by the current map they must do what the client wrote; run by a neighbour they
    /// must leave the game alone:
    ///  - PreloadMetaData pauses the server endpoint under the name "mapRendererLock" (gjm.bkip: every message, in
    ///    and out, is queued) and LoadMap resumes it at its end (gjm.bkiq). A neighbour whose load failed held the
    ///    game's network for ever: walks never ended and map changes were never sent.
    ///  - LoadMap resets the services it was given, and they are the current map's.
    /// The three MoveNext are hooked natively. Each step knows its renderer (the state machine's this), so the
    /// pause, the resume and the resets are skipped exactly while a neighbour's step runs, whatever the timing.
    /// A neighbour dropped while it loads is frozen: its coroutines never run another step.
    ///
    /// A dropped map's objects are not destroyed at once: some are registered in the client's services, whose reset
    /// at the next map change walks every registered object (a destroyed one ends that reset half way). They are
    /// put aside, inactive, and destroyed after the client's next reset has gone by.
    /// </summary>
    public partial class OpenWorldMod
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.U1)]
        private delegate bool StepFn(IntPtr stateMachine, IntPtr method);

        private static NativeHook<StepFn> _loadHook, _preloadHook, _metadataHook;
        private static StepFn _onLoad, _onPreload, _onMetadata;      // kept alive: native code calls them
        private static bool _stepsHooked;
        private static IntPtr _stepExtra;                            // the neighbour whose load step runs now
        private static readonly HashSet<IntPtr> Frozen = new HashSet<IntPtr>();
        public static int FrozenSteps, QuietPauses, QuietResumes, QuietResets, DuplicateInteractives, DeadCleanups;

        internal static void PatchLoads(HarmonyLib.Harmony h)
        {
            try
            {
                IntPtr renderer = Il2CppClassPointerStore<MapRenderer>.NativeClassPtr;
                _loadHook = HookStep(Nested(renderer, "<LoadMap>d__"), _onLoad = OnLoadStep, "load");
                _preloadHook = HookStep(Nested(renderer, "<PreloadMetaData>b__"), _onPreload = OnPreloadStep, "preload");
                _metadataHook = HookStep(Nested(renderer, "<HandleMapMetadataLoaded>d__"), _onMetadata = OnMetadataStep, "metadata");
                _stepsHooked = true;
            }
            catch (Exception ex) { Patched.Add("steps:" + ex.Message); }

            var quiet = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(QuietLock)));
            foreach (var name in new[] { "bkip", "bkiq" })
                try { h.Patch(typeof(Il2Cpp.gjm).GetMethod(name), prefix: quiet); Patched.Add("lock:" + name); }
                catch (Exception ex) { Patched.Add("lock:" + name + ":" + ex.Message); }

            // Other calls LoadMap makes on the services it was given, which are the current map's: it empties the
            // looks of every character (ejt.yty: their sprites lose their material and are not drawn, only what hangs
            // from them, like a quest mark) and the interactive elements' data (eov.baln), sets whether characters
            // show through the decor (DisplayableService.rul) and starts the map's sound playlist (elv.zlx).
            var quietCall = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SkipInExtraStep)));
            foreach (var (type, name) in new (Type, string)[] { (typeof(Il2Cpp.ejt), "yty"), (typeof(Il2Cpp.eov), "baln"), (typeof(Il2Cpp.elv), "zlx"),
                                                                (typeof(Il2CppCore.Rendering.Displayables.DisplayableService), "rul") })
                foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly).Where(m => m.Name == name))
                    try { h.Patch(m, prefix: quietCall); Patched.Add("quiet:" + type.Name + "." + name); }
                    catch (Exception ex) { Patched.Add("quiet:" + type.Name + "." + name + ":" + ex.Message); }

            try
            {
                var fin = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SwallowDuplicateInteractive)));
                h.Patch(typeof(Il2Cpp.vc).GetMethod("Add"), finalizer: fin);
                Patched.Add("duplicate:vc.Add");
            }
            catch (Exception ex) { Patched.Add("duplicate:vc.Add:" + ex.Message); }
            try
            {
                var fin = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SwallowDeadCleanup)));
                var keep = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(KeepNeighbourInteractive)));
                h.Patch(typeof(Il2CppCore.Rendering.Sprites.Interactive.Interactive).GetMethod("pzb"), prefix: keep, finalizer: fin);
                Patched.Add("dead:Interactive.pzb");
            }
            catch (Exception ex) { Patched.Add("dead:Interactive.pzb:" + ex.Message); }
            try
            {
                h.Patch(typeof(Il2CppCore.Rendering.Entity.Animations.EntityAnimator).GetMethod("rru"),
                        prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(KeepAliasLook))));
                Patched.Add("looks:EntityAnimator.rru");
            }
            catch (Exception ex) { Patched.Add("looks:EntityAnimator.rru:" + ex.Message); }
            try
            {
                var keep = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(KeepNeighbourEntity)));
                h.Patch(typeof(Il2CppCore.Rendering.Entity.Entity).GetMethod("qtc"), prefix: keep);
                Patched.Add("keep:Entity.qtc");
            }
            catch (Exception ex) { Patched.Add("keep:Entity.qtc:" + ex.Message); }
            try
            {
                var hold = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(HoldLingeringAlias)));
                foreach (var m in typeof(Il2Cpp.ekf).GetMethods().Where(m => m.Name == "yyx" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(long)))
                { h.Patch(m, prefix: hold); Patched.Add("linger:ekf.yyx"); }
            }
            catch (Exception ex) { Patched.Add("linger:ekf.yyx:" + ex.Message); }
        }

        /// <summary>The nested type (at any depth) whose name holds the text.</summary>
        private static IntPtr Nested(IntPtr klass, string text)
        {
            IntPtr iter = IntPtr.Zero, k;
            while ((k = IL2CPP.il2cpp_class_get_nested_types(klass, ref iter)) != IntPtr.Zero)
            {
                string name = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(k)) ?? "";
                if (name.Contains(text)) return k;
                var deeper = Nested(k, text);
                if (deeper != IntPtr.Zero) return deeper;
            }
            return IntPtr.Zero;
        }

        private static NativeHook<StepFn> HookStep(IntPtr klass, StepFn detour, string what)
        {
            if (klass == IntPtr.Zero) throw new Exception(what + " class not found");
            IntPtr method = IL2CPP.il2cpp_class_get_method_from_name(klass, "MoveNext", 0);
            if (method == IntPtr.Zero) throw new Exception(what + " MoveNext not found");
            IntPtr target = Marshal.ReadIntPtr(method);          // MethodInfo.methodPointer
            var hook = new NativeHook<StepFn>(target, Marshal.GetFunctionPointerForDelegate(detour));
            hook.Attach();
            long rva = 0;
            foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                if (string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase)) rva = target.ToInt64() - m.BaseAddress.ToInt64();
            Patched.Add($"step:{what}:{rva:X}");
            return hook;
        }

        // The state machines are structs: <>4__this is at +24 in LoadMap (the renderer) and in the preload lambda
        // (its closure, whose renderer is at +16), and at +40 in HandleMapMetadataLoaded.
        private static bool OnLoadStep(IntPtr sm, IntPtr method)
        {
            IntPtr renderer = Marshal.ReadIntPtr(sm, 24);
            bool own = renderer != IntPtr.Zero && !ExtraPtrs.Contains(renderer) && !Frozen.Contains(renderer) && !ParkedPtrs.Contains(renderer);
            // A step is never put off here. Answering "more" without running it left the load waiting for good now
            // and then (its first step run, then nothing: the neighbour dropped as failed, a hole in the world).
            // The mod keeps its work apart from the client's by when it starts a load and places a map.
            if (!own) NoteStep(renderer, "load");
            if (own)
            {
                _mainTarget = Marshal.ReadInt64(sm, 32);      // the map the client is loading as its own
                _ownLoadFrame = _frame;
                long tp = Clock();
                ParkBeforeLoad(_mainTarget);
                CurtainArm(_mainTarget);
                PrepareHop(_mainTarget);
                HoldModGc();
                Spend("prepare", tp);
            }
            if (own && _trace) { TraceLayers(true); WatchTick(); TraceMain("load step in, state " + Marshal.ReadInt32(sm, 0)); }
            long t0 = Clock();
            _inOwnStep = own;
            if (own) _inMainStep++;
            bool more;
            try { more = RunStep(_loadHook, sm, method, renderer); }
            finally { _inOwnStep = false; if (own) _inMainStep--; }
            Spend(own ? "mainload" : "extraload", t0);
            if (own) KeepModCamera();
            if (own && _trace) PrintDestroyTally("in the client's load step");
            if (!own) HideUnplaced();
            if (own && _trace) { TraceMain("load step out, state " + Marshal.ReadInt32(sm, 0)); TraceLayers(false); WatchTick(); }
            return more;
        }

        // The last step of each kind a neighbour's load ran, told when a load is dropped for taking too long.
        private static readonly Dictionary<IntPtr, Dictionary<string, (int frame, int count)>> StepsOf = new Dictionary<IntPtr, Dictionary<string, (int, int)>>();
        private static void NoteStep(IntPtr renderer, string kind)
        {
            if (renderer == IntPtr.Zero || !ExtraPtrs.Contains(renderer)) return;
            if (!StepsOf.TryGetValue(renderer, out var d)) StepsOf[renderer] = d = new Dictionary<string, (int, int)>();
            d.TryGetValue(kind, out var was);
            d[kind] = (_frame, was.count + 1);
        }
        internal static string StepsNote(IntPtr renderer) =>
            StepsOf.TryGetValue(renderer, out var d) ? string.Join(", ", d.Select(kv => $"{kv.Key} x{kv.Value.count} last {_frame - kv.Value.frame} frames ago")) : "no step seen";

        internal static bool _holdForMain = true;
        /// <summary>The client has begun loading a new map of its own and the recentre has not come yet: no
        /// neighbour load starts and none is placed, so that work never lands in the client's load frame (a
        /// neighbour placed and culled there took the step from 26 to 52 ms).</summary>
        internal static bool OwnLoadPending() =>
            _holdForMain && _mainTarget != 0 && _mainTarget != _centerId && _frame - _ownLoadFrame < 90;

        private static List<(MeshFilter mf, string what)> _tracedLayers;
        private static void TraceLayers(bool before)
        {
            try
            {
                if (!before)
                {
                    _tracedLayers = null;
                    if (!ByMap.TryGetValue(_mainTarget, out var st) || st == null || st.dfkh == null) return;
                    _tracedLayers = st.dfkh.GetComponentsInChildren<MeshFilter>(true).Where(mf => mf.sharedMesh != null)
                        .Select(mf => (mf, (mf.transform.parent != null ? mf.transform.parent.name + "/" : "") + mf.name + " mesh " + mf.sharedMesh.name)).ToList();
                    return;
                }
                if (_tracedLayers == null) return;
                foreach (var (mf, what) in _tracedLayers)
                    if (mf == null || mf.sharedMesh == null) TraceMain("between steps the copy lost " + what + (mf == null ? " (filter gone)" : " (mesh gone)"));
                _tracedLayers = null;
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Msg("[OpenWorld] layers: " + ex.Message); }
        }

        internal static bool _trace = false;
        internal static void TraceMain(string what)
        {
            try
            {
                var m = Main();
                MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} {what}; target {_mainTarget} dfkf {(m == null ? 0 : m.dfkf)} rendered {(m != null && m.currentMapRendered)} " +
                                            $"roots {(m?.dfkh == null ? "-" : m.dfkh.name + "#" + m.dfkh.GetInstanceID())}/{(m?.dfkn == null ? "-" : m.dfkn.name)} centre {_centerId}" +
                                            (ByMap.TryGetValue(_mainTarget, out var st) && st != null ? $"; copy of target: {RootState(st)}{(st.dfkh != null ? " #" + st.dfkh.GetInstanceID() : "")}" : ""));
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Msg("[OpenWorld] trace: " + ex.Message); }
        }
        private static IntPtr _metaRendererNow;
        private static bool OnMetadataStep(IntPtr sm, IntPtr method)
        {
            long t0 = Clock();
            IntPtr metaRenderer = Marshal.ReadIntPtr(sm, 40);
            NoteStep(metaRenderer, "metadata");
            _metaRendererNow = metaRenderer;
            bool more;
            bool ownMeta = metaRenderer != IntPtr.Zero && !ExtraPtrs.Contains(metaRenderer);
            if (ownMeta) _inMainStep++;
            try { more = RunStep(_metadataHook, sm, method, metaRenderer); } finally { _metaRendererNow = IntPtr.Zero; if (ownMeta) _inMainStep--; }
            Spend("metadata", t0);
            if (metaRenderer != IntPtr.Zero && !ExtraPtrs.Contains(metaRenderer)) KeepModCamera();
            HideUnplaced();
            return more;
        }
        private static bool OnPreloadStep(IntPtr sm, IntPtr method)
        {
            IntPtr closure = Marshal.ReadIntPtr(sm, 24);
            IntPtr owner = closure == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(closure, 16);
            // Never put off either (tried with "true" and with "false": loads hung).
            if (closure != IntPtr.Zero) NoteStep(owner, "preload");
            long t0 = Clock();
            bool more = RunStep(_preloadHook, sm, method, closure == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(closure, 16));
            Spend("preload", t0);
            HideUnplaced();
            return more;
        }

        // A frozen renderer's step is not run, and its coroutine ends.
        private static bool RunStep(NativeHook<StepFn> hook, IntPtr sm, IntPtr method, IntPtr renderer)
        {
            if (renderer != IntPtr.Zero && Frozen.Contains(renderer)) { FrozenSteps++; return false; }
            var outer = _stepExtra;
            _stepExtra = renderer != IntPtr.Zero && ExtraPtrs.Contains(renderer) ? renderer : IntPtr.Zero;
            try { return hook.Trampoline(sm, method); }
            finally { _stepExtra = outer; }
        }

        /// <summary>A neighbour neither pauses nor resumes the game's network.</summary>
        public static bool QuietLock(System.Reflection.MethodBase __originalMethod)
        {
            PatchCalls["QuietLock"] = PatchCalls.TryGetValue("QuietLock", out var pc__) ? pc__ + 1 : 1;
            if (_stepExtra == IntPtr.Zero) return true;
            if (__originalMethod.Name == "bkip") QuietPauses++; else QuietResumes++;
            return false;
        }

        private static readonly Dictionary<string, int> QuietCalls = new Dictionary<string, int>();
        public static bool SkipInExtraStep(System.Reflection.MethodBase __originalMethod)
        {
            PatchCalls["SkipInExtraStep"] = PatchCalls.TryGetValue("SkipInExtraStep", out var pc__) ? pc__ + 1 : 1;
            if (_stepExtra == IntPtr.Zero)
            {
                // The client's own load empties the looks of every character (ejt.yty) and builds each again
                // (enw.baee -> EntityAnimator.rru), the neighbours' aliases too: some 180 looks at each step into
                // the next map. With _aliasLooks the looks are kept, and only the client's own are built again;
                // only on a walk into a drawn neighbour (the aliases kept, KeepAliases.cs), not after a teleport.
                if (!_aliasLooks || _inMainStep == 0 || _keptFor == 0 || __originalMethod.Name != "yty") return true;
                LooksKept++;
                return false;
            }
            string n = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            QuietCalls.TryGetValue(n, out int c);
            QuietCalls[n] = c + 1;
            return false;
        }

        internal static bool _aliasLooks = true;
        public static int LooksKept, AliasLooksKept;

        /// <summary>An alias's look is not built again in the client's own load (see SkipInExtraStep).</summary>
        public static bool KeepAliasLook(Il2CppCore.Rendering.Entity.Animations.EntityAnimator __instance)
        {
            if (!_aliasLooks || _inMainStep == 0 || _keptFor == 0) return true;
            try
            {
                var e = __instance.dgvl;
                if (e != null && e.dgdl <= -AliasBase) { AliasLooksKept++; return false; }
            }
            catch { }
            return true;
        }

        /// <summary>The services' resets: the current map's run, a neighbour's do not.</summary>
        public static bool SkipResetOfExtra(System.Reflection.MethodBase __originalMethod, Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase __instance)
        {
            PatchCalls["SkipResetOfExtra"] = PatchCalls.TryGetValue("SkipResetOfExtra", out var pc__) ? pc__ + 1 : 1;
            bool extra = _stepsHooked ? _stepExtra != IntPtr.Zero : _suppress;
            if (!extra)
            {
                _mainResetFrame = _frame;
                if (_trace) TraceMain("reset " + __originalMethod.DeclaringType.Name + "." + __originalMethod.Name);
                DropKept(_mainTarget);      // the client makes this map's objects itself now
                if (__originalMethod.Name == "yyv" && __instance != null) return KeepAliasesOnClear(__instance);
                return true;
            }
            QuietResets++;
            string n = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            SkippedCalls.TryGetValue(n, out int c);
            SkippedCalls[n] = c + 1;
            SkippedWhileLoading = string.Join(" ", SkippedCalls.Select(kv => kv.Key + ":" + kv.Value));
            return false;
        }

        // An interactive element on the edge of two maps is in both, under one id, and the registry refuses the
        // second with an exception that ends the neighbour's whole load. The second copy is not registered.
        public static Exception SwallowDuplicateInteractive(Exception __exception)
        {
            PatchCalls["SwallowDuplicateInteractive"] = PatchCalls.TryGetValue("SwallowDuplicateInteractive", out var pc__) ? pc__ + 1 : 1;
            if (__exception == null || ByMap.Count == 0) return __exception;
            DuplicateInteractives++;
            return null;
        }

        // The display service's reset asks every registered interactive for its GameObject; one that is gone
        // throws and the registry is never cleared.
        public static Exception SwallowDeadCleanup(Exception __exception)
        {
            if (__exception != null) DeadCleanups++;
            return null;
        }

        // The display service's reset (MapDisplayService.ven) destroys every registered animated element
        // (Entity.qtc) and interactive (Interactive.pzb) and then clears both registries: at each map change the
        // neighbours that stay lost theirs. A neighbour's objects are scenery of the mod: the client's reset leaves
        // them alone, and they go when the mod drops their map. The map the client is loading as its own is not a
        // neighbour any more: its stand-in's objects go, the client makes its own.
        private static long _mainTarget;
        private static bool _keepObjects = true;
        public static int KeptEntities, KeptInteractives;

        private static long KeptNeighbourOf(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase shown)
        {
            try
            {
                if (_dropping || !_keepObjects || _mode == 0 || ByMap.Count == 0 || shown == null) return 0;
                var c = shown.TryCast<Component>();
                if (c == null) return 0;
                string n = c.transform.root.name;
                return n.StartsWith("map_") && long.TryParse(n.Substring(4), out var id)
                       && id != _mainTarget && ByMap.ContainsKey(id) ? id : 0;
            }
            catch { return 0; }
        }

        // What the client's resets left alone, by map. An animated element keeps its id in the client's registry
        // until Entity.qtc runs, so the mod runs the client's own cleanup when the map goes: when it is dropped,
        // and when the client loads it as its own (its own copies would be refused as duplicates and stay hidden).
        private static readonly Dictionary<long, Dictionary<IntPtr, (Il2CppCore.Rendering.Entity.Entity e, int collector)>> KeptEntityOf =
            new Dictionary<long, Dictionary<IntPtr, (Il2CppCore.Rendering.Entity.Entity, int)>>();
        private static readonly Dictionary<long, Dictionary<IntPtr, Il2CppCore.Rendering.Sprites.Interactive.Interactive>> KeptInteractiveOf =
            new Dictionary<long, Dictionary<IntPtr, Il2CppCore.Rendering.Sprites.Interactive.Interactive>>();
        private static bool _dropping;
        public static int DroppedKept;

        public static bool KeepNeighbourEntity(Il2CppCore.Rendering.Entity.Entity __instance, int __0)
        {
            PatchCalls["KeepNeighbourEntity"] = PatchCalls.TryGetValue("KeepNeighbourEntity", out var pc__) ? pc__ + 1 : 1;
            Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase shown = null;
            try { shown = (Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)__instance.dgda ?? __instance.dgdc?.dgqu; } catch { }
            long id = KeptNeighbourOf(shown);              // by its EntitySprite, or its display's MeshRenderer
            if (id == 0) return true;
            if (!KeptEntityOf.TryGetValue(id, out var d)) KeptEntityOf[id] = d = new Dictionary<IntPtr, (Il2CppCore.Rendering.Entity.Entity, int)>();
            d[__instance.Pointer] = (__instance, __0);
            KeptEntities++;
            return false;
        }

        public static bool KeepNeighbourInteractive(Il2CppCore.Rendering.Sprites.Interactive.Interactive __instance)
        {
            PatchCalls["KeepNeighbourInteractive"] = PatchCalls.TryGetValue("KeepNeighbourInteractive", out var pc__) ? pc__ + 1 : 1;
            long id = KeptNeighbourOf(__instance.dgao);    // by its InteractiveSprite
            if (id == 0) return true;
            if (!KeptInteractiveOf.TryGetValue(id, out var d)) KeptInteractiveOf[id] = d = new Dictionary<IntPtr, Il2CppCore.Rendering.Sprites.Interactive.Interactive>();
            d[__instance.Pointer] = __instance;
            KeptInteractives++;
            return false;
        }

        /// <summary>Runs the client's cleanup on what its resets left alone for this map.</summary>
        private static void DropKept(long mapId)
        {
            if (mapId == 0 || (!KeptEntityOf.ContainsKey(mapId) && !KeptInteractiveOf.ContainsKey(mapId))) return;
            bool outer = _dropping;
            _dropping = true;
            try
            {
                if (KeptEntityOf.TryGetValue(mapId, out var es))
                    foreach (var (e, collector) in es.Values)
                        try { e.qtc(collector); DroppedKept++; } catch { }
                if (KeptInteractiveOf.TryGetValue(mapId, out var ins))
                    foreach (var i in ins.Values)
                        try { i.pzb(); DroppedKept++; } catch { }
            }
            finally
            {
                _dropping = outer;
                KeptEntityOf.Remove(mapId); KeptInteractiveOf.Remove(mapId);
            }
        }

        private static void DropAllKept()
        {
            foreach (var id in KeptEntityOf.Keys.Concat(KeptInteractiveOf.Keys).Distinct().ToList()) DropKept(id);
        }

        /// <summary>Where the scene's animated elements and interactives hang: counts by kind, root and state.</summary>
        internal static void ObjectRoots(System.Text.StringBuilder sb)
        {
            var counts = new SortedDictionary<string, int>();
            void Count(string kind, Component c)
            {
                string k = $"{kind} under {c.transform.root.name}{(c.gameObject.activeInHierarchy ? "" : " (inactive)")}";
                counts.TryGetValue(k, out int n); counts[k] = n + 1;
            }
            foreach (var (kind, type) in new[] { ("entity", Il2CppType.Of<Il2CppCore.Rendering.Entity.Sprites.EntitySprite>()),
                                                 ("interactive", Il2CppType.Of<Il2CppCore.Rendering.Sprites.Interactive.InteractiveSprite>()) })
            {
                var found = type == null ? null : UnityEngine.Object.FindObjectsOfType(type, true);
                if (found == null) { sb.AppendLine($"  {kind}: not a scene object type"); continue; }
                foreach (var o in found)
                {
                    var c = o.TryCast<Component>();
                    if (c != null) Count(kind, c);
                }
            }
            foreach (var (k, n) in counts) sb.AppendLine($"  {n} {k}");
            sb.AppendLine($"kept at resets: entities {KeptEntities} interactives {KeptInteractives}, cleaned by the mod {DroppedKept}, held now " +
                          $"{KeptEntityOf.Values.Sum(d => d.Count)}+{KeptInteractiveOf.Values.Sum(d => d.Count)}; keep {_keepObjects}; client loading {_mainTarget}");
        }

        private static GameObject _grave;
        private static readonly List<(GameObject go, int frame)> Buried = new List<(GameObject, int)>();
        private static int _mainResetFrame = -1;

        /// <summary>Puts a dropped map's object aside until the client's next reset has let go of what it holds.</summary>
        private static void Bury(GameObject go)
        {
            if (go == null) return;
            if (_grave == null)
            {
                _grave = new GameObject("OpenWorld Dropped Maps");
                _grave.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_grave);
            }
            go.transform.SetParent(_grave.transform, false);
            Buried.Add((go, _frame));
        }

        // A dropped map's decor meshes, and the materials and textures the client made for it at run time, are
        // not freed with its objects: the client frees a map's own when it leaves it, never a neighbour's, and a
        // shadow's are refused to it. They go when the map's objects go, unless a drawn map uses them.
        private static readonly List<(UnityEngine.Object obj, int frame)> BuriedAssets = new List<(UnityEngine.Object, int)>();
        public static int AssetsFreed, AssetsKept, AssetsShieldedWait;

        private static void Collect(MapRenderer r, Action<UnityEngine.Object> add)
        {
            if (r == null) return;
            foreach (var g in new[] { r.dfkh, r.dfkn })
            {
                if (g == null) continue;
                for (int i = 0; i < g.transform.childCount; i++)
                {
                    var c = g.transform.GetChild(i);
                    if (!IsDecor(c.name)) continue;
                    var mf = c.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null) add(mf.sharedMesh);
                }
            }
            // Every renderer of the map, the decor's own included: the game makes a material for each element it
            // draws (by its picture's id) and frees them with the map it unloads itself. A neighbour is buried by
            // the mod instead, and only its ground's materials were freed: 9,000 more materials stayed for every
            // walk of a minute (the client past 9 GB, and slower and slower).
            var roots = new List<Transform> { r.transform };
            foreach (var g in new[] { r.dfkh, r.dfkn }) if (g != null) roots.Add(g.transform);
            if (OtherRoots.TryGetValue(r.dfkf, out var others)) foreach (var t in others) if (t != null) roots.Add(t);
            // The slots the gate emptied count too: their materials are held aside, on no renderer.
            foreach (var root in roots)
                foreach (var rend in root.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in WholeMaterials(rend))
                    {
                        if (m == null || m.GetInstanceID() >= 0) continue;     // an asset of the game, not made for this map
                        add(m);
                        foreach (int prop in m.GetTexturePropertyNameIDs())
                        {
                            var t = m.GetTexture(prop);
                            if (t != null && t.GetInstanceID() < 0) add(t);
                        }
                    }
        }

        // Reading every renderer of a dropped map for its materials took 3-11 ms in the frame the map was dropped
        // (with the cut that follows, frames of 20-45 ms). The map's objects are put aside at once and read a slice
        // a frame from then on; they are never destroyed before their reading is done (PurgeBuried).
        internal static bool _sliceAssets = true;
        private const double ReadingSliceMs = 1.0;
        private sealed class AssetReading
        {
            public int Frame;
            public List<Transform> Roots;
            public List<Renderer> Rends;
            public int At;
            public readonly HashSet<IntPtr> Seen = new HashSet<IntPtr>();
        }
        private static readonly List<AssetReading> Readings = new List<AssetReading>();
        public static int ReadingsDone;

        private static void BuryAssets(MapRenderer r)
        {
            if (_sliceAssets && r != null)
            {
                try
                {
                    var job = new AssetReading { Frame = _frame, Roots = new List<Transform> { r.transform } };
                    void Add(UnityEngine.Object o) { if (o != null && job.Seen.Add(o.Pointer)) BuriedAssets.Add((o, job.Frame)); }
                    foreach (var g in new[] { r.dfkh, r.dfkn })
                    {
                        if (g == null) continue;
                        job.Roots.Add(g.transform);
                        for (int i = 0; i < g.transform.childCount; i++)
                        {
                            var c = g.transform.GetChild(i);
                            if (!IsDecor(c.name)) continue;
                            var mf = c.GetComponent<MeshFilter>();
                            if (mf != null && mf.sharedMesh != null) Add(mf.sharedMesh);
                        }
                    }
                    if (OtherRoots.TryGetValue(r.dfkf, out var others)) foreach (var t in others) if (t != null) job.Roots.Add(t);
                    Readings.Add(job);
                    return;
                }
                catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] bury assets (queued): " + ex.Message); }
            }
            try
            {
                var seen = new HashSet<IntPtr>();
                Collect(r, o =>
                {
                    if (!seen.Add(o.Pointer)) return;
                    BuriedAssets.Add((o, _frame));
                });
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] bury assets: " + ex.Message); }
        }

        // The purge's look at what the drawn maps still use, spread over frames: every renderer of every drawn map
        // and its materials' textures, read in one go, stopped the game for 70 to 110 ms every half second.
        private const double PurgeSliceMs = 1.5;
        private const int PurgeDestroyBatch = 200;
        private static List<Renderer> _purgeQueue;
        private static int _purgeAt, _purgeStartFrame;
        private static HashSet<IntPtr> _purgeUsed, _purgeMaps;
        private static readonly List<UnityEngine.Object> PurgeDoomed = new List<UnityEngine.Object>();
        private static readonly Dictionary<IntPtr, (int id, IntPtr[] tex)> MatTextures = new Dictionary<IntPtr, (int, IntPtr[])>();
        public static int PurgeLooks;

        private static double MsSince(long t) => (Clock() - t) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        private static void PurgeQueueMap(MapRenderer r)
        {
            if (r == null || !_purgeMaps.Add(r.Pointer)) return;
            foreach (var g in new[] { r.dfkh, r.dfkn })
            {
                if (g == null) continue;
                for (int i = 0; i < g.transform.childCount; i++)
                {
                    var c = g.transform.GetChild(i);
                    if (!IsDecor(c.name)) continue;
                    var mf = c.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null) _purgeUsed.Add(mf.sharedMesh.Pointer);
                }
            }
            var roots = new List<Transform> { r.transform };
            foreach (var g in new[] { r.dfkh, r.dfkn }) if (g != null) roots.Add(g.transform);
            if (OtherRoots.TryGetValue(r.dfkf, out var others)) foreach (var t in others) if (t != null) roots.Add(t);
            foreach (var root in roots) _purgeQueue.AddRange(root.GetComponentsInChildren<Renderer>(true));
        }

        private static void PurgeUseRenderer(Renderer rend)
        {
            foreach (var m in WholeMaterials(rend))
            {
                if (m == null) continue;
                IntPtr key = m.Pointer;
                _purgeUsed.Add(key);
                int id = m.GetInstanceID();
                if (id >= 0) continue;
                if (!MatTextures.TryGetValue(key, out var e) || e.id != id)
                {
                    var tex = new List<IntPtr>();
                    foreach (int prop in m.GetTexturePropertyNameIDs())
                    {
                        var t = m.GetTexture(prop);
                        if (t != null && t.GetInstanceID() < 0) tex.Add(t.Pointer);
                    }
                    MatTextures[key] = e = (id, tex.ToArray());
                }
                foreach (var tp in e.tex) _purgeUsed.Add(tp);
            }
        }

        public static int PurgeRestarts, PurgeMainSaves;
        private static int _purgeDoomedLook = -1;
        private static HashSet<IntPtr> _mainAssets;
        private static int _mainAssetsFrame = -1;
        /// <summary>The meshes, materials and pictures the client's own map draws with in this frame.</summary>
        private static HashSet<IntPtr> MainAssets()
        {
            if (_mainAssetsFrame == _frame && _mainAssets != null) return _mainAssets;
            _mainAssetsFrame = _frame; _mainAssets = new HashSet<IntPtr>();
            var main = Main();
            if (main == null) return _mainAssets;
            foreach (var g in new[] { main.dfkh, main.dfkn })
            {
                if (g == null) continue;
                foreach (var rend in g.GetComponentsInChildren<Renderer>(true))
                {
                    if (rend == null) continue;
                    var mf = rend.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null) _mainAssets.Add(mf.sharedMesh.Pointer);
                    foreach (var m in WholeMaterials(rend))
                    {
                        if (m == null) continue;
                        _mainAssets.Add(m.Pointer);
                        if (m.GetInstanceID() >= 0) continue;
                        foreach (int prop in m.GetTexturePropertyNameIDs())
                        {
                            var t = m.GetTexture(prop);
                            if (t != null) _mainAssets.Add(t.Pointer);
                        }
                    }
                }
            }
            return _mainAssets;
        }

        private static void PurgeAssets()
        {
            long t0 = Clock();
            // What the last look found unused goes a batch at a time.
            if (PurgeDoomed.Count > 0)
            {
                int n = Math.Min(PurgeDestroyBatch, PurgeDoomed.Count);
                var mainNow = MainAssets();
                for (int i = PurgeDoomed.Count - 1; i >= PurgeDoomed.Count - n; i--)
                {
                    var o = PurgeDoomed[i];
                    if (o == null) continue;
                    // Never what the client's map draws with now, whatever the look found: it waits for a later look.
                    if (mainNow.Contains(o.Pointer))
                    {
                        PurgeMainSaves++;
                        BuriedAssets.Add((o, _frame));
                        if (PurgeMainSaves <= 20 || _trace)
                            MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} purge: {o.GetIl2CppType().Name} '{o.name}' is drawn by the client's map {_centerId}: kept (look began t{_purgeDoomedLook}, map reset t{_mainResetFrame}, recentred t{_recentredFrame})");
                        continue;
                    }
                    MatTextures.Remove(o.Pointer);
                    ForgetMaterial(o.Pointer);
                    UnityEngine.Object.Destroy(o);
                    AssetsFreed++;
                }
                PurgeDoomed.RemoveRange(PurgeDoomed.Count - n, n);
                return;
            }
            if (_purgeQueue == null)
            {
                if (_frame % 30 != 0 || BuriedAssets.Count == 0 || !BuriedAssets.Any(b => _frame >= b.frame + 90)) return;
                _purgeQueue = new List<Renderer>(); _purgeUsed = new HashSet<IntPtr>(); _purgeMaps = new HashSet<IntPtr>();
                _purgeAt = 0; _purgeStartFrame = _frame;
                PurgeLooks++;
                PurgeQueueMap(Main());
                return;
            }
            // One drawn map's renderers are listed per frame, then read within the slice.
            if (_purgeAt >= _purgeQueue.Count)
            {
                var next = ByMap.Values.FirstOrDefault(r => r != null && !_purgeMaps.Contains(r.Pointer));
                if (next == null && _shadow != null && !_purgeMaps.Contains(_shadow.Pointer)) next = _shadow;
                if (next == null && Main() != null && !_purgeMaps.Contains(Main().Pointer)) next = Main();     // the client changed map meanwhile
                if (next != null) { PurgeQueueMap(next); return; }
            }
            while (_purgeAt < _purgeQueue.Count)
            {
                var rend = _purgeQueue[_purgeAt++];
                if (rend != null) PurgeUseRenderer(rend);
                if ((_purgeAt & 15) == 0 && MsSince(t0) > PurgeSliceMs) return;
            }
            if (ByMap.Values.Any(r => r != null && !_purgeMaps.Contains(r.Pointer))) return;
            // The client changed map while the look went on: its renderer is the same object, read at the start
            // with the old map's pieces, and the new map's were never looked at. What the new map draws with was
            // found unused and destroyed (the ground of the map just entered black, for good). The look starts again.
            if (_mainResetFrame >= _purgeStartFrame || _recentredFrame >= _purgeStartFrame || _changeSentFrame >= _purgeStartFrame || _handoffId != 0 || OwnLoadPending())
            {
                _purgeQueue = null; _purgeUsed = null; _purgeMaps = null; PurgeRestarts++;
                return;
            }
            _purgeDoomedLook = _purgeStartFrame;
            // Every drawn map read: what was buried before the look began and nothing uses goes.
            for (int i = BuriedAssets.Count - 1; i >= 0; i--)
            {
                var (o, frame) = BuriedAssets[i];
                if (frame + 90 > _purgeStartFrame) continue;
                // A shielded asset (the shadow's or the ghost's, which may share it with the dropped map) waits for
                // a later look: the shield is lifted by the shadow's own code when it goes. Lifting it here, as the
                // dropped map was read, let the client destroy the ghost's ground at the next map change (the map
                // the player left drawn black for a third of a second).
                if (o != null && Shielded.Contains(o.Pointer)) { AssetsShieldedWait++; continue; }
                BuriedAssets.RemoveAt(i);
                if (o == null) continue;
                if (_purgeUsed.Contains(o.Pointer)) { AssetsKept++; continue; }
                PurgeDoomed.Add(o);
            }
            _purgeQueue = null; _purgeUsed = null; _purgeMaps = null;
        }

        /// <summary>
        /// A material of a dropped map is destroyed: what the mod kept about it goes too. The tables of original
        /// pivots, bends and shader switches were never emptied (10,000 entries after six map changes), and the
        /// copy a backdrop drew with stayed alive with nothing to draw.
        /// </summary>
        private static void ForgetMaterial(IntPtr p)
        {
            PivotOriginal.Remove(p); BendOriginal.Remove(p); Unified.Remove(p); KeywordsTaken.Remove(p); StencilTouched.Remove(p); StencilApplied.Remove(p);
            if (FreeMaterial.TryGetValue(p, out var free))
            {
                FreeMaterial.Remove(p);
                if (free != null) { UnityEngine.Object.Destroy(free); FreeCopiesFreed++; }
            }
            MaterialsForgotten++;
        }
        public static int MaterialsForgotten, FreeCopiesFreed;

        /// <summary>Reads the dropped maps' renderers for their run-time materials and textures, within the time given.</summary>
        private static void ReadingTick(double budgetMs)
        {
            long t0 = Clock();
            while (Readings.Count > 0)
            {
                var job = Readings[0];
                if (budgetMs > 0 && job.Frame >= _frame) return;       // not in the frame that dropped the map
                void Add(UnityEngine.Object o) { if (o != null && job.Seen.Add(o.Pointer)) BuriedAssets.Add((o, job.Frame)); }
                if (job.Rends == null)
                {
                    job.Rends = new List<Renderer>();
                    foreach (var root in job.Roots) if (root != null) job.Rends.AddRange(root.GetComponentsInChildren<Renderer>(true));
                    if (budgetMs > 0) return;
                }
                while (job.At < job.Rends.Count)
                {
                    var rend = job.Rends[job.At++];
                    if (rend == null) continue;
                    foreach (var m in WholeMaterials(rend))
                    {
                        if (m == null || m.GetInstanceID() >= 0) continue;     // an asset of the game, not made for this map
                        Add(m);
                        foreach (int prop in m.GetTexturePropertyNameIDs())
                        {
                            var t = m.GetTexture(prop);
                            if (t != null && t.GetInstanceID() < 0) Add(t);
                        }
                    }
                    if (budgetMs > 0 && MsSince(t0) > budgetMs) return;
                }
                Readings.RemoveAt(0);
                ReadingsDone++;
            }
        }

        internal static void PurgeBuried()
        {
            long tr = Clock();
            try { ReadingTick(ReadingSliceMs); } catch (Exception ex) { Readings.Clear(); MelonLoader.MelonLogger.Warning("[OpenWorld] assets reading: " + ex.Message); }
            Spend("purge.read", tr); tr = Clock();
            try { PurgeAssets(); } catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] purge assets: " + ex.Message); }
            Spend("purge.assets", tr);
            if (Buried.Count == 0 || _mainResetFrame < 0 || _frame < _mainResetFrame + 90) return;
            // Nothing buried is destroyed before every dropped map's renderers were read.
            if (Readings.Count > 0 && Readings.Any(j => j.Frame < _mainResetFrame)) try { ReadingTick(0); } catch (Exception ex) { Readings.Clear(); MelonLoader.MelonLogger.Warning("[OpenWorld] assets reading: " + ex.Message); }
            for (int i = Buried.Count - 1; i >= 0; i--)
            {
                if (Buried[i].frame >= _mainResetFrame) continue;
                if (Buried[i].go != null) UnityEngine.Object.Destroy(Buried[i].go);
                Buried.RemoveAt(i);
            }
        }

        internal static string LoadStats() =>
            $"steps hooked {_stepsHooked}; neighbour pauses skipped {QuietPauses} resumes {QuietResumes} resets {QuietResets}; frozen steps {FrozenSteps} " +
            $"(frozen maps {Frozen.Count}); duplicate interactives {DuplicateInteractives}; dead cleanups {DeadCleanups}; buried {Buried.Count}; " +
            $"assets waiting {BuriedAssets.Count} freed {AssetsFreed} kept {AssetsKept} (looks begun again after a map change {PurgeRestarts}, kept for the client's map at the last moment {PurgeMainSaves}; shielded, looked at again {AssetsShieldedWait}), maps read later {ReadingsDone} (waiting {Readings.Count}); " +
            "neighbour calls skipped " + string.Join(" ", QuietCalls.Select(kv => kv.Key + ":" + kv.Value));
    }
}
