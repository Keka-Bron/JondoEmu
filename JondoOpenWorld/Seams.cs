using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Translucent decor at the borders. A map's picture ends a little beyond its grid (its margin), and the next
    /// map repeats what stands in that band. For solid decor the two copies paint the same pixels. A translucent
    /// piece (smoke, haze, a shaft of light) is blended twice in the band and once on each side of it: a paler
    /// stripe with two straight edges along the border. How translucent a piece is comes from its texture: the mean
    /// alpha under its triangles (solid decor is near 1 inside its tight outline).
    /// </summary>
    public partial class OpenWorldMod
    {
        private static float _overlayAlpha = 0.15f;      // a piece less solid than this is a translucent overlay
        private static float _overlaySize = 100f;        // smaller pieces are left alone
        private static readonly Dictionary<int, (int w, int h, byte[] a)> AlphaOf = new Dictionary<int, (int, int, byte[])>();

        /// <summary>The texture's alpha at a quarter of its size, read back from the GPU once.</summary>
        private static (int w, int h, byte[] a) AlphaMap(Texture tex)
        {
            if (tex == null) return default;
            int key = tex.GetInstanceID();
            if (AlphaOf.TryGetValue(key, out var m)) return m;
            if (AlphaOf.Count > 512) AlphaOf.Clear();
            int w = Math.Max(1, tex.width / 4), h = Math.Max(1, tex.height / 4);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            byte[] alpha = null;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                copy.Apply();
                // One copy of the whole block (RGBA, alpha fourth): reading the pixels one by one went through
                // the IL2CPP bridge for each of them.
                var raw = (byte[])copy.GetRawTextureData();
                alpha = new byte[w * h];
                if (raw.Length >= alpha.Length * 4)
                    for (int i = 0; i < alpha.Length; i++) alpha[i] = raw[i * 4 + 3];
                else
                {
                    var px = copy.GetPixels32();
                    for (int i = 0; i < alpha.Length; i++) alpha[i] = px[i].a;
                }
                UnityEngine.Object.Destroy(copy);
            }
            catch { alpha = null; }
            finally { RenderTexture.active = before; RenderTexture.ReleaseTemporary(rt); }
            return AlphaOf[key] = (w, h, alpha);
        }

        /// <summary>
        /// How solid each wanted piece of a mesh is (0..1): the share of its texture that is opaque, among the
        /// texels that hold anything at all. The empty rim of a loosely cut sprite does not count, and neither does
        /// a soft shadow painted with a solid object: an awning with its shadow is half opaque, while smoke, haze,
        /// light and shadows have next to no opaque texel. Samples follow the triangles' area.
        /// </summary>
        private static Dictionary<int, float> PieceAlpha(Mesh mesh, Renderer rend, Vector3[] verts, int[] comp, HashSet<int> wanted)
        {
            var result = new Dictionary<int, float>();
            if (wanted.Count == 0 || rend == null) return result;
            Vector2[] uv;
            try { uv = (Vector2[])mesh.uv; } catch { return result; }
            if (uv == null || uv.Length != verts.Length) return result;
            var mats = rend.sharedMaterials;
            var sum = new Dictionary<int, (int opaque, int covered)>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int[] tri;
                try { tri = (int[])mesh.GetIndices(s); }
                catch (NotSupportedException) { tri = (int[])mesh.GetTriangles(s); }
                (int w, int h, byte[] a) map = default;
                bool loaded = false;
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    int c = comp[tri[i]];
                    if (!wanted.Contains(c)) continue;
                    if (!loaded)
                    {
                        loaded = true;
                        var mat = s < mats.Length ? mats[s] : null;
                        if (mat != null && mat.HasProperty("_MainTex")) map = AlphaMap(mat.mainTexture);
                    }
                    if (map.a == null) continue;
                    Vector2 u0 = uv[tri[i]], u1 = uv[tri[i + 1]], u2 = uv[tri[i + 2]];
                    float texels = Math.Abs((u1.x - u0.x) * (u2.y - u0.y) - (u1.y - u0.y) * (u2.x - u0.x)) / 2f * map.w * map.h;
                    int n = Math.Min(400, Math.Max(4, (int)(texels / 8f)));
                    sum.TryGetValue(c, out var z);
                    for (int k = 1; k <= n; k++)
                    {
                        float r1 = k * 0.7548777f % 1f, r2 = k * 0.5698403f % 1f;
                        if (r1 + r2 > 1f) { r1 = 1f - r1; r2 = 1f - r2; }
                        float b0 = 1f - r1 - r2;
                        float u = u0.x * b0 + u1.x * r1 + u2.x * r2, v = u0.y * b0 + u1.y * r1 + u2.y * r2;
                        int x = Math.Min(map.w - 1, Math.Max(0, (int)(u * map.w))), y = Math.Min(map.h - 1, Math.Max(0, (int)(v * map.h)));
                        byte al = map.a[y * map.w + x];
                        if (al > 20) { z.covered++; if (al > 225) z.opaque++; }
                    }
                    sum[c] = z;
                }
            }
            foreach (var (c, z) in sum) result[c] = z.covered >= 6 ? (float)z.opaque / z.covered : 1f;
            return result;
        }

        /// <summary>How solid the asked pieces of a mesh are, measured once each (kept with the mesh's pieces).</summary>
        /// <summary>Textures read back from the GPU still allowed in this cull: each costs tens of milliseconds, and
        /// a new row of maps brings dozens. The rest wait for the next frames' culls.</summary>
        private const int AlphaReadsPerCull = 2;
        private static int _alphaReadsLeft;
        private static bool _cullAgain;

        /// <returns>False when a texture it needed had to wait: nothing was measured, ask again later.</returns>
        private static bool MeasureAlpha(MeshPieces p, Renderer rend, Vector2[] uv, HashSet<int> wanted)
        {
            if (wanted.Count == 0) return true;
            if (rend == null || uv == null || uv.Length != p.VertexCount) { foreach (int c in wanted) p.Alpha[c] = 1f; return true; }
            var mats = rend.sharedMaterials;
            var needed = new HashSet<int>();
            for (int s = 0; s + 1 < p.SubStart.Length && s < mats.Length; s++)
            {
                var mat = mats[s];
                if (mat == null || !mat.HasProperty("_MainTex")) continue;
                var tex = mat.mainTexture;
                if (tex != null && !AlphaOf.ContainsKey(tex.GetInstanceID())) needed.Add(tex.GetInstanceID());
            }
            // The first layer of a cull always goes, however many it needs, or a layer with more would never fit.
            if (needed.Count > _alphaReadsLeft && _alphaReadsLeft < AlphaReadsPerCull) { _cullAgain = true; return false; }
            _alphaReadsLeft = Math.Max(0, _alphaReadsLeft - needed.Count);
            var total = new Dictionary<int, int>();
            foreach (int c in wanted) p.Alpha[c] = 1f;
            var sum = new Dictionary<int, (int opaque, int covered)>();
            for (int s = 0; s + 1 < p.SubStart.Length; s++)
            {
                (int w, int h, byte[] a) map = default;
                bool loaded = false;
                for (int i = p.SubStart[s]; i + 2 < p.SubStart[s + 1]; i += 3)
                {
                    int c = p.Comp[p.Tris[i]];
                    if (!wanted.Contains(c)) continue;
                    if (!loaded)
                    {
                        loaded = true;
                        var mat = s < mats.Length ? mats[s] : null;
                        if (mat != null && mat.HasProperty("_MainTex")) map = AlphaMap(mat.mainTexture);
                    }
                    if (map.a == null) continue;
                    Vector2 u0 = uv[p.Tris[i]], u1 = uv[p.Tris[i + 1]], u2 = uv[p.Tris[i + 2]];
                    float texels = Math.Abs((u1.x - u0.x) * (u2.y - u0.y) - (u1.y - u0.y) * (u2.x - u0.x)) / 2f * map.w * map.h;
                    int n = Math.Min(400, Math.Max(4, (int)(texels / 8f)));
                    sum.TryGetValue(c, out var z);
                    total.TryGetValue(c, out int all);
                    total[c] = all + n;
                    for (int k = 1; k <= n; k++)
                    {
                        float r1 = k * 0.7548777f % 1f, r2 = k * 0.5698403f % 1f;
                        if (r1 + r2 > 1f) { r1 = 1f - r1; r2 = 1f - r2; }
                        float b0 = 1f - r1 - r2;
                        float u = u0.x * b0 + u1.x * r1 + u2.x * r2, v = u0.y * b0 + u1.y * r1 + u2.y * r2;
                        int x = Math.Min(map.w - 1, Math.Max(0, (int)(u * map.w))), y = Math.Min(map.h - 1, Math.Max(0, (int)(v * map.h)));
                        byte al = map.a[y * map.w + x];
                        if (al > 20) { z.covered++; if (al > 225) z.opaque++; }
                    }
                    sum[c] = z;
                }
            }
            foreach (var (c, z) in sum)
            {
                p.Alpha[c] = z.covered >= 6 ? (float)z.opaque / z.covered : 1f;
                p.Cover[c] = total.TryGetValue(c, out int all) && all > 0 ? (float)z.covered / all : 1f;
            }
            return true;
        }

        /// <summary>Does the piece reach into another drawn map's own rectangle?</summary>
        private static bool ReachesOther((float x0, float y0, float x1, float y1) b, List<Box> rects, int own)
        {
            for (int j = 0; j < rects.Count; j++)
            {
                if (j == own) continue;
                var rc = rects[j];
                float w = Math.Min(b.x1, rc.xMax) - Math.Max(b.x0, rc.xMin), h = Math.Min(b.y1, rc.yMax) - Math.Max(b.y0, rc.yMin);
                if (w > 8f && h > 8f) return true;
            }
            return false;
        }
    }
}
