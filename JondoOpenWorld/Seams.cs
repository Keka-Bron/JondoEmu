using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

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
        // The maps kept, by how much they hold: past the budget the ones unused for longest go. They were all thrown
        // away past 512 pictures, which the fifteen to twenty-five maps drawn hold three times over: a layer ruled
        // again (a map placed next to it) found none of its pictures, asked the graphics card for them all again
        // and drew its lights and shades whole until they came (a pale veil and a dark box over the houses for
        // three frames, well after a map change), at the cost of the reads and of the memory thrown away each time.
        private static readonly Dictionary<int, int> AlphaUsed = new Dictionary<int, int>();
        private static long _alphaBytes;
        private const long AlphaBudget = 96L << 20;
        public static int AlphaEvicted;

        private static void KeepAlpha(int key, int w, int h, byte[] a)
        {
            if (AlphaOf.TryGetValue(key, out var old) && old.a != null) _alphaBytes -= old.a.Length;
            AlphaOf[key] = (w, h, a);
            AlphaUsed[key] = _frame;
            if (a != null) _alphaBytes += a.Length;
            if (_alphaBytes <= AlphaBudget) return;
            foreach (int k in AlphaUsed.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToList())
            {
                if (_alphaBytes <= AlphaBudget * 3 / 4) break;
                if (k == key) continue;
                if (AlphaOf.TryGetValue(k, out var gone) && gone.a != null) _alphaBytes -= gone.a.Length;
                AlphaOf.Remove(k); AlphaUsed.Remove(k); AlphaEvicted++;
            }
        }

        /// <summary>
        /// The texture's alpha at a quarter of its size, read back from the GPU once. The read is asked for and
        /// comes some frames later (ReadPixels waited for the GPU to finish the frame: tens of ms a texture); until
        /// then the texture has no map and the layer that needs it waits (AlphaTick runs the cull again).
        /// </summary>
        private static (int w, int h, byte[] a) AlphaMap(Texture tex)
        {
            if (tex == null) return default;
            int key = tex.GetInstanceID();
            if (AlphaOf.TryGetValue(key, out var m)) { AlphaUsed[key] = _frame; return m; }
            RequestAlpha(tex, key);
            return default;
        }

        private static readonly Dictionary<int, (AsyncGPUReadbackRequest req, RenderTexture rt, int w, int h, int at)> AlphaPending =
            new Dictionary<int, (AsyncGPUReadbackRequest, RenderTexture, int, int, int)>();
        public static int AlphaReadsAsked, AlphaReadsFailed, AlphaReadNotes;

        private static void RequestAlpha(Texture tex, int key)
        {
            if (AlphaPending.ContainsKey(key)) return;
            int w = Math.Max(1, tex.width / 4), h = Math.Max(1, tex.height / 4);
            RenderTexture rt = null;
            try
            {
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt);
                var req = AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32);
                AlphaPending[key] = (req, rt, w, h, _frame);
                AlphaReadsAsked++;
            }
            catch
            {
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                KeepAlpha(key, w, h, null);
                AlphaReadsFailed++;
            }
        }

        /// <summary>Each frame: takes in the reads that came, and has the cull run again for the layers that waited.</summary>
        internal static void AlphaTick()
        {
            if (AlphaPending.Count == 0) return;
            List<int> done = null;
            foreach (var (key, p) in AlphaPending)
            {
                var req = p.req;
                bool late = _frame - p.at > 300;
                if (!req.done && !late) continue;
                (done ??= new List<int>()).Add(key);
                byte[] alpha = null;
                try
                {
                    if (req.done && !req.hasError)
                    {
                        // Straight from the read's own buffer: NativeArray.ToArray made the whole picture again in
                        // the game's heap first.
                        var data = req.GetData<byte>(0);
                        IntPtr buf; unsafe { buf = (IntPtr)data.m_Buffer; }
                        int length = data.m_Length;
                        alpha = new byte[p.w * p.h];
                        if (buf != IntPtr.Zero && length >= alpha.Length * 4)
                            unsafe { byte* b = (byte*)buf; for (int i = 0; i < alpha.Length; i++) alpha[i] = b[i * 4 + 3]; }
                        else alpha = null;
                        if (alpha == null && AlphaReadNotes++ < 5) MelonLoader.MelonLogger.Msg($"[OpenWorld] alpha read: buffer {buf}, length {length}, wanted {p.w * p.h * 4}");
                    }
                    else if (AlphaReadNotes++ < 5) MelonLoader.MelonLogger.Msg($"[OpenWorld] alpha read: done {req.done}, error {req.hasError}, late {late}");
                }
                catch (Exception ex) { alpha = null; if (AlphaReadNotes++ < 5) MelonLoader.MelonLogger.Msg("[OpenWorld] alpha read: " + ex.Message); }
                if (alpha == null) AlphaReadsFailed++;
                KeepAlpha(key, p.w, p.h, alpha);
                RenderTexture.ReleaseTemporary(p.rt);
            }
            if (done == null) return;
            foreach (int key in done) AlphaPending.Remove(key);
            _cullAgain = true;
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
            try { uv = Managed(mesh.uv); } catch { return result; }
            if (uv == null || uv.Length != verts.Length) return result;
            var mats = WholeMaterials(rend);
            var sum = new Dictionary<int, (int opaque, int covered)>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int[] tri;
                try { tri = Managed(mesh.GetIndices(s)); }
                catch (NotSupportedException) { tri = Managed(mesh.GetTriangles(s)); }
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

        /// <summary>Set when the cull has to run again: a read it waited for came, or it ran out of time.</summary>
        private static bool _cullAgain;
        public static int AlphaWaits;            // layers ruled with pieces not measured yet (drawn whole until their textures were read)
        public static int AlphaMovedReads;       // measures taken on a mesh whose ranges had moved since it was read
        public static int AlphaMovedPieces;      // and the pieces found in another range than the one they were read in

        /// <summary>How solid the asked pieces of a mesh are, measured once each (kept with the mesh's pieces).</summary>
        /// <returns>False when a texture it needed had to wait: nothing was measured, ask again later.</returns>
        private static bool MeasureAlpha(MeshPieces p, Renderer rend, Vector2[] uv, HashSet<int> wanted)
        {
            if (wanted.Count == 0) return true;
            if (rend == null || uv == null || uv.Length != p.VertexCount) { foreach (int c in wanted) p.Alpha[c] = 1f; return true; }
            var mats = WholeMaterials(rend);
            var needed = new HashSet<int>();
            for (int s = 0; s < mats.Length; s++)       // every material of now: the ranges may have moved since the mesh was read
            {
                var mat = mats[s];
                if (mat == null || !mat.HasProperty("_MainTex")) continue;
                var tex = mat.mainTexture;
                if (tex != null && !AlphaOf.ContainsKey(tex.GetInstanceID())) needed.Add(tex.GetInstanceID());
            }
            // Textures not read yet are asked for; the layer waits for them (AlphaTick runs the cull again).
            if (needed.Count > 0)
            {
                for (int s = 0; s < mats.Length; s++)
                {
                    var mat = mats[s];
                    if (mat == null || !mat.HasProperty("_MainTex")) continue;
                    var tex = mat.mainTexture;
                    if (tex != null && needed.Contains(tex.GetInstanceID())) RequestAlpha(tex, tex.GetInstanceID());
                }
                return false;
            }
            var total = new Dictionary<int, int>();
            foreach (int c in wanted) p.Alpha[c] = 1f;
            var sum = new Dictionary<int, (int opaque, int covered)>();
            // The client moves the submesh ranges of the map it orders (a run of pieces is split where a character
            // stands between two of them), and gives each range its material again: a piece is no longer in the
            // submesh it was read in. Measured with that submesh's material of now, a house was sampled on another
            // piece's picture, came out faint, and was ruled as light: faded at its map's edge or hidden outright
            // (Astrub's bank gone after a teleport, a black hole in its shape). Each piece is measured with the
            // material of the range that holds its indices now.
            Mesh live = null;
            try
            {
                var lmf = rend.GetComponent<MeshFilter>();
                var lm = lmf != null ? lmf.sharedMesh : null;
                if (lm != null && p.IndexStart != null && !SameShape(p, lm)) { live = lm; AlphaMovedReads++; }
            }
            catch { }
            for (int s = 0; s + 1 < p.SubStart.Length; s++)
            {
                (int w, int h, byte[] a) map = default;
                int measured = -1;
                for (int i = p.SubStart[s]; i + 2 < p.SubStart[s + 1]; i += 3)
                {
                    int c = p.Comp[p.Tris[i]];
                    if (!wanted.Contains(c)) continue;
                    if (c != measured)
                    {
                        measured = c;
                        int slot = s;
                        if (live != null) try { slot = SlotHolding(live, p.IndexStart[s] + i - p.SubStart[s], s); } catch { slot = -1; }
                        if (slot != s) AlphaMovedPieces++;
                        var mat = slot >= 0 && slot < mats.Length ? mats[slot] : null;
                        map = mat != null && mat.HasProperty("_MainTex") ? AlphaMap(mat.mainTexture) : default;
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
            if (_phantom)
            {
                var rc = _phantomRect;
                float w = Math.Min(b.x1, rc.xMax) - Math.Max(b.x0, rc.xMin), h = Math.Min(b.y1, rc.yMax) - Math.Max(b.y0, rc.yMin);
                if (w > 8f && h > 8f) return true;
            }
            return false;
        }
    }
}
