using System;
using HarmonyLib;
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
            // The hooked method is the common native relogin entry used by manual character/server changes.
            // Observe it without replacing it: its pending action can clear before the reply.
            if (JondoFixMod.UseLocalRedirect) _returnRequested = true;
        }

        internal static bool NeedsNativeReturn(ReconnectTokenHandler handler, ReconnectToken message)
        {
            if (!JondoFixMod.UseLocalRedirect || _worldMenu == IntPtr.Zero || _returnRequested
                || handler == null || message == null || !message.Accepted()) return false;
            return !handler.IsReconnecting();
        }

        internal static void ReturnAfterToken(ReconnectTokenHandler handler)
        {
            if (!JondoFixMod.UseLocalRedirect || _worldMenu == IntPtr.Zero || _returnRequested) return;
            try
            {
                if (handler.IsReconnecting() || handler.Bus() == null) return;
                int server = handler.ServerId();
                if (server <= 0 || server > short.MaxValue) return;

                // The original token handler has already stored the valid credential. Dispatch
                // the same native action as MainMenu.OnConfirmChangeCharacter; do not make
                // a second token handler or alter the pending service on the server.
                // Set the guard first: a second reply or a reentrant callback cannot loop.
                _returnRequested = true;
                handler.Bus().Send(new ChangeCharacterAction((short)server));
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

    [HarmonyPatch(typeof(ReconnectHandler), ClientNames.Reconnect)]
    internal static class RemodelObserveNativeReturn
    {
        private static void Prefix() => NativeCharacterRemodel.NativeReturnRequested();
    }

    [HarmonyPatch(typeof(ReconnectTokenHandler), ClientNames.ReconnectTokenReceived)]
    internal static class RemodelReturnAfterService
    {
        private static void Prefix(ReconnectTokenHandler __instance, ReconnectToken __0, ref bool __state)
            => __state = NativeCharacterRemodel.NeedsNativeReturn(__instance, __0);

        private static void Postfix(ReconnectTokenHandler __instance, bool __result, bool __state)
        {
            if (__state && __result) NativeCharacterRemodel.ReturnAfterToken(__instance);
        }
    }
}
