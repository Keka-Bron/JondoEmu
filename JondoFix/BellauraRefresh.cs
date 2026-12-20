using System;
#if JONDO_CLIENT_DECEMBER
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppCore.Features.Fight.FightStates.State;
using MelonLoader;
using UnityEngine;
#endif

namespace JondoFix
{
    /// <summary>
    /// Replay a native halo drawing update after the frame's buff/state changes have settled.
    /// Only the renderer is called: no new spell, buff, counter or movement is produced.
    /// Native playtesting of the immediate visual result is still required.
    /// </summary>
    internal static class BellauraRefresh
    {
#if JONDO_CLIENT_DECEMBER
        private sealed class Entry
        {
            internal HaloRenderer Renderer;
            internal long Actor;
            internal EntityHaloInfo Halo;
            internal MethodBase Method;
            internal int Frame;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<(IntPtr Renderer, long Actor, int Halo, long Caster), Entry> Pending = new();
        private static readonly Dictionary<(IntPtr Renderer, long Actor, int Halo, long Caster), (int Forced, int Offset)> Shapes = new();
        [ThreadStatic] private static bool _replaying;
        private static int _warnings;
        private static int _reported;
        private static bool _installed;

        internal static void Install()
        {
            if (_installed || !JondoFixMod.UseLocalRedirect) return;
            _installed = true;
            var harmony = new HarmonyLib.Harmony("com.jondo.fix.bellaura");
            int installed = 0;
            foreach (string name in ClientNames.HaloRefreshMethods)
            {
                try
                {
                    var method = AccessTools.Method(typeof(HaloRenderer), name,
                        new[] { typeof(long), typeof(EntityHaloInfo) });
                    if (method == null) throw new MissingMethodException(typeof(HaloRenderer).FullName, name);
                    harmony.Patch(method, postfix: new HarmonyMethod(AccessTools.Method(typeof(ObserveNativeUpdate), "Postfix")));
                    installed++;
                }
                catch (Exception exception) { Warn(exception); }
            }
            try
            {
                harmony.Patch(AccessTools.Method(typeof(HaloRenderer), nameof(HaloRenderer.Reset)),
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(ForgetScene), "Prefix")));
            }
            catch (Exception exception) { Warn(exception); }
            MelonLogger.Msg($"[JondoFix] Bellaura refresh: {installed}/{ClientNames.HaloRefreshMethods.Length} native rendering hooks installed.");
        }

        private static class ObserveNativeUpdate
        {
            private static void Postfix(HaloRenderer __instance, long __0, EntityHaloInfo __1, MethodBase __originalMethod)
            {
                if (_replaying || !JondoFixMod.UseLocalRedirect || __instance == null || __1 == null) return;
                try
                {
                    if (__instance.Pointer == IntPtr.Zero || __1.Pointer == IntPtr.Zero) return;
                    int halo = __1.haloId;
                    if (!(halo >= 11 && halo <= 16) && !(halo >= 32 && halo <= 35)) return;
                    // Coalesce updates of the same actor/halo/source, keeping the newest native info.
                    // Retain the first deadline so repeated notifications cannot postpone the redraw forever.
                    var key = (__instance.Pointer, __0, __1.haloId, __1.casterId);
                    lock (Sync)
                    {
                        var shape = (__1.m_forcedShape, __1.m_shapeOffset);
                        if (Shapes.TryGetValue(key, out var seen) && seen == shape && !Pending.ContainsKey(key)) return;
                        if (!Shapes.ContainsKey(key) && Shapes.Count >= 64) return;
                        Shapes[key] = shape;
                        int frame = Pending.TryGetValue(key, out var previous) ? previous.Frame : Time.frameCount + 2;
                        if (!Pending.ContainsKey(key) && Pending.Count >= 64) return;
                        Pending[key] = new Entry
                        {
                            Renderer = __instance, Actor = __0, Halo = __1,
                            Method = __originalMethod, Frame = frame
                        };
                    }
                }
                catch (Exception exception) { Warn(exception); }
            }
        }

        private static class ForgetScene
        {
            private static void Prefix(HaloRenderer __instance)
            {
                if (__instance == null) return;
                lock (Sync)
                {
                    foreach (var key in Pending.Keys.Where(key => key.Renderer == __instance.Pointer).ToArray())
                        Pending.Remove(key);
                    foreach (var key in Shapes.Keys.Where(key => key.Renderer == __instance.Pointer).ToArray())
                        Shapes.Remove(key);
                }
            }
        }

        internal static void Tick()
        {
            List<Entry> due;
            lock (Sync)
            {
                if (Pending.Count == 0) return;
                var keys = Pending.Where(pair => Time.frameCount >= pair.Value.Frame).Select(pair => pair.Key).ToArray();
                due = new List<Entry>(keys.Length);
                foreach (var key in keys) { due.Add(Pending[key]); Pending.Remove(key); }
            }

            foreach (var entry in due)
            {
                try
                {
                    if (!JondoFixMod.UseLocalRedirect || entry.Renderer == null || entry.Renderer.Pointer == IntPtr.Zero
                        || entry.Halo == null || entry.Halo.Pointer == IntPtr.Zero) continue;
                    _replaying = true;
                    // This native method checks the current fight's buff IDs before updating its mark.
                    // Removed buffs therefore do not create an old halo again.
                    entry.Method.Invoke(entry.Renderer, new object[] { entry.Actor, entry.Halo });
                    if (_reported++ < 12)
                        MelonLogger.Msg($"[JondoFix] Bellaura redraw: actor={entry.Actor}, halo={entry.Halo.haloId}, source={entry.Halo.casterId}.");
                }
                catch (Exception exception) { Warn(exception); }
                finally { _replaying = false; }
            }
        }

        private static void Warn(Exception exception)
        {
            if (_warnings++ < 3)
                MelonLogger.Warning("[JondoFix] Bellaura redraw: " + (exception.InnerException ?? exception).Message);
        }
#else
        internal static void Install() { }
        internal static void Tick() { }
#endif
    }
}
