using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "variants": how often the neighbours' decor switches shader variant in draw order (each switch
    /// ends a batch of the SRP batcher), and "variants off|on" to try them all on the plain variant.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static readonly string[] MotionKeywords = { "_ISWINDSENSITIVE_ON", "_ENABLEROTATION_ON", "_ENABLEDISTORTION_ON" };
        private static readonly Dictionary<IntPtr, (Material m, string[] kw)> KeywordsTaken = new Dictionary<IntPtr, (Material, string[])>();

        private static void Variants(string[] a, StringBuilder sb)
        {
            var draws = new List<(int q, string shader, string kw)>();
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || r.dfkh == null || mapId == _centerId) continue;
                foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!rend.enabled || !rend.gameObject.name.StartsWith("Layer_")) continue;
                    foreach (var m in rend.sharedMaterials)
                    {
                        if (m == null) continue;
                        if (a.Length > 1 && a[1] == "off")
                        {
                            var on = MotionKeywords.Where(m.IsKeywordEnabled).ToArray();
                            if (on.Length > 0 && !KeywordsTaken.ContainsKey(m.Pointer)) { KeywordsTaken[m.Pointer] = (m, on); foreach (var k in on) m.DisableKeyword(k); }
                        }
                        draws.Add((m.renderQueue, m.shader.name, string.Join("+", m.shaderKeywords.OrderBy(k => k))));
                    }
                }
            }
            if (a.Length > 1 && a[1] == "on")
            {
                foreach (var (m, kw) in KeywordsTaken.Values) if (m != null) foreach (var k in kw) m.EnableKeyword(k);
                KeywordsTaken.Clear();
            }
            if (a.Length > 1 && a[1] == "props") VariantProps(sb);
            if (a.Length > 1 && a[1] == "shader")
            {
                Shader sh = null;
                foreach (var (mapId, r) in ByMap)
                    if (r != null && r.dfkh != null)
                        foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                            foreach (var m in rend.sharedMaterials) if (m != null && m.shader.name == "Custom/DofusMainShader") { sh = m.shader; break; }
                if (sh != null)
                    for (int i = 0; i < sh.GetPropertyCount(); i++)
                        sb.AppendLine($"  {sh.GetPropertyName(i)} {sh.GetPropertyType(i)}");
                if (sh != null) sb.AppendLine("  keywords: " + string.Join(" ", sh.keywordSpace.keywordNames));
            }
            var sorted = draws.OrderBy(d => d.q).ToList();
            int switches = 0;
            for (int i = 1; i < sorted.Count; i++)
                if (sorted[i].shader != sorted[i - 1].shader || sorted[i].kw != sorted[i - 1].kw) switches++;
            sb.AppendLine($"neighbour layer draws {draws.Count}, variant switches in queue order {switches}, keywords taken {KeywordsTaken.Count}");
            foreach (var g in draws.GroupBy(d => d.shader + " [" + d.kw + "]").OrderByDescending(g => g.Count()).Take(8))
                sb.AppendLine($"  {g.Count()} {g.Key}");
        }

        private static readonly string[] PropsToRead =
        {
            "_Flexibilities", "_ShouldSwingArray", "_WindHierarchyDepth", "_RotationCenter", "_RotationFrequency", "_RotationAmplitude",
            "_IsRotationAnimLinkedToWind", "_RotationTimeOffset", "_ShouldSmoothRotation", "_DistortionVector", "_DistortionUVMode",
            "_DistortionNoiseTex_ST", "_ScalePivot"
        };

        /// <summary>The values a piece that does not move holds for each motion property, and one that does.</summary>
        private static void VariantProps(StringBuilder sb)
        {
            var seen = new Dictionary<string, Dictionary<string, int>>();
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || r.dfkh == null) continue;
                foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!rend.gameObject.name.StartsWith("Layer_")) continue;
                    foreach (var m in rend.sharedMaterials)
                    {
                        if (m == null) continue;
                        bool wind = m.IsKeywordEnabled("_ISWINDSENSITIVE_ON"), rot = m.IsKeywordEnabled("_ENABLEROTATION_ON"), dist = m.IsKeywordEnabled("_ENABLEDISTORTION_ON");
                        foreach (var p in PropsToRead)
                        {
                            if (!m.HasProperty(p)) continue;
                            bool on = p.StartsWith("_Rotation") || p == "_IsRotationAnimLinkedToWind" || p == "_ShouldSmoothRotation" || p == "_ScalePivot" ? rot
                                    : p.StartsWith("_Distortion") ? dist : wind;
                            var v = m.GetVector(p);
                            string key = (on ? "on  " : "off ") + p;
                            if (!seen.TryGetValue(key, out var d)) seen[key] = d = new Dictionary<string, int>();
                            string val = $"{v.x:0.###},{v.y:0.###},{v.z:0.###},{v.w:0.###}";
                            d[val] = d.TryGetValue(val, out int c) ? c + 1 : 1;
                        }
                        foreach (var name in BendPoints)
                        {
                            string key = (wind ? "on  " : "off ") + name;
                            string val;
                            try { var arr = m.GetVectorArray(name); val = arr == null ? "none" : $"len {arr.Length}"; } catch { val = "none"; }
                            if (!seen.TryGetValue(key, out var d)) seen[key] = d = new Dictionary<string, int>();
                            d[val] = d.TryGetValue(val, out int c) ? c + 1 : 1;
                        }
                    }
                }
            }
            foreach (var (key, d) in seen.OrderBy(k => k.Key.Substring(4)).ThenBy(k => k.Key))
                sb.AppendLine($"  {key}: " + string.Join("  ", d.OrderByDescending(x => x.Value).Take(4).Select(x => $"{x.Key} x{x.Value}")) + (d.Count > 4 ? $"  (+{d.Count - 4} more)" : ""));
        }
    }
}
