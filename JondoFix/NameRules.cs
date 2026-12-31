using System;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Il2CppCore.DataCenter;
using Il2CppSystem.Text.RegularExpressions;
using Jondo.Unity.Core;
using MelonLoader;
using UnityEngine;

namespace JondoFix;

/// <summary>
/// The client's own rules for names, which grey the button of whatever they do not take, with the Cyrillic letters that
/// the server takes (CharacterNames, AllianceHandler, BreedingHandler): a name in Latin letters or one in Cyrillic.
/// </summary>
/// <remarks>
/// The client has such rules, 3, 7 and 10, and gives them to the servers of some communities only; and none for mounts.
/// Every community gets the same here, and the letters that Ukrainian and Belarusian have besides the Russian ones.
///
/// Before those rules, every text field (names, chat, searches) drops the letters that are not Latin as they are
/// written; the chat sends no line that has them, and takes them out of those that come. They are let through for
/// whoever writes, whatever the language of the game.
/// </remarks>
internal static class NameRules
{
    // Of players, guilds and alliances, tags and mounts: the Latin rule and the one of both alphabets.
    private static readonly (int Latin, int Both)[] Rules = { (1, 3), (2, 7), (8, 10), (16, 16) };

    /// <summary>All but the Latin letters, as the client has it, the Cyrillic ones and the signs that go with them.</summary>
    private const string Unwritten = @"[^\u0000-\u017F\u0400-\u052F\u2010-\u2026\u2116]+";

    private static bool done, writes;

    /// <summary>The Cyrillic letters, the dashes and quotes that go with them, and №.</summary>
    private static bool IsOurs(char c) => c is >= '\u0400' and <= '\u052F' or >= '\u2010' and <= '\u2026' or '\u2116';

    internal static void Install()
    {
        try
        {
            var harmony = new HarmonyLib.Harmony("com.jondo.fix.namerules");
            harmony.Patch(Rule(ClientNames.FieldFilter), prefix: new HarmonyMethod(typeof(NameRules), nameof(BeforeFilter)));
            harmony.Patch(Rule(ClientNames.ChatRefuses), prefix: new HarmonyMethod(typeof(NameRules), nameof(BeforeChat)));
        }
        catch (Exception ex) { MelonLogger.Warning("[JondoFix] Text fields without Cyrillic: " + ex.Message); }
    }

    private static MethodInfo Rule(string name) => AccessTools.Method(typeof(TextRules), name, new[] { typeof(string) });

    /// <summary>The client judges the line by the rest of it.</summary>
    private static void BeforeChat(ref string __0)
    {
        if (__0 != null && __0.Any(IsOurs)) __0 = string.Concat(__0.Where(c => !IsOurs(c)));
    }

    /// <summary>Our letters stay as they are; what is between them goes through the client's filter as ever.</summary>
    private static bool BeforeFilter(string __0, ref string __result)
    {
        if (__0 == null || !__0.Any(IsOurs)) return true;
        var kept = new StringBuilder();
        for (int at = 0; at < __0.Length;)
        {
            int from = at;
            bool ours = IsOurs(__0[at]);
            while (at < __0.Length && IsOurs(__0[at]) == ours) at++;
            string part = __0.Substring(from, at - from);
            kept.Append(ours ? part : (string)Rule(ClientNames.FieldFilter).Invoke(null, new object[] { part }));
        }
        __result = kept.ToString();
        return false;
    }

    internal static void Tick()
    {
        if (done && writes || Time.frameCount % 30 != 0) return;
        if (!writes && ClientNames.Unwritten != null)
        {
            ClientNames.Unwritten = new Regex(Unwritten);
            writes = true;
        }

        if (done) return;
        var rules = DataCenterModule.namingRulesDataRoot?.objectsById;
        if (rules == null || rules.Count == 0) return;
        done = true;
        foreach (var (latin, both) in Rules)
        {
            if (!rules.TryGetValue(latin, out var rule) || !rules.TryGetValue(both, out var other)) continue;
            string wider = NameLetters.InEither(rule.regexp);
            rule.regexp = wider;
            other.regexp = wider;
        }
    }
}
