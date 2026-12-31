using System;
using System.Collections.Generic;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.TextCore.Text;

namespace JondoFix
{
    /// <summary>
    /// The letters the client's own faces lack. Lexend, LexendDeca, LexendGiga and Rowdies have no Cyrillic, and the
    /// client's settings put its NotoSans-Medium behind all of them: right for the plain faces, thin in titles and
    /// in what is bold. Behind those goes a bold face of the player's system, of the same kind of drawing; with none
    /// of them installed it stays as it was. No font travels with the emulator.
    /// </summary>
    internal static class GameFonts
    {
        private static readonly (string Family, string Style)[] SemiBold =
            { ("Segoe UI", "Semibold"), ("Noto Sans", "SemiBold"), ("Segoe UI", "Bold"), ("Noto Sans", "Bold"), ("DejaVu Sans", "Bold"), ("Liberation Sans", "Bold"), ("Arial", "Bold") };
        private static readonly (string Family, string Style)[] Bold =
            { ("Segoe UI", "Bold"), ("Noto Sans", "Bold"), ("DejaVu Sans", "Bold"), ("Liberation Sans", "Bold"), ("Arial", "Bold") };

        /// <summary>A letter of the language played that a face has to have to be put behind another.</summary>
        private const char Letter = 'Ж';

        /// <summary>The size the glyphs are drawn at in the atlas; they are scaled from there.</summary>
        private const int Size = 90;

        private static readonly Dictionary<string, FontAsset> Behind = new();
        private static readonly HashSet<int> Seen = new();

        private static void Complete(FontAsset asset)
        {
            if (asset == null || !Seen.Add(asset.GetInstanceID())) return;
            string face = asset.faceInfo.familyName + " " + asset.faceInfo.styleName;
            bool semi = face.Contains("SemiBold", StringComparison.OrdinalIgnoreCase);
            if (!semi && !face.Contains("Bold", StringComparison.OrdinalIgnoreCase) && !face.Contains("Rowdies", StringComparison.OrdinalIgnoreCase)) return;
            var heavy = Of(semi ? nameof(SemiBold) : nameof(Bold), semi ? SemiBold : Bold);
            if (heavy == null) return;

            var behind = asset.fallbackFontAssetTable ?? new Il2CppSystem.Collections.Generic.List<FontAsset>();
            behind.Insert(0, heavy);
            asset.fallbackFontAssetTable = behind;
        }

        private static FontAsset Of(string weight, (string Family, string Style)[] faces)
        {
            if (Behind.TryGetValue(weight, out var known)) return known;
            FontAsset found = null;
            foreach (var (family, style) in faces)
            {
                found = FontAsset.CreateFontAsset(family, style, Size);
                if (found != null && found.HasCharacter(Letter, false, true)) break;
                found = null;
            }
            if (found != null) found.hideFlags = HideFlags.HideAndDontSave;
            MelonLogger.Msg($"[GameFonts] {weight}: {(found == null ? "no face of the system has the letters" : found.faceInfo.familyName + " " + found.faceInfo.styleName)}.");
            return Behind[weight] = found;
        }

        [HarmonyPatch(typeof(TextSettings), nameof(TextSettings.GetCachedFontAsset))]
        private static class Made
        {
            private static void Postfix(FontAsset __result)
            {
                if (!GameTexts.InPlace) return;
                try { Complete(__result); }
                catch (Exception ex) { MelonLogger.Warning($"[GameFonts] {ex.Message}"); }
            }
        }
    }
}
