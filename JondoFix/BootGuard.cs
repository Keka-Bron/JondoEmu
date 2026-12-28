using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppAnkama.ScreenManagement;
using Il2CppCore.Engine.Compositor;
using MelonLoader;

namespace JondoFix
{
    /// <summary>
    /// The client that stays on a black screen while it starts, with «Task ... completed» lines and
    /// «Error: Exception has been thrown by the target of an invocation».
    ///
    /// The step it stops at starts the services one by one through reflection, so the screen names the
    /// call and not the fault. The usual one is the options: without a saved resolution that fits the
    /// screen (the first start, or another monitor) the client takes it from the display its window is
    /// on, and a window that is on none gives number -1, which its list does not have. Such a window
    /// counts as on the first display, and whatever else fails is written out in full.
    /// </summary>
    internal static class BootGuard
    {
        private static MelonLogger.Instance _log;
        private static bool _placed;

        internal static void Install(MelonLogger.Instance log)
        {
            _log = log;
            var harmony = new HarmonyLib.Harmony("com.jondo.fix.boot");
            Patch(harmony, typeof(DisplayConfiguration).GetMethod(nameof(DisplayConfiguration.TryGetCurrentDisplayIndex)),
                postfix: nameof(OnAnyDisplay));
            // The handler of a failed start has no name of its own: it is the one that takes an exception.
            Patch(harmony, typeof(GameCompositor).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m => m.GetParameters() is { Length: 1 } p && p[0].ParameterType == typeof(Il2CppSystem.Exception)),
                prefix: nameof(Failed));
        }

        private static void Patch(HarmonyLib.Harmony harmony, MethodInfo method, string prefix = null, string postfix = null)
        {
            try
            {
                if (method == null) { _log.Warning($"[Boot] Nothing to hook {prefix ?? postfix} on in this client."); return; }
                harmony.Patch(method, prefix == null ? null : new HarmonyMethod(typeof(BootGuard), prefix),
                    postfix == null ? null : new HarmonyMethod(typeof(BootGuard), postfix));
            }
            catch (Exception ex) { _log.Warning($"[Boot] {prefix ?? postfix}: {ex.Message}"); }
        }

        private static void OnAnyDisplay(DisplayConfiguration __instance, ref int displayIndex, ref bool __result)
        {
            if (__result && displayIndex >= 0) return;
            if (__instance == null || __instance.GetDisplayCount() == 0) return;
            displayIndex = 0;
            __result = true;
            if (_placed) return;
            _placed = true;
            _log.Warning("[Boot] The window is on none of the displays; the first one is used.");
        }

        private static void Failed(Il2CppSystem.Exception __0)
        {
            try
            {
                _log.Error("[Boot] The client could not start. Send this file (MelonLoader/Latest.log) with the report. The cause, innermost last:");
                for (var ex = __0; ex != null; ex = ex.InnerException)
                {
                    _log.Error($"[Boot] {ex.GetIl2CppType()?.FullName}: {ex.Message}");
                    if (!string.IsNullOrEmpty(ex.StackTrace))
                        foreach (var line in ex.StackTrace.Split('\n').Take(12)) _log.Error("[Boot]   " + line.Trim());
                }
            }
            catch (Exception ex) { _log.Error($"[Boot] The cause could not be read: {ex.Message}"); }
        }
    }
}
