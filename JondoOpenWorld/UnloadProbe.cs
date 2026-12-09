using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "unloads": when the game asks the engine to unload unused assets (a scan of every object, felt as
    /// one long frame), counted with the frames it happened in.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _unloadProbe;
        private static readonly List<int> UnloadFrames = new List<int>();

        public static void NoteUnload()
        {
            if (UnloadFrames.Count > 200) UnloadFrames.RemoveAt(0);
            UnloadFrames.Add(_frame);
        }

        internal static void UnloadCommand(string[] a, System.Text.StringBuilder sb)
        {
            if (!_unloadProbe)
            {
                _unloadProbe = true;
                try
                {
                    var m = AccessTools.Method(typeof(Resources), "UnloadUnusedAssets");
                    _harmony.Patch(m, prefix: new HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(NoteUnload))));
                    sb.AppendLine("unload probe on");
                }
                catch (Exception ex) { sb.AppendLine("unload probe: " + ex.Message); }
            }
            sb.AppendLine($"frame {_frame}: unloads at " + string.Join(" ", UnloadFrames));
            if (a.Length > 1 && a[1] == "clear") UnloadFrames.Clear();
        }
    }
}
