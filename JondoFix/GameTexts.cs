using System;
using System.IO;
using HarmonyLib;
using Il2CppCore.Localization;
using Il2CppCore.Localization.Utils;
using MelonLoader;

namespace JondoFix
{
    /// <summary>
    /// A language the client has no text table for. The launcher starts it in English and gives the path of a
    /// table made from the client's own English one with our texts over it; here that table takes the place of
    /// the English one each time the client opens it. Nothing is written in the client's folder.
    /// </summary>
    internal static class GameTexts
    {
        internal const string Variable = "JONDO_GAME_TEXTS";

        /// <summary>The language of the client whose table is replaced.</summary>
        internal const string Base = "en";

        /// <summary>How many texts the client keeps at hand, as in its own call.</summary>
        private const int Kept = 512;

        private static readonly string Table = Environment.GetEnvironmentVariable(Variable) ?? "";

        internal static bool InPlace => Table.Length > 0 && LocalizedStringUtilities.SelectedLocale == Base;

        internal static void Install()
        {
            ModLanguage.OfClient = () => LocalizedStringUtilities.SelectedLocale;
            if (Table.Length == 0) return;
            if (!File.Exists(Table)) { MelonLogger.Warning($"[GameTexts] {Table} is not there: the game stays in English."); return; }
            // The client may have opened its own before the mods were loaded.
            if (LocalizedStringUtilities.isInitialized) LocalizedStringUtilities.ReloadLocalizationTable();
        }

        private static void Replace()
        {
            if (!InPlace || !File.Exists(Table)) return;
            try
            {
                var table = LocalizationTable.ReadFrom(Table);
                var english = LocalizedStringUtilities.s_localizationAccessor;
                LocalizedStringUtilities.s_localizationAccessor = new LocalizationAccessor(table, Kept, Kept);
                english?.CloseTable();
                MelonLogger.Msg($"[GameTexts] Playing in «{ModLanguage.Code}».");
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[GameTexts] {Table} could not be read, the game stays in English: {ex.Message}");
            }
        }

        /// <summary>
        /// The launcher's service answers the client's «language» with the one played, which it has no table for.
        /// </summary>
        [HarmonyPatch(typeof(LocalizedStringUtilities), nameof(LocalizedStringUtilities.SelectedLocale), MethodType.Setter)]
        private static class Chosen
        {
            private static void Prefix(ref string value)
            {
                if (Table.Length > 0 && value == ModLanguage.Code) value = Base;
            }
        }

        [HarmonyPatch(typeof(LocalizedStringUtilities), nameof(LocalizedStringUtilities.ReloadLocalizationTable))]
        private static class Reloaded
        {
            private static void Postfix() => Replace();
        }

        /// <summary>The sales history reads the dates the player types by a list of its five languages.</summary>
        [HarmonyPatch(typeof(Il2CppCore.UILogic.TradeCenter.SalesHistory.SalesHistoryUI), "OnEnable")]
        private static class SalesDates
        {
            private static void Prefix(Il2CppCore.UILogic.TradeCenter.SalesHistory.SalesHistoryUI __instance)
            {
                if (InPlace) __instance.m_allowedDateFormatsByCulture[ModLanguage.Code] = "dd.MM.yyyy";
            }
        }

        /// <summary>Dates and numbers as in the language played.</summary>
        [HarmonyPatch(typeof(LocalizedStringUtilities), nameof(LocalizedStringUtilities.CultureInfo), MethodType.Getter)]
        private static class Culture
        {
            private static Il2CppSystem.Globalization.CultureInfo _own;

            private static void Postfix(ref Il2CppSystem.Globalization.CultureInfo __result)
            {
                if (!InPlace) return;
                try { __result = _own ??= new Il2CppSystem.Globalization.CultureInfo(ModLanguage.Code); }
                catch (Exception ex) { MelonLogger.Warning($"[GameTexts] No culture for {ModLanguage.Code}: {ex.Message}"); _own = __result; }
            }
        }
    }
}
