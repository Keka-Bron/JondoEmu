using System;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppCore.Messages.Actions;
using Il2CppCore.Services.UI.MainMenu;
using Il2CppCore.UILogic.Web.Base;
using Il2CppCore.UILogic.Web.Shop.ShopNew;
using MelonLoader;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// Routes the native shop entry and currency/subscription links to the local catalogue.
    /// Navigation only: purchases still require the native confirmation and server checkout.
    /// </summary>
    internal static class NativeShopNavigation
    {
        internal const int CatalogueCategory = 962;
        internal const int OgrinesCategory = 966;
        internal const int SubscriptionCategory = 964;
        private const MenuEntry ShopMenuEntry = (MenuEntry)ClientNames.ShopEntry;
        private static readonly Il2CppSystem.Func<bool> LocalShopAvailable =
            DelegateSupport.ConvertDelegate<Il2CppSystem.Func<bool>>(new Func<bool>(() => true));
        private static BannerMenu _menu;
        [ThreadStatic] private static bool _redirectingStoreLink;

        internal static bool RedirectOfficialStore(string url)
        {
            if (!JondoFixMod.UseLocalRedirect || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || !string.Equals(uri.Host, "store.ankama.com", StringComparison.OrdinalIgnoreCase))
                return false;

            // Match the exact store host, never suffixes or arbitrary browser links. A local
            // shop link must not fall through to a real-money checkout when the menu is absent.
            if (_redirectingStoreLink) return true;
            _redirectingStoreLink = true;
            try
            {
                if (!OpenShop())
                    MelonLogger.Warning("[NativeShop] Open the in-game shop after entering the world.");
            }
            finally { _redirectingStoreLink = false; }
            return true;
        }

        internal static void RememberMenu(BannerMenu menu)
        {
            if (!JondoFixMod.UseLocalRedirect || menu == null) return;
            _menu = menu;
            try
            {
                // The native callback looks the shop's menu entry up. Its icon lives in a
                // SlotGrid, not in an element called btn_shop. Keep the existing entry,
                // tooltip, icon and user layout while enabling the local implementation.
                var entry = menu.Entry(ShopMenuEntry);
                if (entry == null) return;
                entry.Enable(LocalShopAvailable);
                menu.RefreshEntry(ShopMenuEntry);
                var slot = menu.EntrySlot(ShopMenuEntry);
                if (slot != null)
                {
                    slot.SetEnabled(true);
                    slot.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Warning("[NativeShop] Native menu binding: " + ex.GetType().Name);
            }
        }

        internal static void ForgetMenu(BannerMenu menu)
        {
            if (_menu != null && menu != null && _menu.Pointer == menu.Pointer) _menu = null;
        }

        internal static bool OpenShop(int? category = null)
        {
            if (!JondoFixMod.UseLocalRedirect || _menu == null) return false;
            return OpenShop(_menu.Bus(), category);
        }

        internal static bool OpenShop(MessageBus bus, int? category = null)
        {
            if (!JondoFixMod.UseLocalRedirect || bus == null) return false;
            try
            {
                // The native service enum is BAK=0, Shop=1, Gifts=2. Never rely on its
                // remembered/default tab, which can reopen the unrelated kamas exchange.
                var target = new ShopObjectToOpen(ShopObjectType.Category, category ?? CatalogueCategory);
                bus.Send(new OpenWebServiceAction((WebService)1, target));
                return true;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning("[NativeShop] Catalogue navigation: " + ex.GetType().Name);
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(UnityEngine.Application), nameof(UnityEngine.Application.OpenURL), typeof(string))]
    internal static class ShopOfficialStoreLink
    {
        // Run before the existing browser-link blocker so a recognized local-store link can
        // open the native catalogue while the original external browser call stays suppressed.
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(string __0) => !NativeShopNavigation.RedirectOfficialStore(__0);
    }

    [HarmonyPatch(typeof(BannerMenu), nameof(BannerMenu.OnEnable))]
    internal static class ShopRememberNativeMenu
    {
        private static void Postfix(BannerMenu __instance) => NativeShopNavigation.RememberMenu(__instance);
    }

    [HarmonyPatch(typeof(BannerMenu), ClientNames.MenuBuilt)]
    internal static class ShopRebindNativeMenu
    {
        private static void Postfix(BannerMenu __instance) => NativeShopNavigation.RememberMenu(__instance);
    }

    [HarmonyPatch(typeof(BannerMenu), nameof(BannerMenu.OnDisable))]
    internal static class ShopForgetNativeMenu
    {
        private static void Prefix(BannerMenu __instance) => NativeShopNavigation.ForgetMenu(__instance);
    }

    [HarmonyPatch(typeof(BannerMenu), ClientNames.MenuShopPressed)]
    internal static class ShopNativeMenuEntry
    {
        private static bool Prefix(BannerMenu __instance)
        {
            if (!JondoFixMod.UseLocalRedirect) return true;
            NativeShopNavigation.OpenShop(__instance.Bus());
            return false;
        }
    }

    [HarmonyPatch(typeof(WebBaseUi), nameof(WebBaseUi.OnBuyOgrines))]
    internal static class ShopNativeOgrinesLink
    {
        private static bool Prefix(WebBaseUi __instance)
        {
            if (!JondoFixMod.UseLocalRedirect) return true;
            NativeShopNavigation.OpenShop(__instance.Bus(), NativeShopNavigation.OgrinesCategory);
            return false;
        }
    }

    [HarmonyPatch(typeof(WebBaseUi), nameof(WebBaseUi.OnOpenSubscription))]
    internal static class ShopNativeSubscriptionLink
    {
        private static bool Prefix(WebBaseUi __instance)
        {
            if (!JondoFixMod.UseLocalRedirect) return true;
            NativeShopNavigation.OpenShop(__instance.Bus(), NativeShopNavigation.SubscriptionCategory);
            return false;
        }
    }

    [HarmonyPatch(typeof(ShopArticleConfirmPurchaseUi.__c__DisplayClass1_0), "_SetupUi_b__0")]
    internal static class ShopNativeInsufficientOgrinesLink
    {
        private static bool Prefix(ShopArticleConfirmPurchaseUi.__c__DisplayClass1_0 __instance)
        {
            if (!JondoFixMod.UseLocalRedirect) return true;
            var popup = __instance.__4__this;
            if (popup != null)
            {
                NativeShopNavigation.OpenShop(popup.Bus(), NativeShopNavigation.OgrinesCategory);
                popup.CloseWindow();
            }
            return false;
        }
    }
}
