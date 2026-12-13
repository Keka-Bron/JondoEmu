using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// A map's load sets the shaders' global wind and wave textures (where its water is, how its waves move). The
    /// neighbours load after the current map and set theirs over it: the current map's sea was drawn with a
    /// neighbour's water mask, its surface gone and the dark sea bed showing (Vulkania after a teleport). A
    /// neighbour's load does not set global shader values; the current map's stay. Console "setglobals": who set
    /// what.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _keepMainGlobals = true;
        private static bool _globalsGuarded;
        public static int GlobalsKept;

        // The map's background colour (the sea under Vulkania's half-transparent water) is the camera's clear
        // colour, set by each map's load: a neighbour's left its own (black) under the current map.
        public static readonly List<string> BackgroundLog = new List<string>();
        public static int BackgroundsKept;

        public static bool KeepMainBackground(Color __0)
        {
            string who = _stepExtra != IntPtr.Zero ? "extra" : _suppress ? "suppressed" : "main";
            bool refuse = _keepMainGlobals && _mode != 0 && _stepExtra != IntPtr.Zero;
            if (BackgroundLog.Count < 60) BackgroundLog.Add($"t{_frame} {__0} by {who}{(refuse ? " refused" : "")}");
            // What a neighbour asked for is kept for the rectangle under its own ground (Stencil.cs).
            if (_stepExtra != IntPtr.Zero)
            {
                if (BackgroundOf.Count > 512) BackgroundOf.Clear();
                BackgroundOf[_stepExtra] = __0;
            }
            if (refuse) BackgroundsKept++;
            else NoteMainBackground(__0);
            if (!refuse && HoldVoidColour(__0)) return false;
            return !refuse;
        }

        private static void GuardGlobals()
        {
            _globalsGuarded = true;
            try
            {
                var set = typeof(Camera).GetProperty("backgroundColor").GetSetMethod();
                _harmony.Patch(set, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(KeepMainBackground))));
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] background guard: " + ex.Message); }
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(KeepMainGlobal)));
            var names = new[] { "SetGlobalTexture", "SetGlobalVector", "SetGlobalFloat", "SetGlobalColor", "SetGlobalInt", "SetGlobalInteger" };
            foreach (var m in typeof(Shader).GetMethods().Where(m => names.Contains(m.Name) && m.GetParameters().Length == 2))
            {
                try { _harmony.Patch(m, prefix: prefix); }
                catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] globals guard " + m.Name + ": " + ex.Message); }
            }
        }

        public static bool KeepMainGlobal()
        {
            if (!_keepMainGlobals || _mode == 0 || _stepExtra == IntPtr.Zero) return true;
            GlobalsKept++;
            return false;
        }

        private static bool _globalsWatched;
        private static readonly Dictionary<string, int> GlobalSets = new Dictionary<string, int>();
        private static readonly List<string> GlobalLog = new List<string>();

        public static void WatchGlobalTexture(object __0, Texture __1)
        {
            try
            {
                string who = _stepExtra != IntPtr.Zero ? "extra" : _suppress ? "suppressed" : "main";
                string key = $"{__0} {who}";
                GlobalSets.TryGetValue(key, out int n); GlobalSets[key] = n + 1;
                if (GlobalLog.Count < 200) GlobalLog.Add($"t{_frame} {__0} = {(__1 != null ? __1.name + " #" + __1.GetInstanceID() : "null")} by {who}");
            }
            catch { }
        }

        internal static void SetGlobalsCommand(string[] a, StringBuilder sb)
        {
            if (!_globalsWatched)
            {
                _globalsWatched = true;
                var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(WatchGlobalTexture)));
                foreach (var m in typeof(Shader).GetMethods().Where(m => m.Name == "SetGlobalTexture" && m.GetParameters().Length == 2))
                {
                    try { _harmony.Patch(m, prefix: prefix); sb.AppendLine("watching " + m); }
                    catch (Exception ex) { sb.AppendLine("not watching " + m + ": " + ex.Message); }
                }
            }
            if (a.Length > 1 && (a[1] == "keep0" || a[1] == "keep1")) { _keepMainGlobals = a[1] == "keep1"; return; }
            sb.AppendLine($"keep the current map's globals {_keepMainGlobals}: neighbour sets refused {GlobalsKept}, backgrounds refused {BackgroundsKept}");
            foreach (var l in BackgroundLog) sb.AppendLine("background " + l);
            foreach (var kv in GlobalSets.OrderBy(k => k.Key)) sb.AppendLine($"{kv.Key}: {kv.Value}");
            int from = a.Length > 1 && int.TryParse(a[1], out int f0) ? f0 : Math.Max(0, GlobalLog.Count - 30);
            for (int i = from; i < GlobalLog.Count; i++) sb.AppendLine(GlobalLog[i]);
        }
    }
}
