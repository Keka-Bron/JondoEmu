using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// The pointer's picture. The game hands the system a pointer picture every time it looks at something under
    /// the pointer (a cell, a door, a monster, the map's edge). Sampled while it stalled, the main thread was
    /// waiting inside that call (UnityEngine.Cursor.SetCursor), up to 9 ms a call; why it waits was not found
    /// (the wait is there only while the maps round the player are being loaded or placed). With one map the
    /// calls are few; with the neighbours' things added they are dozens in a frame, and the game stopped for
    /// 200 ms and more, several frames in a row.
    /// </summary>
    public partial class OpenWorldMod
    {
        // The game works out the pointer's picture once for each thing it looks at under the pointer, and hands the
        // result to the system every time (DofusCursor.UpdateCursorTexture -> Cursor.SetCursor): 25 to 70 calls in
        // a frame on a walk across three maps of Astrub, three or four frames of 220 ms at its end. While the open
        // world is on, the calls of a frame are put off and made once, after the game's update: the picture is the
        // one the last call would have left (406 calls asked, 39 made, on that walk).
        internal static bool _cursorOnce = true;
        private static bool _cursorPass, _cursorAsked;
        private static System.Reflection.MethodInfo _cursorUpdate;
        private static object _cursorSelf;
        public static int CursorUpdatesAsked, CursorUpdatesDone;

        internal static void PatchCursor(HarmonyLib.Harmony h)
        {
            try
            {
                var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var m = typeof(Il2CppCore.UILogic.DofusCursor).GetMethods(flags).FirstOrDefault(x => x.Name == "UpdateCursorTexture" && x.GetParameters().Length == 0);
                if (m == null) { Patched.Add("cursor: UpdateCursorTexture not found"); return; }
                _cursorUpdate = m;
                h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(m.IsStatic ? nameof(CursorLater) : nameof(CursorLaterOf))));
                Patched.Add("cursor:UpdateCursorTexture" + (m.IsStatic ? "" : " (instance)"));
            }
            catch (Exception ex) { Patched.Add("cursor:" + ex.Message); }
        }

        public static bool CursorLater()
        {
            if (_cursorPass || !_cursorOnce || _mode == 0) return true;
            _cursorAsked = true; CursorUpdatesAsked++;
            return false;
        }

        public static bool CursorLaterOf(object __instance)
        {
            if (_cursorPass || !_cursorOnce || _mode == 0) return true;
            _cursorSelf = __instance;
            _cursorAsked = true; CursorUpdatesAsked++;
            return false;
        }

        /// <summary>After the game's update: the pointer's picture is worked out once, if anything asked for it.</summary>
        private static void CursorTick()
        {
            if (!_cursorAsked || _cursorUpdate == null) return;
            _cursorAsked = false;
            long t0 = Clock();
            _cursorPass = true;
            try { _cursorUpdate.Invoke(_cursorUpdate.IsStatic ? null : _cursorSelf, null); CursorUpdatesDone++; }
            catch (Exception ex) { if (CursorUpdatesDone == 0) MelonLoader.MelonLogger.Warning("[OpenWorld] pointer picture: " + ex.Message); _cursorOnce = false; }
            finally { _cursorPass = false; }
            Spend("late.cursor", t0);
        }

        private static bool _cursorProbe;
        private static long _cursorT0;
        private static IntPtr _cursorTex;
        public static int CursorSets;
        public static double CursorMs, CursorWorst;
        private static readonly List<string> CursorSlow = new List<string>();

        public static void CursorSetBefore(Texture2D __0)
        {
            _cursorT0 = Clock();
            _cursorTex = ReferenceEquals(__0, null) ? IntPtr.Zero : __0.Pointer;
        }

        public static void CursorOuterBefore() { _cursorT0 = Clock(); _cursorTex = IntPtr.Zero; }

        public static void CursorSetAfter()
        {
            double ms = MsSince(_cursorT0);
            CursorSets++; CursorMs += ms;
            if (ms > CursorWorst) CursorWorst = ms;
            if (CursorSlow.Count < 80) CursorSlow.Add($"t{_frame}:{ms:0.0}:{(long)_cursorTex & 0xffffff:x}");
        }

        /// <summary>Console "cursorcost [0|1|probe|outer|clear]": the once-a-frame switch, and how often the game set the pointer's picture and how long each call took.</summary>
        internal static void CursorCostCommand(string[] a, System.Text.StringBuilder sb)
        {
            // "cursorcost probe" times the engine's call itself (a patch on it: the engine's call then returns at
            // once, so it measures nothing of the wait), "cursorcost outer" the game's method round it.
            if (!_cursorProbe && a.Length > 1 && (a[1] == "probe" || a[1] == "outer"))
            {
                _cursorProbe = true;
                var before = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(CursorSetBefore)));
                var after = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(CursorSetAfter)));
                // "cursorcost outer" times the game's own method round the engine's call, which is left as it is.
                bool outer = a.Length > 1 && a[1] == "outer";
                var targets = outer
                    ? typeof(Il2CppCore.UILogic.DofusCursor).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Where(m => m.Name == "UpdateCursorTexture")
                    : typeof(Cursor).GetMethods().Where(m => m.Name == "SetCursor" && m.GetParameters().Length == 3);
                var beforeOuter = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(CursorOuterBefore)));
                foreach (var m in targets)
                    try { _harmony.Patch(m, prefix: outer ? beforeOuter : before, postfix: after); sb.AppendLine("timing " + m); }
                    catch (Exception ex) { sb.AppendLine("cursor probe: " + ex.Message); }
            }
            if (a.Length > 1 && (a[1] == "0" || a[1] == "1")) _cursorOnce = a[1] == "1";
            sb.AppendLine($"once a frame {_cursorOnce}: asked {CursorUpdatesAsked} times, worked out {CursorUpdatesDone}");
            sb.AppendLine($"pointer picture set {CursorSets} times, {CursorMs:0} ms in all, worst {CursorWorst:0.0} ms; frame:ms:picture " + string.Join(" ", CursorSlow));
            if (a.Length > 1 && a[1] == "clear") { CursorSets = 0; CursorMs = 0; CursorWorst = 0; CursorSlow.Clear(); }
        }
    }
}
