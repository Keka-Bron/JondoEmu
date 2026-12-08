using System;
using System.Collections.Generic;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// The decor's shader has a variant per motion it can do (wind, swing, distortion), and the SRP batcher
    /// starts a new batch each time two pieces drawn one after the other use different variants: with the
    /// neighbours' pieces in draw order, two switches in three draws, most of the frame's main-thread time.
    /// A piece without distortion holds a zero distortion vector, so it draws the same on the distortion variant:
    /// it is given that one, and far fewer pieces in a row change variant. (Wind and rotation cannot be shared
    /// that way: with every setting at zero their variants still move the vertices, as frozen-time captures show.)
    /// </summary>
    public partial class OpenWorldMod
    {
        private const string Wind = "_ISWINDSENSITIVE_ON", Rotation = "_ENABLEROTATION_ON", Distortion = "_ENABLEDISTORTION_ON";
        private static bool _unify = true;
        private static string _unifyWhat = "d";          // w wind, r rotation, d distortion 
        private static readonly string[] WindStill = { "_Flexibilities", "_ShouldSwingArray", "_WindSwingNoiseAmplitudes" };
        private static readonly string[] RotationStill =
        {
            "_RotationAmplitude", "_RotationFrequency", "_IsRotationAnimLinkedToWind", "_RotationOffset", "_IsRotationOffsetMapNoised",
            "_ShouldRotationApplyNoise", "_RotationNoiseStrength", "_IsRotationNoiseLinkedToWind"
        };
        private static readonly string[] DistortionStill = { "_DistortionVector", "_IsDistortionLinkedToWind" };
        private static readonly Dictionary<IntPtr, (Material m, bool wind, bool rot, bool dist)> Unified =
            new Dictionary<IntPtr, (Material, bool, bool, bool)>();
        private static IntPtr _mainShader;
        public static int UnifiedKeywords;

        private static bool AllZero(Material m, string[] props)
        {
            foreach (var p in props) if (!Zero(m, p)) return false;
            return true;
        }

        private static bool Zero(Material m, string prop)
        {
            if (!m.HasProperty(prop)) return true;
            var v = m.GetVector(prop);
            return v.x == 0f && v.y == 0f && v.z == 0f && v.w == 0f;
        }

        private static void Unify(MeshRenderer rend)
        {
            if (!_unify || rend == null) return;
            if (Unified.Count > 40000)
            {
                var gone = new List<IntPtr>();
                foreach (var (ptr, u) in Unified) if (u.m == null) gone.Add(ptr);
                foreach (var ptr in gone) Unified.Remove(ptr);
            }
            foreach (var m in rend.sharedMaterials)
            {
                if (m == null || Unified.ContainsKey(m.Pointer)) continue;
                var shader = m.shader;
                if (shader == null) continue;
                if (_mainShader == IntPtr.Zero && shader.name == "Custom/DofusMainShader") _mainShader = shader.Pointer;
                if (shader.Pointer != _mainShader) { Unified[m.Pointer] = (m, false, false, false); continue; }
                bool wind = _unifyWhat.Contains('w') && !m.IsKeywordEnabled(Wind) && AllZero(m, WindStill);
                bool rot = _unifyWhat.Contains('r') && !m.IsKeywordEnabled(Rotation) && AllZero(m, RotationStill);
                bool dist = _unifyWhat.Contains('d') && !m.IsKeywordEnabled(Distortion) && AllZero(m, DistortionStill);
                if (wind) m.EnableKeyword(Wind);
                if (rot) m.EnableKeyword(Rotation);
                if (dist) m.EnableKeyword(Distortion);
                if (wind || rot || dist) UnifiedKeywords++;
                Unified[m.Pointer] = (m, wind, rot, dist);
            }
        }

        private static void Ununify()
        {
            foreach (var (m, wind, rot, dist) in Unified.Values)
            {
                if (m == null) continue;
                if (wind) m.DisableKeyword(Wind);
                if (rot) m.DisableKeyword(Rotation);
                if (dist) m.DisableKeyword(Distortion);
            }
            Unified.Clear();
            UnifiedKeywords = 0;
        }
    }
}
