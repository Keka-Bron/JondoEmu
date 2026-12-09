using System;
using System.Linq;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// A map's particles hang from one ParticlesParent under its root. The client's load of a map destroys the
    /// ParticlesParent it holds before making the new map's, and a neighbour's load reached the current map's:
    /// after the first neighbour loaded, the current map had no particles left. Console "keepparticles 1" refuses
    /// that destroy while a neighbour loads. Off by default: kept, Canopea's background clouds (nuages_fond) drew
    /// over the walkways, which they never do in the single-map view, and every Destroy call paid for the check.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _particlesGuarded;
        internal static bool _keepCentreParticles;
        public static int ParticleSaves;

        private static void GuardParticles()
        {
            _particlesGuarded = true;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(KeepCentreParticles)));
            foreach (var m in typeof(UnityEngine.Object).GetMethods().Where(m => m.Name == "Destroy" || m.Name == "DestroyImmediate"))
            {
                try { _harmony.Patch(m, prefix: prefix); }
                catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] particles guard: " + ex.Message); }
            }
        }

        public static bool KeepCentreParticles(UnityEngine.Object __0)
        {
            if (!_keepCentreParticles || _mode == 0 || (_stepExtra == IntPtr.Zero && !_suppress) || ReferenceEquals(__0, null)) return true;
            try
            {
                var go = __0.TryCast<GameObject>();
                if (go == null || go.name != "ParticlesParent") return true;
                var root = go.transform.root;
                if (root == null || root.name != "map_" + _centerId) return true;
                ParticleSaves++;
                return false;
            }
            catch { return true; }
        }
    }
}
