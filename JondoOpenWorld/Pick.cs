using System;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// The pointer over a neighbour's actor. The client looks for the actor under the pointer only inside the
    /// current map's grid, so a monster group, an NPC or a player drawn on a neighbour was never the hovered one:
    /// no highlight and no tooltip. The picker's answer goes through one method (zc.Update(zd)), which publishes
    /// the roll-over (the highlight, eoi.baht) and the tooltip request (fnl.bhby) when the hovered actor changes.
    /// The mod finds the neighbour's actor drawn under the pointer (HoverTick) and gives it to that method:
    /// - when the client found nothing, the neighbour's actor under the pointer is the hovered one;
    /// - when the client found a neighbour's actor that is not drawn under the pointer, it is refused: while such
    ///   an actor walks, the client puts it for part of the frame where it would stand on the current map, and the
    ///   pointer there took it for the hovered one (a tooltip that opened and closed each frame, over the real
    ///   actors of the map).
    /// The tooltip, the highlight and the information shown are the client's own (ActorInfo.cs keeps their data).
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _pickNeighbours = true;
        private static bool _pickPatched;
        private static AliasActor _hoverAlias;
        private static Il2Cpp.zc _picker;
        private static int _pickFrame = -1000;
        private static IntPtr _pickGiven;                       // the display last given to the client as the hovered one
        private static IntPtr _judged;                          // the display the client last picked by itself, and what was decided
        private static int _judgedUntil;
        private static bool _judgedRefused;
        private static Vector3 _hoverWorld;                     // where the pointer was at the last look (HoverTick)
        private static bool _hoverWorldKnown;
        public static int PicksGiven, GhostPicksRefused, PicksPushed, PickCalls;
        public static string LastRefused = "-";
        private static readonly System.Collections.Generic.HashSet<IntPtr> Pickers = new System.Collections.Generic.HashSet<IntPtr>();

        internal static void PatchPick()
        {
            if (_pickPatched || _harmony == null) return;
            _pickPatched = true;
            try
            {
                MethodInfo update = null;
                foreach (var m in typeof(Il2Cpp.zc).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    var ps = m.GetParameters();
                    if (m.Name == "Update" && ps.Length == 1 && ps[0].ParameterType == typeof(Il2Cpp.zd)) update = m;
                }
                if (update == null) { Patched.Add("pick: zc.Update(zd) not found"); return; }
                _harmony.Patch(update, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(PickNeighbourActor))));
                Patched.Add("pick:Update");
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] patch of the picker: " + ex.Message); }
        }

        /// <summary>The display of a neighbour's actor (asked for again now and then until its sprite is built).</summary>
        private static Il2Cpp.zd DisplayOf(AliasActor a)
        {
            if (a == null) return null;
            if (a.Disp != null) return Alive(a.T) ? a.Disp : null;
            if (_frame - a.DispAsked < 20 || !Alive(a.T)) return null;
            a.DispAsked = _frame;
            try
            {
                var sprite = a.T.GetComponentInChildren<Il2CppCore.Rendering.Entity.Sprites.EntitySprite>(true);
                var disp = sprite?.dghn?.dgdc;
                if (disp == null) return null;
                a.DispPtr = disp.Pointer;
                a.Disp = new Il2Cpp.zd(disp.Pointer);
            }
            catch { a.Disp = null; a.DispPtr = IntPtr.Zero; }
            return a.Disp;
        }

        /// <summary>The neighbour's actor a display belongs to, or null (a display of the current map's).</summary>
        private static AliasActor AliasOfDisplay(IntPtr display)
        {
            foreach (var a in Aliased.Values)
                if (a.Map != 0 && a.DispPtr == display)
                {
                    if (Alive(a.T)) return a;
                    a.Disp = null; a.DispPtr = IntPtr.Zero;     // its actor is gone: the display may serve another one now
                }
            return null;
        }

        public static void PickNeighbourActor(Il2Cpp.zc __instance, ref Il2Cpp.zd __0)
        {
            _picker = __instance;
            _pickFrame = _frame;
            PickCalls++;
            if (Pickers.Count < 16) Pickers.Add(__instance.Pointer);
            if (!_pickNeighbours || _mode == 0) { _pickGiven = IntPtr.Zero; return; }
            try
            {
                var mine = _hoverAlias != null ? DisplayOf(_hoverAlias) : null;
                if (ReferenceEquals(__0, null))
                {
                    if (mine != null) { __0 = mine; if (_pickGiven != _hoverAlias.DispPtr) PicksGiven++; }
                }
                else if (mine == null || __0.Pointer != _hoverAlias.DispPtr)
                {
                    // The picker answers some sixteen times a frame: what was decided for this display holds for a few frames.
                    IntPtr p = __0.Pointer;
                    if (p != _judged || _frame >= _judgedUntil)
                    {
                        // Every alias's display is known before it can be refused: one not looked at yet is asked for.
                        foreach (var a in Aliased.Values) if (a.Map != 0 && a.DispPtr == IntPtr.Zero && a.Placed) DisplayOf(a);
                        var picked = AliasOfDisplay(p);
                        _judged = p; _judgedUntil = _frame + 6;
                        _judgedRefused = picked != null && !DrawnUnderPointer(picked);
                        if (_judgedRefused && GhostPicksRefused++ % 50 == 0)
                            LastRefused = $"t{_frame} an actor of {picked.Map} left at {picked.At.x:F0},{picked.At.y:F0} offset {picked.Off.x:F0},{picked.Off.y:F0}, pointer {_hoverWorld.x:F0},{_hoverWorld.y:F0}";
                    }
                    if (_judgedRefused) __0 = mine;
                }
                _pickGiven = ReferenceEquals(__0, null) ? IntPtr.Zero : __0.Pointer;
            }
            catch (Exception ex) { if (_frame % 300 == 0) MelonLogger.Warning("[OpenWorld] pick: " + ex.Message); }
        }

        /// <summary>Whether the pointer (as last looked at) is over the actor's sprite, with a few pixels to spare.</summary>
        private static bool DrawnUnderPointer(AliasActor a)
        {
            if (!_hoverWorldKnown) return true;
            var w = _hoverWorld;
            if (Math.Abs(w.x - a.At.x) > 260f || w.y < a.At.y - 160f || w.y > a.At.y + 460f) return false;
            bool any = false;
            var b = new Bounds();
            foreach (var r in a.T.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r.forceRenderingOff) continue;
                if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
            }
            const float spare = 24f;
            return any && w.x >= b.min.x - spare && w.x <= b.max.x + spare && w.y >= b.min.y - spare && w.y <= b.max.y + spare;
        }

        /// <summary>From the pointer's tick: where the pointer is, and the neighbour's actor under it.</summary>
        private static void SetHoverAlias(AliasActor a, Vector3 world, bool known)
        {
            _hoverWorld = world; _hoverWorldKnown = known;
            _judgedUntil = 0;       // the pointer or the view moved: the client's own pick is judged again
            SetHoverAlias(a);
        }

        /// <summary>From the pointer's tick: the neighbour's actor under it changed.</summary>
        private static void SetHoverAlias(AliasActor a)
        {
            if (!_pickNeighbours || _mode == 0) a = null;
            _hoverAlias = a;
            // The client's picker does not run every frame: the change is given to it when it has not asked.
            if (_picker == null || _frame - _pickFrame < 4) return;
            var want = a != null ? DisplayOf(a) : null;
            IntPtr wantPtr = want != null ? a.DispPtr : IntPtr.Zero;
            if (wantPtr == _pickGiven) return;
            try { PicksPushed++; _picker.Update(want); }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] pick given: " + ex.Message); }
        }

        internal static string PickStats()
            => $"pointer over neighbours' actors {(_pickNeighbours ? "on" : "off")}: the client's picker ({Pickers.Count} of them) answered {PickCalls} times in {_frame} frames; given to the client {PicksGiven}, pushed {PicksPushed}, " +
               $"its picks of an actor not drawn under the pointer refused {GhostPicksRefused} times (last: {LastRefused}); under the pointer now {(_hoverAlias != null ? "an actor of " + _hoverAlias.Map : "none")}";
    }
}
