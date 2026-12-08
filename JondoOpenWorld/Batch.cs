using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace JondoOpenWorld
{
    public partial class OpenWorldMod
    {
        // The shader properties that tell one decor material from another (texture, wind, swing, distortion).
        private static readonly string[] MatKeyProps =
        {
            "_Flexibilities", "_ShouldSwingArray", "_WindHierarchyDepth", "_RotationCenter", "_RotationFrequency",
            "_RotationAmplitude", "_IsRotationAnimLinkedToWind", "_RotationTimeOffset", "_ShouldSmoothRotation",
            "_DistortionNoiseTex_ST", "_DistortionVector", "_DistortionUVMode", "_ScalePivot", "_Color",
            "_AlphaClip", "_BlendSourceFactorRGB", "_BlendDestinationFactorRGB", "_ZTestComp", "_StencilRef", "_StencilComp",
        };
        private static readonly string[] MatKeyTextures = { "_MainTex", "_DistortionNoiseTex", "_DistortionMask", "_AlphaTex" };
        private static readonly Dictionary<IntPtr, string> MatKeyOf = new Dictionary<IntPtr, string>();

        /// <summary>The key with the wind, swing and distortion left out: how the piece would draw standing still.</summary>
        private static string StillKey(Material m)
        {
            var t = m.HasProperty("_MainTex") ? m.mainTexture : null;
            return m.shader.name + "|" + (t != null ? t.GetInstanceID() : 0) + "|" + m.GetFloat("_BlendDestinationFactorRGB") + "|" + m.GetFloat("_StencilRef");
        }

        /// <summary>Two materials with the same key draw alike: their pieces can share one draw call.</summary>
        private static string MatKey(Material m)
        {
            if (m == null) return null;
            if (MatKeyOf.TryGetValue(m.Pointer, out var k)) return k;
            var sb = new StringBuilder(m.shader.name).Append('|').Append(string.Join("+", m.shaderKeywords));
            foreach (var t in MatKeyTextures)
                if (m.HasProperty(t) && (t != "_DistortionNoiseTex" && t != "_DistortionMask" || m.IsKeywordEnabled("_ENABLEDISTORTION_ON"))) { var tex = m.GetTexture(t); sb.Append('|').Append(tex != null ? tex.GetInstanceID() : 0); }
            // Only what the material switches on tells it apart: a still piece's wind and swing settings are unused.
            var kw = new HashSet<string>(m.shaderKeywords);
            bool wind = kw.Contains("_ISWINDSENSITIVE_ON"), rot = kw.Contains("_ENABLEROTATION_ON"), dist = kw.Contains("_ENABLEDISTORTION_ON");
            foreach (var p in MatKeyProps)
            {
                bool used = p.StartsWith("_Rotation") || p == "_IsRotationAnimLinkedToWind" || p == "_ShouldSmoothRotation" || p == "_ScalePivot" ? rot
                          : p.StartsWith("_Distortion") ? dist
                          : p == "_Flexibilities" || p == "_ShouldSwingArray" || p == "_WindHierarchyDepth" ? wind : true;
                if (used && m.HasProperty(p)) { var v = m.GetVector(p); sb.Append('|').Append(v.x).Append(',').Append(v.y).Append(',').Append(v.z).Append(',').Append(v.w); }
            }
            if (wind)
                foreach (var name in BendPoints)
                    try { var arr = m.GetVectorArray(name); if (arr != null) foreach (var v in (Vector4[])arr) sb.Append('/').Append(v.x).Append(',').Append(v.y); } catch { }
            if (MatKeyOf.Count > 50000) MatKeyOf.Clear();
            return MatKeyOf[m.Pointer] = sb.ToString();
        }

        /// <summary>
        /// How few draw calls a layer could take: its submeshes in draw order, each joining the latest earlier
        /// group of the same material that nothing drawn in between overlaps (alpha blending only cares about
        /// order where pixels meet). band > 0 also keeps a group within that many rows of the grid, so actors
        /// can still stand between the decor of different rows.
        /// </summary>
        private static int BatchCount(MeshRenderer rend, Mesh mesh, float band, bool still = false)
        {
            var p = PiecesOf(mesh);
            var mats = rend.sharedMaterials;
            var verts = Original.TryGetValue(mesh.Pointer, out var w) ? w : (Vector3[])mesh.vertices;
            var groups = new List<(string key, float x0, float y0, float x1, float y1, float row, List<(float x0, float y0, float x1, float y1)> boxes)>();
            for (int s = 0; s + 1 < p.SubStart.Length && s < mats.Length; s++)
            {
                if (mats[s] == null || p.SubStart[s + 1] <= p.SubStart[s]) continue;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                for (int t = p.SubStart[s]; t < p.SubStart[s + 1]; t++)
                {
                    var q = verts[p.Tris[t]];
                    if (q.x < x0) x0 = q.x; if (q.x > x1) x1 = q.x; if (q.y < y0) y0 = q.y; if (q.y > y1) y1 = q.y;
                }
                string key = still ? StillKey(mats[s]) : MatKey(mats[s]);
                int join = -1;
                for (int g = groups.Count - 1; g >= 0; g--)
                {
                    var G = groups[g];
                    if (G.key == key && (band <= 0 || Math.Abs(G.row - y0) <= band)) { join = g; break; }
                    if (G.x1 > x0 && G.x0 < x1 && G.y1 > y0 && G.y0 < y1 &&
                        G.boxes.Any(b => b.x1 > x0 && b.x0 < x1 && b.y1 > y0 && b.y0 < y1)) break;
                }
                if (join < 0) groups.Add((key, x0, y0, x1, y1, y0, new List<(float, float, float, float)> { (x0, y0, x1, y1) }));
                else
                {
                    var G = groups[join];
                    G.boxes.Add((x0, y0, x1, y1));
                    groups[join] = (G.key, Math.Min(G.x0, x0), Math.Min(G.y0, y0), Math.Max(G.x1, x1), Math.Max(G.y1, y1), G.row, G.boxes);
                }
            }
            return groups.Count;
        }

        private static void BatchEstimate(StringBuilder sb)
        {
            int subs = 0, free = 0, banded = 0, keys = 0, still = 0, moving = 0;
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || r.dfkk == null || r.dfkj == null || !r.dfkj.isReadable) continue;
                var mats = r.dfkk.sharedMaterials;
                int n = mats.Count(m => m != null);
                int a = BatchCount(r.dfkk, r.dfkj, 0), b = BatchCount(r.dfkk, r.dfkj, 86f);
                int k = mats.Where(m => m != null).Select(MatKey).Distinct().Count();
                int st = BatchCount(r.dfkk, r.dfkj, 86f, true);
                still += st;
                moving += mats.Count(m => m != null && (m.IsKeywordEnabled("_ISWINDSENSITIVE_ON") || m.IsKeywordEnabled("_ENABLEROTATION_ON") || m.IsKeywordEnabled("_ENABLEDISTORTION_ON")));
                subs += n; free += a; banded += b; keys += k;
                sb.AppendLine($"  map {mapId}: {n} calls, {k} materials, grouped {a}, grouped within 4 rows {b}");
            }
            sb.AppendLine($"sortable layers: {subs} calls -> {free} grouped freely, {banded} within 4 rows ({keys} different materials); {moving} of them move (wind, swing, distortion); standing still, within 4 rows: {still}");
        }

        /// <summary>Per kind of decor layer of the neighbours: submeshes drawn and how many of them move.</summary>
        private static void MotionStats(StringBuilder sb)
        {
            var kinds = new Dictionary<string, (int drawn, int moving, int all)>();
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || r.dfkh == null) continue;
                foreach (var mr in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    string kind = n.StartsWith("Layer_") ? "layer" : n.StartsWith("MergedBackground") ? "background" : n.StartsWith("MergedForeground") ? "foreground" : "other";
                    kinds.TryGetValue(kind, out var k);
                    foreach (var m in mr.sharedMaterials)
                    {
                        k.all++;
                        if (m == null) continue;
                        k.drawn++;
                        if (m.IsKeywordEnabled("_ISWINDSENSITIVE_ON") || m.IsKeywordEnabled("_ENABLEROTATION_ON") || m.IsKeywordEnabled("_ENABLEDISTORTION_ON")) k.moving++;
                    }
                    kinds[kind] = k;
                }
            }
            foreach (var (kind, k) in kinds) sb.AppendLine($"  {kind}: {k.all} slots, {k.drawn} drawn, {k.moving} of those move");
        }
    }
}
