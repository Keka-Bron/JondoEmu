global using HaloRenderer = NativeStubs.Renderer;
using System.Reflection;
using Il2CppCore.Features.Fight.FightStates.State;

namespace UnityEngine { public static class Time { public static int frameCount; } }
namespace MelonLoader
{
    public static class MelonLogger
    {
        public static readonly List<string> Warnings = new();
        public static void Msg(string message) { }
        public static void Warning(string message) => Warnings.Add(message);
    }
}
namespace HarmonyLib
{
    public sealed class HarmonyMethod(MethodInfo method) { public MethodInfo Method = method; }
    public static class AccessTools
    {
        public static MethodInfo Method(Type type, string name, Type[] parameters = null)
            => parameters == null ? type.GetMethod(name, (BindingFlags)60)
                : type.GetMethod(name, (BindingFlags)60, null, parameters, null);
    }
    public sealed class Harmony
    {
        public Harmony(string id) { ArgumentException.ThrowIfNullOrEmpty(id); }
        private static readonly Dictionary<MethodBase, HarmonyMethod> Postfixes = new(), Prefixes = new();
        public void Patch(MethodBase method, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            if (method == null) throw new Exception("Missing binding");
            if (prefix != null) Prefixes[method] = prefix;
            if (postfix != null) Postfixes[method] = postfix;
        }
        public static void After(MethodBase method, params object[] args)
        { if (Postfixes.TryGetValue(method, out var patch)) patch.Method.Invoke(null, args); }
        public static void Before(MethodBase method, params object[] args)
        { if (Prefixes.TryGetValue(method, out var patch)) patch.Method.Invoke(null, args); }
    }
}
namespace Il2CppCore.Features.Fight.FightStates.State
{
    public struct BuffId { public uint baseId; public int scope; }
    public sealed class EntityHaloInfo
    {
        public IntPtr Pointer = (IntPtr)1;
        public int haloId, m_forcedShape, m_shapeOffset, m_status;
        public long casterId;
        public int[] m_shapes = [123, 456];
        public BuffId[] buffIds = [new() { baseId = 7, scope = 0 }];
    }
    public sealed class FightState
    {
        public readonly Dictionary<(long Actor, int Halo, long Caster), EntityHaloInfo> Halos = new();
        public List<EntityHaloInfo> wip(long actor, int halo, long caster)
            => Halos.TryGetValue((actor, halo, caster), out var info) ? [info] : [];
    }
}
namespace NativeStubs
{
    public sealed class Renderer
    {
        private static long next;
        public IntPtr Pointer = (IntPtr)Interlocked.Increment(ref next);
        public FightState State = new();
        public bool BrokenReader;
        public readonly List<(long Actor, EntityHaloInfo Info)> Draws = new();
        private void Draw(long actor, EntityHaloInfo info, MethodBase method)
        {
            Draws.Add((actor, info));
            HarmonyLib.Harmony.After(method, this, actor, info, method);
        }
        public void bjaa(long actor, EntityHaloInfo info) => Draw(actor, info, MethodBase.GetCurrentMethod());
        public void kyg(long actor, EntityHaloInfo info) => Draw(actor, info, MethodBase.GetCurrentMethod());
        public void eqy(long actor, EntityHaloInfo info) => Draw(actor, info, MethodBase.GetCurrentMethod());
        public void caa(long actor, EntityHaloInfo info) => Draw(actor, info, MethodBase.GetCurrentMethod());
        public void Reset() => HarmonyLib.Harmony.Before(MethodBase.GetCurrentMethod(), this);
    }
}
namespace JondoFix
{
    internal static class JondoFixMod { internal static bool UseLocalRedirect = true; }
    internal static class ClientNames
    {
        internal static readonly string[] HaloRefreshMethods = ["bjaa", "kyg", "eqy", "caa"];
        internal static FightState CurrentFightState(this HaloRenderer renderer)
            => renderer.BrokenReader ? throw new InvalidOperationException("Disposed scene") : renderer.State;
        internal static bool TryCurrentHalo(this FightState state, long actor, int halo, long caster, out EntityHaloInfo info)
        {
            var matches=state.wip(actor,halo,caster);
            info=matches.Count>0 ? matches[0] : null;
            return info!=null;
        }
    }
}
