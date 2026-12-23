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
    /// Redraw a Bellaphone halo when its current fight-state snapshot changes, even
    /// when the native renderer receives no movement notification. Rendering uses
    /// the live buff IDs and shape, never a saved EntityHaloInfo value-type copy.
    /// </summary>
    internal static class BellauraRefresh
    {
#if JONDO_CLIENT_DECEMBER
        private sealed class Entry
        {
            internal HaloRenderer Renderer;
            internal long Actor;
            internal MethodBase Method;
            internal string Drawn;
            internal int DueFrame = -1;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<(IntPtr Renderer, long Actor, int Halo, long Caster), Entry> Tracked = new();
        [ThreadStatic] private static bool _replaying;
        private static int _nextPollFrame;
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
            MelonLogger.Msg($"[JondoFix] Bellaura refresh v3: {installed}/{ClientNames.HaloRefreshMethods.Length} native rendering hooks installed; live fight-state tracking with list reader.");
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
                    // This argument is a native value-type snapshot. Keep its visual stamp,
                    // not the object: size-only spells can replace it without calling us again.
                    var key = (__instance.Pointer, __0, __1.haloId, __1.casterId);
                    lock (Sync)
                    {
                        if (!Tracked.TryGetValue(key, out var entry))
                        {
                            if (Tracked.Count >= 64) return;
                            entry = new Entry();
                            Tracked.Add(key, entry);
                        }
                        entry.Renderer = __instance;
                        entry.Actor = __0;
                        entry.Method = __originalMethod;
                        entry.Drawn = Stamp(__1);
                        entry.DueFrame = -1;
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
                    foreach (var key in Tracked.Keys.Where(key => key.Renderer == __instance.Pointer).ToArray())
                        Tracked.Remove(key);
                    _nextPollFrame = 0;
                    _reported = 0;
                }
            }
        }

        internal static void Tick()
        {
            KeyValuePair<(IntPtr Renderer, long Actor, int Halo, long Caster), Entry>[] tracked;
            int frame = Time.frameCount;
            lock (Sync)
            {
                if (!JondoFixMod.UseLocalRedirect) { Tracked.Clear(); return; }
                if (Tracked.Count == 0 || frame < _nextPollFrame) return;
                _nextPollFrame = frame + 2;
                tracked = Tracked.ToArray();
            }

            foreach (var pair in tracked)
            {
                var key = pair.Key;
                var entry = pair.Value;
                try
                {
                    if (entry.Renderer == null || entry.Renderer.Pointer == IntPtr.Zero)
                    {
                        lock (Sync) Tracked.Remove(key);
                        continue;
                    }
                    var state = entry.Renderer?.CurrentFightState();
                    // Missing/dead/dispelled halos must never be recreated from a saved copy.
                    if (state == null
                        || !state.TryCurrentHalo(key.Actor, key.Halo, key.Caster, out var halo)
                        || halo == null || halo.Pointer == IntPtr.Zero || halo.haloId != key.Halo
                        || halo.casterId != key.Caster || halo.buffIds == null || halo.buffIds.Length == 0)
                    {
                        lock (Sync) Tracked.Remove(key);
                        continue;
                    }
                    string current = Stamp(halo);
                    lock (Sync)
                    {
                        if (!Tracked.TryGetValue(key, out var owner) || !ReferenceEquals(owner, entry)) continue;
                        if (current == entry.Drawn) { entry.DueFrame = -1; continue; }
                        // Keep the first deadline but read the latest snapshot when drawing.
                        if (entry.DueFrame < 0) entry.DueFrame = frame + 2;
                        if (frame < entry.DueFrame) continue;
                    }
                    _replaying = true;
                    entry.Method.Invoke(entry.Renderer, new object[] { entry.Actor, halo });
                    lock (Sync) { entry.Drawn = current; entry.DueFrame = -1; }
                    if (_reported++ < 24)
                        MelonLogger.Msg($"[JondoFix] Bellaura redraw v3: actor={key.Actor}, halo={key.Halo}, source={key.Caster}, forced={halo.m_forcedShape}, offset={halo.m_shapeOffset}, status={(int)halo.m_status}.");
                }
                catch (Exception exception)
                {
                    lock (Sync) Tracked.Remove(key);
                    Warn(exception);
                }
                finally { _replaying = false; }
            }
        }

        private static string Stamp(EntityHaloInfo halo)
            => $"{halo.m_forcedShape}:{halo.m_shapeOffset}:{(int)halo.m_status}|"
                + (halo.m_shapes == null ? "" : string.Join(",", halo.m_shapes)) + "|"
                + (halo.buffIds == null ? "" : string.Join(",", halo.buffIds.Select(buff => $"{buff.baseId}:{(int)buff.scope}")));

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
