using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppCore.UILogic.GameUICore;
using Il2CppCore.DataCenter;
using MelonLoader;
using UnityEngine;
#if JONDO_PROTOCOL_DECEMBER
using MapInfoMessage = Il2Cpp.cde;
#else
using MapInfoMessage = Il2Cpp.ccn;
#endif

namespace JondoFix
{
    /// <summary>
    /// The native map info window updates coordinates asynchronously on map change.
    /// A direct world transition can leave its [x,y] label blank and the minimap's
    /// current position on the previous map until the user toggles coordinates in
    /// the context menu. Replay the native map-info setter after its map data arrives,
    /// retaining the user's show/hide preference and never manufacturing coordinates.
    /// </summary>
    [HarmonyPatch(typeof(MapInfoUI), nameof(MapInfoUI.OnMapComplementaryInformationsData))]
    public static class MapInfoRefresh
    {
        private sealed class Entry
        {
            public MapInfoUI Owner;
            public long Map;
            public short SubArea;
            public int Frame;
        }

        private static readonly Dictionary<IntPtr, Entry> Pending = new Dictionary<IntPtr, Entry>();
        private static int _warnings;

        private static void Postfix(MapInfoUI __instance, MapInfoMessage message)
        {
            if (!JondoFixMod.UseLocalRedirect || __instance == null || message == null) return;
            try
            {
                var id = __instance.Pointer;
                if (id == IntPtr.Zero) return;
                // ccn is the client's MapComplementaryInfo hook, whose members are the
                // original MapId (tez) and SubAreaId (tfa), not coordinates.
                Pending[id] = new Entry
                {
                    Owner = __instance,
#if JONDO_PROTOCOL_DECEMBER
                    Map = message.fmzc, SubArea = message.fmzd,
#else
                    Map = message.fizx, SubArea = message.fizy,
#endif
                    Frame = Time.frameCount + 3
                };
            }
            catch (Exception e) { Warn(e); }
        }

        /// <summary>Called by the same JondoFix Unity update loop as other visual fixes.</summary>
        internal static void Tick()
        {
            if (Pending.Count == 0) return;
            var due = new List<IntPtr>();
            foreach (var pair in Pending)
            {
                var e = pair.Value;
                if (Time.frameCount < e.Frame) continue;
                due.Add(pair.Key);
                try
                {
                    if (e.Owner == null || e.Owner.Pointer != pair.Key) continue;
                    var coords = DataCenterModule.mapsInformationDataRoot?.GetMapInformationById(e.Map);
                    if (coords == null) continue;
                    // Reuse the exact native method used for a complete map entry:
                    // it updates the left map header and its own coordinates display.
                    // There is no visibility toggle (which would overwrite preferences).
                    e.Owner.SetMapInfoData(e.Map, e.SubArea,
                        new Il2CppSystem.Nullable<int>(coords.posX),
                        new Il2CppSystem.Nullable<int>(coords.posY));
                }
                catch (Exception ex) { Warn(ex); }
            }
            foreach (var key in due) Pending.Remove(key);
        }

        private static void Warn(Exception exception)
        {
            if (_warnings++ < 3) MelonLogger.Warning("[JondoFix] Map-info refresh: " + exception.Message);
        }
    }
}
