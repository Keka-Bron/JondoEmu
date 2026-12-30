using System;
using Il2CppCore.DataCenter.Metadata.Item;
using Il2CppCore.Services.UI.MainMenu;
using Il2CppCore.UILogic.Components.Filters;
using MelonLoader;

namespace StuffHelper
{
    /// <summary>
    /// Everything of this mod that goes by a scrambled name, so it is all that has to be found again in another client.
    /// 3.6.10.x: the messages HyperlinkItemEncyclopediaItem and HyperlinkItemBestiaryItem send from OnHyperlinkLeftClick.
    /// </summary>
    internal static class ClientNames
    {
        // The banner is there whenever a character is in the world, and holds the interface's message bus.
        private static BannerMenu _banner;

        public static void Install(HarmonyLib.Harmony harmony)
        {
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(BannerMenu), nameof(BannerMenu.OnEnable)),
                postfix: new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(nameof(BannerShown))));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(BannerMenu), nameof(BannerMenu.OnDisable)),
                postfix: new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(nameof(BannerGone))));
        }

        public static void BannerShown(BannerMenu __instance) => _banner = __instance;
        public static void BannerGone() => _banner = null;

        /// <summary>
        /// Opens the bestiary on the monsters that drop an item. False when none does, so that it never opens empty, or
        /// when the client is not ready.
        /// </summary>
        public static bool OpenBestiary(int gid)
        {
            try
            {
                var bus = _banner?.fktz;
                var item = ItemData.GetItemById(gid);
                if (bus == null || item?.dropMonsterIds == null || item.dropMonsterIds.Count == 0) return false;
                bus.bdgu(new Il2Cpp.bqs(true, new Il2Cpp.frh.BestiaryData { itemId = gid, itemSearch = item.name, forceOpen = true }));
                return true;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[StuffHelper] The bestiary did not open on {gid}: {ex.Message}");
                return false;
            }
        }

        /// <summary>Opens the encyclopedia on an item. False when it has no page there or the client is not ready.</summary>
        public static bool OpenEncyclopedia(int gid)
        {
            try
            {
                var bus = _banner?.fktz;
                var item = ItemData.GetItemById(gid);
                if (bus == null || item == null || item.GetItemType()?.isInEncyclopedia != true) return false;
                var page = new EncyclopediaSpecificParams { forceOpen = true, resourceId = gid, resourceSearch = item.name };
                switch ((int)item.category)
                {
                    case 1: bus.bdgu(new Il2Cpp.bif(page)); break;
                    case 2: bus.bdgu(new Il2Cpp.bie(page)); break;
                    default: bus.bdgu(new Il2Cpp.bic(page)); break;
                }
                return true;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[StuffHelper] The encyclopedia did not open on {gid}: {ex.Message}");
                return false;
            }
        }
    }
}
