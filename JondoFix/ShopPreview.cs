#if !JONDO_CLIENT_DECEMBER
using System;
using HarmonyLib;
using Il2CppCore.UILogic.Web.Shop.ShopNew;
using UnityEngine.UIElements;

namespace JondoFix
{
    internal static class ShopPreview
    {
        internal static void Fit(VisualElement image, string url)
        {
            if (image == null || !JondoFixMod.UseLocalRedirect) return;
            // Keep the entire picture in view. DofusDB's square inventory icons have
            // only 128 physical pixels, even on a high-DPI panel.
            var size = new BackgroundSize(BackgroundSizeType.Contain);
            if (url?.StartsWith("https://api.dofusdb.fr/img/items/", StringComparison.Ordinal) == true)
            {
                float side = 128f / Math.Max(1f, image.scaledPixelsPerPoint);
                size = new BackgroundSize(new Length(side), new Length(side));
            }
            var center = new StyleBackgroundPosition(new BackgroundPosition(BackgroundPositionKeyword.Center));
            image.style.backgroundPositionX = center;
            image.style.backgroundPositionY = center;
            image.style.backgroundSize = new StyleBackgroundSize(size);
        }
    }

    [HarmonyPatch(typeof(ShopArticle), "Init")]
    internal static class ShopTilePreview
    {
        private static void Postfix(ShopArticle __instance) =>
            ShopPreview.Fit(__instance.m_binding?.ctr_image, __instance.data?.imageUrl);
    }

    [HarmonyPatch(typeof(MediaCarousel), "OnItemClicked")]
    internal static class ShopDetailPreview
    {
        private static void Postfix(MediaCarousel __instance, Il2CppCore.UILogic.Web.Shop.Data.IMediaShop __0) =>
            ShopPreview.Fit(__instance.m_media, __0?.mediaUrl);
    }
}
#endif
