using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Where no map is drawn (past an island's shore: Moon's beaches, Turtle Beach), the hole showed the map's own clear
    /// colour (a muddy green on Moon), the painted margins of the maps around it, each ending in a straight line, and
    /// tiles of a neighbour's ground the clip gave the hole to: rectangles of sea and sand. Wakfu draws nothing there
    /// either, only its world's colour and a background layer behind (wakfu_engine_study.md, section 5). Here every
    /// empty square next to the drawn maps gets a veil of the current map's dominant rim colour (its sea, its sky) over
    /// the ground and the margins, under the decor and the actors, and the veil runs a band into each drawn neighbour
    /// fading to nothing, so a shore that reaches its map's edge thins into the sea instead of stopping in a line.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _veil = true;
        internal static float _veilBand = 120f;
        internal static int _veilOrder = -995;            // over the ground (-1000) and the backdrops, under the decor rows
        private sealed class Veil { public GameObject Go; public Transform T; public Mesh Mesh; public List<(Transform t, Vector3 off)> Anchors; }
        private static readonly List<Veil> Veils = new List<Veil>();
        private static Material _veilMat;
        private static Texture2D _veilTex;
        private static GameObject _veilRoot;
        private static Color _veilColour = Color.clear;
        private static long _veilColourFor; private static IntPtr _veilColourTex;
        public static string VeilNote = "none";
        internal static bool _veilTrace = false;
        private static void VeilStep(string what) { if (_veilTrace) MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} veil {what}"); }
        private static string _veilSignature;

        /// <summary>After a cull: the empty squares around the drawn maps get their veils anew.</summary>
        private static void VeilCullEnd(List<(MapRenderer r, Vector3 origin, bool centre)> maps)
        {
            if (!_veil || _mode == 0 || _indoor || maps.Count < 2) { ClearVeils(); _veilSignature = null; VeilNote = "off"; return; }
            var main = maps[0];
            VeilStep("colour");
            if (!VeilColour(main.r)) { ClearVeils(); _veilSignature = null; VeilNote = "no colour"; return; }
            VeilStep("material");
            if (!VeilMaterial(main.r)) { ClearVeils(); _veilSignature = null; VeilNote = "no material"; return; }
            var home = OwnRect(main.origin);
            const float W = 1204f, H = 860f;
            var drawn = new HashSet<(int, int)>();
            foreach (var m in maps)
            {
                var b = OwnRect(m.origin);
                drawn.Add(((int)Math.Round((b.xMin - home.xMin) / W), (int)Math.Round((b.yMin - home.yMin) / H)));
            }
            // A cull cut short runs again the next frames with the same maps: the veils it made stand.
            string sig = $"{main.r.dfkf}|{string.Join(";", drawn.OrderBy(c => c.Item1).ThenBy(c => c.Item2))}|{_veilColour}|{_veilBand}|{_veilOrder}";
            if (sig == _veilSignature && Veils.Count > 0 && Veils.All(v => Alive(v.Go))) return;
            VeilStep("clear");
            ClearVeils();
            _veilSignature = sig;
            int x0 = drawn.Min(c => c.Item1) - 1, x1 = drawn.Max(c => c.Item1) + 1, y0 = drawn.Min(c => c.Item2) - 1, y1 = drawn.Max(c => c.Item2) + 1;
            // Anchors: the drawn maps' objects, nearest first; the veils follow the first one alive (a hop destroys the
            // client's own map, never every neighbour).
            var anchors = maps.Where(m => Alive(m.r) && Alive(m.r.gameObject)).Select(m => (t: m.r.gameObject.transform, at: PositionOf(m.r.gameObject.transform))).ToList();
            int made = 0;
            for (int gx = x0; gx <= x1; gx++)
                for (int gy = y0; gy <= y1; gy++)
                {
                    if (drawn.Contains((gx, gy))) continue;
                    // Only where the world has no map: a square whose map is still loading (walking on through Astrub)
                    // is the world going on, not a sea.
                    if (!WorldHole(main.r.dfkf, (gx, gy))) continue;
                    float bl = drawn.Contains((gx - 1, gy)) ? _veilBand : 0f, br = drawn.Contains((gx + 1, gy)) ? _veilBand : 0f;
                    float bb = drawn.Contains((gx, gy - 1)) ? _veilBand : 0f, bt = drawn.Contains((gx, gy + 1)) ? _veilBand : 0f;
                    float cx0 = home.xMin + gx * W, cy0 = home.yMin + gy * H, cx1 = cx0 + W, cy1 = cy0 + H;
                    var xs = new List<float> { cx0 - bl, cx0, cx1, cx1 + br }.Distinct().ToArray();
                    var ys = new List<float> { cy0 - bb, cy0, cy1, cy1 + bt }.Distinct().ToArray();
                    var P = new Vector3[xs.Length * ys.Length]; var C = new Color[P.Length]; var U = new Vector2[P.Length];
                    var centre = new Vector3((cx0 + cx1) / 2, (cy0 + cy1) / 2, 0f);
                    for (int yi = 0; yi < ys.Length; yi++)
                        for (int xi = 0; xi < xs.Length; xi++)
                        {
                            int v = yi * xs.Length + xi;
                            float x = xs[xi], y = ys[yi];
                            bool inside = x >= cx0 - 0.5f && x <= cx1 + 0.5f && y >= cy0 - 0.5f && y <= cy1 + 0.5f;
                            P[v] = new Vector3(x - centre.x, y - centre.y, 0f);
                            var c = _veilColour; c.a = inside ? 1f : 0f; C[v] = c;
                            U[v] = new Vector2(0.5f, 0.5f);
                        }
                    var I = new List<int>();
                    for (int yi = 0; yi + 1 < ys.Length; yi++)
                        for (int xi = 0; xi + 1 < xs.Length; xi++)
                        {
                            int v = yi * xs.Length + xi, w = v + xs.Length;
                            I.Add(v); I.Add(w); I.Add(v + 1); I.Add(v + 1); I.Add(w); I.Add(w + 1);
                        }
                    VeilStep($"mesh {gx},{gy}: {xs.Length}x{ys.Length} vertices, {I.Count} indices");
                    if (_veilRoot == null) _veilRoot = new GameObject("OpenWorld Veils");
                    var go = new GameObject("OpenWorld veil") { layer = main.r.gameObject.layer };
                    go.transform.SetParent(_veilRoot.transform, false);
                    var mesh = new Mesh { name = "OpenWorld veil" };
                    mesh.vertices = P; mesh.colors = C; mesh.uv = U;
                    try { mesh.SetIndices(I.ToArray(), MeshTopology.Triangles, 0); } catch (NotSupportedException) { mesh.SetTriangles(I.ToArray(), 0); }
                    try { mesh.RecalculateBounds(); } catch { }
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    VeilStep("renderer");
                    var rend = go.AddComponent<MeshRenderer>();
                    rend.shadowCastingMode = ShadowCastingMode.Off; rend.receiveShadows = false;
                    rend.sharedMaterial = _veilMat;
                    rend.sortingLayerID = _veilLayer;
                    rend.sortingOrder = _veilOrder;
                    go.transform.position = new Vector3(centre.x, centre.y, 0f);
                    var near = anchors.OrderBy(a => Vec.Sq(Vec.Xy(a.at), Vec.Xy(centre))).Take(3)
                                      .Select(a => (a.t, centre - a.at)).ToList();
                    Veils.Add(new Veil { Go = go, T = go.transform, Mesh = mesh, Anchors = near });
                    made++;
                }
            VeilStep("done");
            VeilNote = $"{made} veils, colour {_veilColour}, band {_veilBand}, order {_veilOrder}";
        }

        /// <summary>Every frame: the veils follow the maps (a step recentres every drawn map).</summary>
        private static void VeilTick()
        {
            foreach (var v in Veils)
            {
                if (!Alive(v.Go)) continue;
                Transform a = null; Vector3 off = default;
                foreach (var (t, o) in v.Anchors) if (Alive(t)) { a = t; off = o; break; }
                if (a == null) { if (ActiveSelfOf(v.Go)) v.Go.SetActive(false); continue; }
                var want = PositionOf(a) + off; want.z = 0f;
                var at = PositionOf(v.T);
                if (at.x != want.x || at.y != want.y) v.T.position = want;
            }
        }

        private static void ClearVeils()
        {
            foreach (var v in Veils)
            {
                if (Alive(v.Go)) UnityEngine.Object.Destroy(v.Go);
                if (Alive(v.Mesh)) UnityEngine.Object.Destroy(v.Mesh);
            }
            Veils.Clear();
        }

        private static int _veilLayer;

        private static readonly Dictionary<(long, int, int), bool> Holes = new Dictionary<(long, int, int), bool>();

        /// <summary>Whether no outdoor map of the centre's world map stands at the square <paramref name="c"/> squares
        /// from it (x east, y north): an island's sea, not a map still to load.</summary>
        private static bool WorldHole(long centre, (int x, int y) c)
        {
            if (Holes.TryGetValue((centre, c.x, c.y), out bool hole)) return hole;
            hole = false;
            try
            {
                var infos = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot;
                var at = infos.GetMapInformationById(centre);
                if (at != null)
                {
                    var coords = Il2CppCore.DataCenter.DataCenterModule.mapsCoordinatesDataRoot?.GetMapsCoordinateByCoords(at.posX + c.x, at.posY - c.y);
                    hole = true;
                    if (coords?.mapIds != null)
                        foreach (long id in coords.mapIds)
                        {
                            var info = infos.GetMapInformationById(id);
                            if (info != null && info.worldMap == at.worldMap && IsOutdoor(id) && !IsInstanceMap(id)) { hole = false; break; }
                        }
                }
            }
            catch { hole = false; }
            if (Holes.Count > 2000) Holes.Clear();
            Holes[(centre, c.x, c.y)] = hole;
            return hole;
        }

        /// <summary>A copy of the map's ground material drawing plain vertex colour, outside the clip.</summary>
        private static bool VeilMaterial(MapRenderer main)
        {
            if (Alive(_veilMat)) return true;
            MeshRenderer src = null;
            foreach (var b in Backdrops) if (Alive(b.Rend) && Alive(b.Rend.sharedMaterial)) { src = b.Rend; break; }
            if (src == null && main.dfkh != null)
                foreach (var r in main.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.gameObject.name.StartsWith("MergedBackground")) { src = r; break; }
            if (src == null) return false;
            var m = src.sharedMaterial;
            if (m == null) return false;
            VeilStep($"material from {src.gameObject.name}, shader {(m.shader != null ? m.shader.name : "-")}");
            if (_veilTex == null) { _veilTex = new Texture2D(4, 4); var w = new Color[16]; for (int i = 0; i < 16; i++) w[i] = Color.white; _veilTex.SetPixels(w); _veilTex.Apply(); }
            _veilMat = new Material(m) { name = "OpenWorld veil" };
            _veilMat.mainTexture = _veilTex;
            if (StencilTouched.TryGetValue(m.Pointer, out var was)) RestoreStencil(was, _veilMat);
            else if (_veilMat.HasProperty("_StencilComp")) _veilMat.SetFloat("_StencilComp", 8f);
            _veilLayer = src.sortingLayerID;
            return true;
        }

        /// <summary>The colour of the current map's picture where the void meets it: its rim's dominant colour.</summary>
        private static bool VeilColour(MapRenderer main)
        {
            if (_veilColourFor == main.dfkf && _veilColour.a > 0f && _veilColourTex == (_voidTexture == null ? IntPtr.Zero : _voidTexture.Pointer)) return true;
            Color? c = null;
            if (_voidCandidateMap == main.dfkf && Alive(_voidTexture)) c = DominantRim(_voidTexture, _voidU0, _voidDu, _voidDv);
            if (!c.HasValue)
            {
                // No picture: the camera's own clear colour, as the client set it. The last map's colour stays until
                // this one has a picture only while that map is still drawn (a step along the shore); after a jump
                // elsewhere it was another island's sea.
                if (_veilColour.a > 0f && ByMap.TryGetValue(_veilColourFor, out var last) && Alive(last)) return true;
                c = _mainBackground;
                if (c.Value.r + c.Value.g + c.Value.b < 0.06f) return false;
            }
            _veilColour = c.Value; _veilColour.a = 1f;
            _veilColourFor = main.dfkf; _veilColourTex = _voidTexture == null ? IntPtr.Zero : _voidTexture.Pointer;
            if (Alive(_veilMat)) foreach (var v in Veils) if (Alive(v.Mesh)) { var cs = (Color[])v.Mesh.colors; for (int i = 0; i < cs.Length; i++) { float a = cs[i].a; cs[i] = _veilColour; cs[i].a = a; } v.Mesh.colors = cs; }
            return true;
        }

        /// <summary>The most common colour (8 levels a channel) on a texture region's rim, two samples deep of 16.</summary>
        private static Color? DominantRim(Texture tex, Vector2 u0, Vector2 du, Vector2 dv)
        {
            const int n = 16;
            var rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var was = RenderTexture.active;
            try
            {
                float sx = Math.Abs(du.x) > Math.Abs(du.y) ? du.x : du.y, sy = Math.Abs(dv.y) > Math.Abs(dv.x) ? dv.y : dv.x;
                VeilStep($"rim blit {tex.width}x{tex.height} scale {sx:0.000},{sy:0.000} offset {u0.x:0.000},{u0.y:0.000}");
                Graphics.Blit(tex, rt, new Vector2(sx, sy), u0);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, n, n), 0, 0);
                var px = (Color[])read.GetPixels();
                var groups = new Dictionary<int, (float r, float g, float b, float w, int count)>();
                for (int k = 0; k < px.Length; k++)
                {
                    int i = k % n, j = k / n;
                    if (i >= 2 && i < n - 2 && j >= 2 && j < n - 2) continue;
                    var c = px[k];
                    if (c.a < 0.5f) continue;
                    int key = (int)(c.r * 7.99f) * 64 + (int)(c.g * 7.99f) * 8 + (int)(c.b * 7.99f);
                    groups.TryGetValue(key, out var gsum);
                    groups[key] = (gsum.r + c.r, gsum.g + c.g, gsum.b + c.b, gsum.w + 1f, gsum.count + 1);
                }
                if (groups.Count == 0) return null;
                var best = groups.Values.OrderByDescending(gv => gv.count).First();
                return new Color(best.r / best.w, best.g / best.w, best.b / best.w, 1f);
            }
            catch { return null; }
            finally { RenderTexture.active = was; RenderTexture.ReleaseTemporary(rt); UnityEngine.Object.Destroy(read); }
        }
    }
}
