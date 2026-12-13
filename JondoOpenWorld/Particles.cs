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
        // The current map's god rays (Godray: a band of light from a corner of its screen) were made for a view
        // that ends at the map's edge. In the open world they crossed the next maps as a pale band with straight
        // sides, between two houses of Astrub. A particle system of the current map that reaches well past its
        // rectangle is not drawn; its local effects (a zaap's swirl, sparks) stay.
        internal static bool _clipCentreParticles = true;
        internal static float _particlePastLimit = 120f;
        private static readonly System.Collections.Generic.List<Renderer> HiddenCentreParticles = new System.Collections.Generic.List<Renderer>();
        public static int CentreParticlesHidden;

        private static void CentreParticlesInside(Transform parent)
        {
            if (!_clipCentreParticles || _mode == 0 || _indoor) return;
            try
            {
                if (HiddenCentreParticles.Count > 32) HiddenCentreParticles.RemoveAll(x => !Alive(x));
                var own = OwnRect(Vector3.zero);
                foreach (var r in parent.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    if (r == null || !r.enabled) continue;
                    var bd = r.bounds;
                    var lo = bd.min; var hi = bd.max;
                    if (hi.x - lo.x <= 0f && hi.y - lo.y <= 0f) continue;
                    float past = Math.Max(Math.Max(own.xMin - lo.x, hi.x - own.xMax), Math.Max(own.yMin - lo.y, hi.y - own.yMax));
                    if (past <= _particlePastLimit) continue;
                    r.enabled = false; HiddenCentreParticles.Add(r); CentreParticlesHidden++;
                    if (_trace) TraceMain($"particles {r.gameObject.name} of the current map reach {past:0} past it: not drawn");
                }
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] centre particles: " + ex.Message); }
        }

        private static void ShowCentreParticles()
        {
            foreach (var r in HiddenCentreParticles) try { if (Alive(r)) r.enabled = true; } catch { }
            HiddenCentreParticles.Clear();
        }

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

        /// <summary>Console "particles": every particle system by map root (drawn or not, active or not) and the busiest ones.</summary>
        internal static void ParticleReport(System.Text.StringBuilder sb)
        {
            var main = Main();
            var mainRoot = main != null ? main.transform.root : null;
            var all = UnityEngine.Object.FindObjectsOfType<ParticleSystem>(true);
            var rows = all.Select(ps =>
            {
                var root = ps.transform.root;
                return (ps, root: root != null ? root.name : "?", isMain: mainRoot != null && root != null && root.Pointer == mainRoot.Pointer,
                        active: ps.gameObject.activeInHierarchy, alive: ps.particleCount, at: PositionOf(ps.transform));
            }).ToList();
            sb.AppendLine($"particle systems {rows.Count}, alive particles {rows.Sum(r => r.alive)}; centre {_centerId}, main root '{(mainRoot != null ? mainRoot.name : "-")}'");
            foreach (var g in rows.GroupBy(r => (r.root, r.isMain, r.active)).OrderByDescending(g => g.Sum(r => r.alive)))
                sb.AppendLine($"  {g.Key.root}{(g.Key.isMain ? " (main)" : "")}{(g.Key.active ? "" : " (inactive)")}: {g.Count()} systems, {g.Sum(r => r.alive)} alive");
            foreach (var r in rows.Where(r => r.active).OrderByDescending(r => r.alive).Take(12))
                sb.AppendLine($"    {r.ps.gameObject.name} under {r.root} at {r.at.x:0},{r.at.y:0} alive {r.alive}");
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
