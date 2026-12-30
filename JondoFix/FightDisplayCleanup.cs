#if !JONDO_CLIENT_DECEMBER
using System;
using HarmonyLib;
using MelonLoader;

namespace JondoFix
{
    // 3.6.10.11: when a linked display is already destroyed, Animator2D tries
    // to toggle its GameObject during disposal. Unwinding the entire fight
    // service here aborts MapRenderer before it requests the new map.
    internal static class FightDisplayCleanup
    {
        [ThreadStatic] private static int depth;

        internal static void Install()
        {
            try
            {
                var service = AccessTools.TypeByName("Il2CppCore.Services.Fight.FightEntitiesService.FightEntitiesService");
                var display = AccessTools.TypeByName("Il2CppCore.Rendering.Entity.Display.EntityDisplay");
                if (service == null || display == null) return;
                var clear = AccessTools.DeclaredMethod(service, "yyv", Type.EmptyTypes);
                var detach = AccessTools.DeclaredMethod(display, "rjl", Type.EmptyTypes);
                if (clear?.ReturnType != typeof(void) || detach?.ReturnType != typeof(void)) return;

                var harmony = new HarmonyLib.Harmony("com.jondo.fix.fightdisplay");
                harmony.Patch(clear, prefix: new HarmonyMethod(typeof(FightDisplayCleanup), nameof(Enter)),
                    finalizer: new HarmonyMethod(typeof(FightDisplayCleanup), nameof(Leave)));
                harmony.Patch(detach, finalizer: new HarmonyMethod(typeof(FightDisplayCleanup), nameof(Detached)));
                MelonLogger.Msg("[JondoFix] Fight display cleanup enabled.");
            }
            catch (Exception ex) { MelonLogger.Warning("[JondoFix] Fight display cleanup unavailable: " + ex.Message); }
        }

        private static void Enter() => depth++;
        private static void Leave() => depth--;

        private static Exception Detached(Exception __exception)
        {
            if (depth <= 0 || __exception == null) return __exception;
            var trace = __exception.ToString();
            if (!trace.Contains("NullReferenceException") ||
                !trace.Contains("GameObject.SetActive") || !trace.Contains("Animator2D.bnrv"))
                return __exception;

            MelonLogger.Warning("[JondoFix] Skipped a destroyed linked display during fight cleanup.");
            return null;
        }
    }
}
#endif
