using System;
using System.Collections.Generic;
using System.IO;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Studio.Data
{
    internal sealed class ClientUiIcons : IDisposable
    {
        private const string Colored = "uiassets_assets_1x.bundle";
        private const string Darkstone = "uidarkstone_assets_all.bundle";
        private const string Masks = "icons_assets_1x.bundle";
        private sealed record IconSource(string Bundle, string Texture, Color? Tint = null);
        private sealed record Bundle(AssetsFileInstance Assets, Dictionary<string, AssetFileInfo> Textures);
        private static readonly Dictionary<string, IconSource> Sources = new(StringComparer.Ordinal)
        {
            ["exclamationMark"] = new(Darkstone, "quest"),
            ["questionMark"] = new(Darkstone, "questObjective"),
            ["quests"] = new(Colored, "encyclopedia"),
            ["lock"] = new(Colored, "key"),
            ["tx_crit"] = new(Colored, "tx_crit"),
            ["shop"] = new(Colored, "shop"),
            ["resources"] = new(Colored, "resources"),
            ["kamasShadowOutline"] = new(Darkstone, "icon_kama_shadow"),
            ["teleport"] = new(Colored, "map"),
            ["spell"] = new(Colored, "spells"),
            ["character"] = new(Colored, "character"),
            ["skull"] = new(Darkstone, "skull", Color.Parse("#EF6868")),
            ["diceShadowOutline"] = new(Masks, "diceShadowOutline", Color.Parse("#F5C451")),
            ["pinClock"] = new(Darkstone, "hourglass"),
            ["chatShadowOutline"] = new(Colored, "emote"),
            ["eyeSlashed"] = new(Masks, "eyeSlashed", Color.Parse("#63B7F3")),
            ["tx_health"] = new(Colored, "tx_health"),
            ["parameters"] = new(Masks, "cogShadowOutline", Color.Parse("#F5C451")),
            ["info"] = new(Masks, "info", Color.Parse("#63B7F3")),
        };
        private readonly Action<string> _report;
        private readonly string _directory;
        private readonly string? _overridePath;
        private readonly Dictionary<string, Bundle?> _bundles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Bitmap?> _decoded = new(StringComparer.Ordinal);
        private AssetsManager? _manager;

        internal ClientUiIcons(Action<string> report, string? path = null)
        {
            _report = report;
            _overridePath = path;
            _directory = Path.GetDirectoryName(path ?? Paths.ClientUiIconsBundle)!;
        }

        internal Bitmap? Of(string name)
        {
            if (_decoded.TryGetValue(name, out var cached)) return cached;
            Bitmap? image = null;
            if (!Sources.TryGetValue(name, out var source))
                _report($"Client UI icon '{name}' has no texture mapping.");
            else
            {
                string path = _overridePath ?? Path.Combine(_directory, source.Bundle);
                var bundle = Open(path);
                if (bundle != null)
                {
                    if (!bundle.Textures.TryGetValue(source.Texture, out var info))
                        _report($"Client UI icon '{name}' ({source.Texture}) is missing from {path}.");
                    else
                    {
                        try
                        {
                            var texture = TextureFile.ReadTextureFile(_manager!.GetBaseField(bundle.Assets, info));
                            byte[] compressed = texture.FillPictureData(bundle.Assets);
                            byte[]? pixels = texture.DecodeTextureRaw(compressed, useBgra: true);
                            if (pixels == null || texture.m_Width <= 0 || texture.m_Height <= 0
                                || pixels.Length != checked(texture.m_Width * texture.m_Height * 4))
                                throw new InvalidDataException("The texture did not decode to BGRA pixels.");
                            if (source.Tint is { } tint)
                            {
                                // These client textures are masks; multiply their color, preserving shading and alpha.
                                for (int i = 0; i < pixels.Length; i += 4)
                                {
                                    pixels[i] = (byte)(pixels[i] * tint.B / 255);
                                    pixels[i + 1] = (byte)(pixels[i + 1] * tint.G / 255);
                                    pixels[i + 2] = (byte)(pixels[i + 2] * tint.R / 255);
                                }
                            }
                            image = MonsterIcons.FromBgra(pixels, texture.m_Width, texture.m_Height);
                        }
                        catch (IOException ex) { Report(name, ex); }
                        catch (InvalidDataException ex) { Report(name, ex); }
                        catch (UnauthorizedAccessException ex) { Report(name, ex); }
                        catch (NotSupportedException ex) { Report(name, ex); }
                    }
                }
            }
            _decoded.Add(name, image);
            return image;
        }

        private Bundle? Open(string path)
        {
            if (_bundles.TryGetValue(path, out var cached)) return cached;
            Bundle? opened = null;
            if (!File.Exists(path))
            {
                _report($"Client UI icons are unavailable: {path} is missing.");
            }
            else
            {
                try
                {
                    _manager ??= new AssetsManager();
                    var bundle = _manager.LoadBundleFile(path, true);
                    var assets = _manager.LoadAssetsFileFromBundle(bundle, 0, false);
                    var textures = new Dictionary<string, AssetFileInfo>(StringComparer.Ordinal);
                    foreach (var info in assets.file.GetAssetsOfType(AssetClassID.Texture2D))
                    {
                        string name = _manager.GetBaseField(assets, info)["m_Name"].AsString;
                        // The bundle also contains larger variants with the same name.
                        textures.TryAdd(name, info);
                    }
                    opened = new Bundle(assets, textures);
                }
                catch (IOException ex) { Failed(path, ex); }
                catch (InvalidDataException ex) { Failed(path, ex); }
                catch (UnauthorizedAccessException ex) { Failed(path, ex); }
                catch (NotSupportedException ex) { Failed(path, ex); }
            }
            _bundles.Add(path, opened);
            return opened;
        }

        private void Report(string name, Exception error)
            => _report($"Client UI icon '{name}' could not be read: {error.Message}");

        private void Failed(string path, Exception error)
            => _report($"Client UI icons could not be read from {path}: {error.Message}");

        public void Dispose()
        {
            foreach (var image in _decoded.Values) image?.Dispose();
            _decoded.Clear();
            _bundles.Clear();
            _manager?.UnloadAll();
        }
    }
}
