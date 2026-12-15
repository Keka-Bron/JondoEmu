using System;
using HarmonyLib;
using Il2Cpp;
using Il2CppCore.Services.UI.MainMenu;
using MelonLoader;

namespace JondoFix
{
    /// <summary>
    /// A locally consumed class/sex service can return the server session to selection.
    /// The native token handler stores that credential but needs a character-change action
    /// to leave the world UI. Reuse the menu action, with one transition per world entry.
    /// </summary>
    internal static class NativeCharacterRemodel
    {
        private static IntPtr _worldMenu;
        private static bool _returnRequested;

        internal static void EnterWorld(BannerMenu menu)
        {
            if (!JondoFixMod.UseLocalRedirect || menu == null) return;
            if (_worldMenu == menu.Pointer) return;
            _worldMenu = menu.Pointer;
            _returnRequested = false;
        }

        internal static void LeaveWorld(BannerMenu menu)
        {
            if (menu != null && menu.Pointer == _worldMenu) _worldMenu = IntPtr.Zero;
        }

        internal static void NativeReturnRequested()
        {
            // vtz is the common native relogin entry used by manual character/server changes.
            // Observe it without replacing it: its pending action can clear before the reply.
            if (JondoFixMod.UseLocalRedirect) _returnRequested = true;
        }

        internal static bool NeedsNativeReturn(ecy handler, kqr message)
        {
            if (!JondoFixMod.UseLocalRedirect || _worldMenu == IntPtr.Zero || _returnRequested
                || handler == null || message == null || !message.fysf) return false;
            var model = handler.dlqe;
            return model != null && model.dlqq == null;
        }

        internal static void ReturnAfterToken(ecy handler)
        {
            if (!JondoFixMod.UseLocalRedirect || _worldMenu == IntPtr.Zero || _returnRequested) return;
            try
            {
                var model = handler.dlqe;
                if (model == null || model.dlqq != null || model.dlqf == null) return;
                var server = model.dlqg?.fjwd;
                if (server == null || server.id <= 0 || server.id > short.MaxValue) return;

                // The original kqr handler has already stored the valid credential. Dispatch
                // the same native action as MainMenu.OnConfirmChangeCharacter; do not make
                // a second token handler or alter the pending service on the server.
                // Set the guard first: a second reply or a reentrant callback cannot loop.
                _returnRequested = true;
                model.dlqf.bdgr(new cww((short)server.id));
                MelonLogger.Msg("[Remodel] Requested native return to character selection.");
            }
            catch (Exception exception)
            {
                // Keep the guard after a partial dispatch. A manual return remains available.
                MelonLogger.Warning("[Remodel] Native return: " + exception.GetType().Name);
            }
        }
    }

    [HarmonyPatch(typeof(BannerMenu), nameof(BannerMenu.OnEnable))]
    internal static class RemodelWorldEntered
    {
        private static void Postfix(BannerMenu __instance) => NativeCharacterRemodel.EnterWorld(__instance);
    }

    [HarmonyPatch(typeof(BannerMenu), nameof(BannerMenu.OnDisable))]
    internal static class RemodelWorldLeft
    {
        private static void Prefix(BannerMenu __instance) => NativeCharacterRemodel.LeaveWorld(__instance);
    }

    [HarmonyPatch(typeof(ecx), nameof(ecx.vtz))]
    internal static class RemodelObserveNativeReturn
    {
        private static void Prefix() => NativeCharacterRemodel.NativeReturnRequested();
    }

    [HarmonyPatch(typeof(ecy), nameof(ecy.vub))]
    internal static class RemodelReturnAfterService
    {
        private static void Prefix(ecy __instance, kqr __0, ref bool __state)
            => __state = NativeCharacterRemodel.NeedsNativeReturn(__instance, __0);

        private static void Postfix(ecy __instance, bool __result, bool __state)
        {
            if (__state && __result) NativeCharacterRemodel.ReturnAfterToken(__instance);
        }
    }
}
