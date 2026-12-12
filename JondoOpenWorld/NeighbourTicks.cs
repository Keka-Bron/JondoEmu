using System;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// A neighbour's renderer is given the current map's services (qcu), and MapRenderer.Update does nothing but
    /// tick them: eight interface calls with no argument (exm, vb, ejd, ejo, fer, eyv, fbj, fex), after a block for
    /// the arrow keys that a debug flag keeps off. With a dozen maps drawn every shared service ran a dozen times a
    /// frame and left some 2.5 KB in the game's heap each time: 4.5 MB/s, most of the garbage the 120-150 ms
    /// collections are made for. The current map's renderer ticks them once a frame, as without the mod. Its
    /// LateUpdate is the renderer's own (its mesh, its shaders' time) and still runs. Console "nupdate 0|1".
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _skipNeighbourUpdate = true;
        public static long NeighbourUpdatesSkipped, NeighbourUpdatesRun;
        private static int _nuFrame = -1;
        private static bool _nuMainTicks;

        internal static void PatchNeighbourTicks(HarmonyLib.Harmony h)
        {
            try
            {
                var m = typeof(MapRenderer).GetMethod("Update", Type.EmptyTypes);
                h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(SkipNeighbourUpdate))));
                Patched.Add("ticks:MapRenderer.Update");
            }
            catch (Exception ex) { Patched.Add("ticks:" + ex.Message); }
        }

        public static bool SkipNeighbourUpdate(MapRenderer __instance)
        {
            if (!_skipNeighbourUpdate || _mode == 0 || !ExtraPtrs.Contains(__instance.Pointer)) return true;
            // Only while the current map's renderer runs its own Update: someone must still tick the services.
            if (_nuFrame != _frame)
            {
                _nuFrame = _frame;
                var main = Main();
                try { _nuMainTicks = main != null && !ExtraPtrs.Contains(main.Pointer) && main.isActiveAndEnabled; } catch { _nuMainTicks = false; }
            }
            if (!_nuMainTicks) { NeighbourUpdatesRun++; return true; }
            NeighbourUpdatesSkipped++;
            return false;
        }

        internal static string NeighbourTicksNote() =>
            $"neighbour updates skipped {_skipNeighbourUpdate}: {NeighbourUpdatesSkipped} skipped, {NeighbourUpdatesRun} run (current map's renderer not running)";
    }
}
