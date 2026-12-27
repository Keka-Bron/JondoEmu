using System;
using System.IO;
using System.Security.Cryptography;
using Il2CppInterop.Runtime;
using Il2CppAnkama.Animations;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using MelonLoader;

namespace JondoFix
{
    // Private, opt-in content. Use a separate locator, so ordinary characters and
    // existing client catalogues retain their original definitions and priority.
    internal static class OsatopiaModels
    {
        private static readonly string Folder = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_BONES");
        private static readonly (int Id, string Sha256)[] Known = {
            (6906,"9cb76439cb06857588d5053935d93de377fc6c0713d0aa2b63fa381ab19ad591"),
            (7611,"b25d03903f49f319fdeaa0451708966240209a031258cdbf4b7d275c38364872"),
            (7625,"23ac012a98b9b9fc708a94ed25f77d424fecbac6b2cdfd239487f82ef9a0f218"),
            (7636,"b60abef72f742f6eef69fb04f70db54c2f792048ce98fb50950b6bfa41bd8d66")
        };
        private static bool done;
        private static int attempts;
        private static ResourceLocationMap locator;
        internal static void Register()
        {
            if (done || string.IsNullOrWhiteSpace(Folder) || ++attempts > 180) return;
            try
            {
                var api = Addressables.Instance;
                var type = Il2CppType.Of<AnimatedObjectDefinition>();
                if (!api.GetResourceLocations("bone_1170", type, out var references) ||
                    references == null || references.Cast<Il2CppSystem.Collections.ICollection>().Count == 0) {
                    if (attempts == 10 || attempts == 180)
                        MelonLogger.Warning("[Osatopia] Waiting for bone locations.");
                    return;
                }
                var existing = references[0];
                var deps = existing.Dependencies;
                if (deps == null || deps.Cast<Il2CppSystem.Collections.ICollection>().Count == 0) return;
                var bundle = deps[0];
                done = true;
                MelonLogger.Msg($"[Osatopia] Reference: {existing.InternalId} {existing.ProviderId}, dependencies {deps.Cast<Il2CppSystem.Collections.ICollection>().Count}, {bundle.ProviderId}");
                var map = new ResourceLocationMap("OsatopiaLocal", Known.Length);
                int added = 0;
                foreach (var (id, hash) in Known)
                {
                    var key = "bone_" + id;
                    if (api.GetResourceLocations(key, type, out var current) && current != null && current.Cast<Il2CppSystem.Collections.ICollection>().Count != 0) continue;
                    var name = "bones_assets_" + key + ".bundle";
                    var path = Path.Combine(Folder, name);
                    if (!File.Exists(path)) continue;
                    var length = new FileInfo(path).Length;
                    if (length > 2_000_000 || !Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    {
                        MelonLogger.Warning("[Osatopia] Ignoring unrecognized bundle " + name);
                        continue;
                    }
                    var src = new ResourceLocationBase(name, Path.GetFullPath(path).Replace('\\','/'),
                        bundle.ProviderId, bundle.ResourceType, Array.Empty<IResourceLocation>());
                    src.Data = new AssetBundleRequestOptions { BundleName = "osatopia_" + id, BundleSize = length };
                    var location = new ResourceLocationBase(key, id + ".asset", existing.ProviderId,
                        type, new IResourceLocation[] { src.Cast<IResourceLocation>() });
                    map.Add(key, location.Cast<IResourceLocation>());
                    added++;
                }
                if (added == 0) return;
                Addressables.AddResourceLocator(map.Cast<IResourceLocator>(), null, null);
                locator = map;
                MelonLogger.Msg($"[Osatopia] Registered {added} local model(s).");
            }
            catch (Exception ex)
            {
                if (attempts == 1 || attempts == 10 || done) MelonLogger.Warning("[Osatopia] Model locator: " + ex);
            }
        }
    }
}
