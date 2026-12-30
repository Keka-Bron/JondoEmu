#if !JONDO_CLIENT_DECEMBER
using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppAnkama.AddressableUtilities.Runtime;
using Il2CppCore.DataCenter;
using Il2CppCore.DataCenter.Metadata.Item;
using Il2CppCore.Localization;
using Jondo.Ascension;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace JondoFix;

// Private data for Jondo sessions. The server alone can issue or redeem the seed.
internal static class AscensionSeed
{
    private const string Asset = "jondo-seed:";
    private static Sprite picture;
    private static ResourceLocationMap locator;
    private static IntPtr previous;
    private static string language;
    private static int next;
    private static bool failed;

    internal static void Tick()
    {
        if (failed || Time.frameCount < next) return;
        next = Time.frameCount + 30;
        try
        {
            var items = DataCenterModule.itemsDataRoot?.objectsById;
            var loc = LocalizedStringUtilities.s_localizationAccessor;
            if (items == null || loc?.m_integerKeyCache == null || !items.ContainsKey(16147)) return;
            var code = AscensionText.Locale(LocalizedStringUtilities.SelectedLocale ?? JondoLanguage.Current);
            if (items.Pointer == previous && code == language && loc.m_integerKeyCache.TryGetValue(100000000 + AscensionText.NameKey, out _) && loc.m_integerKeyCache.TryGetValue(100000000 + AscensionText.DescriptionKey, out _)) return;
            if (!items.ContainsKey(AscensionText.Gid))
                items.Add(AscensionText.Gid, new ItemData {
                    id = AscensionText.Gid, nameId = AscensionText.NameKey, descriptionId = AscensionText.DescriptionKey,
                    typeId = 12, level = 1, realWeight = 0, iconId = AscensionText.Icon, itemSetId = -1,
                    exchangeable = false, usable = true, criterions = "", criterionsTarget = "", recipeIds = new(),
                    dropMonsterIds = new(), dropTemporisMonsterIds = new(), possibleEffects = new(),
                    evolutiveEffectIds = new(), favoriteSubAreas = new(), favoriteRecyclingSubareas = new(),
                    resourcesBySubarea = new(), craftVisibleCriterion = "", craftConditionalCriterion = "",
                    craftFeasibleCriterion = "", visibilityCriterion = "", importantNoticeId = ""
                });
            var text = AscensionText.For(code);
            var cache = loc.m_integerKeyCache;
            cache.TryAdd(100000000 + AscensionText.NameKey, text.Name);
            cache.TryAdd(100000000 + AscensionText.DescriptionKey, text.Description);
            if (locator == null)
            {
                foreach (var prop in typeof(AddressableIcons).GetProperties(BindingFlags.Static | BindingFlags.Public))
                {
                    if (prop.PropertyType != typeof(AddressableEntryType) ||
                        prop.GetValue(null) is not AddressableEntryType type || type.pathPrefix != "items/{0}") continue;
                    string address = new AddressableEntry(type, AscensionText.Icon).address;
                    locator = new ResourceLocationMap("JondoAscension", 2);
                    foreach (var scale in new[] { "1x", "2x" })
                    {
                        var resource = new ResourceLocationBase(address, Asset + scale, Il2CppType.Of<BundledAssetProvider>().FullName,
                            Il2CppType.Of<Sprite>(), Array.Empty<IResourceLocation>()).Cast<IResourceLocation>();
                        locator.Add(address, resource);
                        locator.Add(scale, resource);
                    }
                    Addressables.AddResourceLocator(locator.Cast<IResourceLocator>(), null, null);
                    break;
                }
            }
            previous = items.Pointer;
            language = code;
        }
        catch (Exception ex)
        {
            failed = true;
            MelonLoader.MelonLogger.Warning("[Ascension] " + ex);
        }
    }

    [HarmonyPatch(typeof(BundledAssetProvider), "Provide")]
    internal static class SeedPicture
    {
        private static bool Prefix(ProvideHandle __0)
        {
            if (__0.Location.InternalId?.StartsWith(Asset, StringComparison.Ordinal) != true) return true;
            if (picture == null)
            {
                using var input = typeof(AscensionSeed).Assembly.GetManifestResourceStream("Jondo.Ascension.png");
                using var bytes = new MemoryStream();
                input.CopyTo(bytes);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Trilinear;
                ImageConversion.LoadImage(texture, bytes.ToArray(), true);
                picture = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f,.5f), 100, 0, SpriteMeshType.FullRect);
                picture.hideFlags = HideFlags.HideAndDontSave;
            }
            __0.Complete<Sprite>(picture, true, null);
            return false;
        }
    }
}
#endif
