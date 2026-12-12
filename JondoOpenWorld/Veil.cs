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
        public static string VeilNote = "none", VeilPiece = "";
        internal static bool _veilTrace = false;
        private static void VeilStep(string what) { if (_veilTrace) MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} veil {what}"); }
        private static string _veilSignature;

        /// <summary>After a cull: the empty squares around the drawn maps get their veils anew.</summary>
        private static void VeilCullEnd(List<(MapRenderer r, Vector3 origin, bool centre)> maps)
        {
            if (!_veil || _mode == 0 || _indoor || maps.Count < 2) { ClearVeils(); _veilSignature = null; VeilNote = "off"; return; }
            var main = maps[0];
            _veilMaps = maps;
            var home = OwnRect(main.origin);
            const float W = 1204f, H = 860f;
            var drawn = new HashSet<(int, int)>();
            foreach (var m in maps)
            {
                var b = OwnRect(m.origin);
                drawn.Add(((int)Math.Round((b.xMin - home.xMin) / W), (int)Math.Round((b.yMin - home.yMin) / H)));
            }
            // The holes next to the drawn maps, and the strips of drawn map along them (what the hole fades from).
            var strips = new List<Box>();
            bool anyHole = false;
            {
                int hx0 = drawn.Min(c => c.Item1) - 1, hx1 = drawn.Max(c => c.Item1) + 1, hy0 = drawn.Min(c => c.Item2) - 1, hy1 = drawn.Max(c => c.Item2) + 1;
                for (int gx = hx0; gx <= hx1; gx++)
                    for (int gy = hy0; gy <= hy1; gy++)
                    {
                        if (drawn.Contains((gx, gy)) || !(WorldHole(main.r.dfkf, (gx, gy)) || DrawnElsewhere(main.r.dfkf, (gx, gy), main.origin))) continue;
                        anyHole = true;
                        float cx0 = home.xMin + gx * W, cy0 = home.yMin + gy * H, cx1 = cx0 + W, cy1 = cy0 + H;
                        if (drawn.Contains((gx - 1, gy))) strips.Add(new Box(cx0 - ScreenStripFar, cy0, cx0 - ScreenStripNear, cy1));
                        if (drawn.Contains((gx + 1, gy))) strips.Add(new Box(cx1 + ScreenStripNear, cy0, cx1 + ScreenStripFar, cy1));
                        if (drawn.Contains((gx, gy - 1))) strips.Add(new Box(cx0, cy0 - ScreenStripFar, cx1, cy0 - ScreenStripNear));
                        if (drawn.Contains((gx, gy + 1))) strips.Add(new Box(cx0, cy1 + ScreenStripNear, cx1, cy1 + ScreenStripFar));
                    }
            }
            if (!anyHole) { ClearVeils(); _veilSignature = null; VeilNote = "no holes"; return; }
            VeilStep("colour");
            if (!VeilColour(main.r, strips)) { ClearVeils(); _veilSignature = null; VeilNote = _screenStage != 0 ? "reading the screen" : _screenWanted ? "the screen read waits" : "no colour"; return; }
            VeilStep("material");
            if (!VeilMaterial(main.r)) { ClearVeils(); _veilSignature = null; VeilNote = "no material"; return; }
            // A cull cut short runs again the next frames with the same maps: the veils it made stand.
            string sig = $"{main.r.dfkf}|{string.Join(";", drawn.OrderBy(c => c.Item1).ThenBy(c => c.Item2))}|{_veilColour}|{_veilColourPlain}|{_veilBand}|{_veilOrder}|{_veilWander}";
            if (sig == _veilSignature && Veils.Count > 0 && Veils.All(v => Alive(v.Go))) return;
            VeilStep("clear");
            ClearVeils();
            _veilSignature = sig;
            int x0 = drawn.Min(c => c.Item1) - 1, x1 = drawn.Max(c => c.Item1) + 1, y0 = drawn.Min(c => c.Item2) - 1, y1 = drawn.Max(c => c.Item2) + 1;
            // Anchors: the neighbours' objects, nearest first, and the client's own map renderer last; the veils follow
            // the first one alive (a hop destroys the client's own map, never every neighbour). The client draws the
            // map stepped onto in that same renderer, which stays where it is while the world moves by one map: a veil
            // that followed it stayed put until the next whole cull made the veils anew, and the hole south of the map
            // left became the map south of the new one, its ground under a sheet of sky colour for the frame the
            // handoff waits (Cania's walkways, 14418181 -> 14419205). The neighbours move with the world.
            var client = Main();
            var clientRoot = client != null && Alive(client) && Alive(client.gameObject) ? client.gameObject.transform : null;
            var anchors = maps.Where(m => Alive(m.r) && Alive(m.r.gameObject) && (client == null || m.r.Pointer != client.Pointer))
                              .Select(m => (t: m.r.gameObject.transform, at: PositionOf(m.r.gameObject.transform))).ToList();
            int made = 0;
            var worldOff = WorldOffset(main.r.dfkf, main.origin);
            for (int gx = x0; gx <= x1; gx++)
                for (int gy = y0; gy <= y1; gy++)
                {
                    if (drawn.Contains((gx, gy))) continue;
                    // Only where the world has no map: a square whose map is still loading (walking on through Astrub)
                    // is the world going on, not a sea.
                    if (!WorldHole(main.r.dfkf, (gx, gy))) continue;
                    // A band into every square of the world that has a map, drawn yet or not: the map walked off after
                    // a teleport is drawn by its ghost for a second (no map of the list), and the veil above it ended
                    // in a straight line along its edge until its copy came.
                    bool Stands(int x, int y) => drawn.Contains((x, y)) || !WorldHole(main.r.dfkf, (x, y));
                    float bl = Stands(gx - 1, gy) ? _veilBand : 0f, br = Stands(gx + 1, gy) ? _veilBand : 0f;
                    float bb = Stands(gx, gy - 1) ? _veilBand : 0f, bt = Stands(gx, gy + 1) ? _veilBand : 0f;
                    float cx0 = home.xMin + gx * W, cy0 = home.yMin + gy * H, cx1 = cx0 + W, cy1 = cy0 + H;
                    var centre = new Vector3((cx0 + cx1) / 2, (cy0 + cy1) / 2, 0f);
                    var PL = new List<Vector3>(); var CL = new List<Color>(); var I = new List<int>();
                    int Vert(float x, float y, float alpha)
                    {
                        PL.Add(new Vector3(x - centre.x, y - centre.y, 0f));
                        var c = _veilColour; c.a = Mathf.Clamp01(alpha); CL.Add(c);
                        return PL.Count - 1;
                    }
                    void Tri(int a, int b, int c)
                    {
                        // Clockwise, Unity's front face, whichever way the strip runs.
                        var pa = PL[a]; var pb = PL[b]; var pc = PL[c];
                        if ((pb.x - pa.x) * (pc.y - pa.y) - (pb.y - pa.y) * (pc.x - pa.x) > 0f) { int t = b; b = c; c = t; }
                        I.Add(a); I.Add(b); I.Add(c);
                    }
                    int q0 = Vert(cx0, cy0, 1f), q1 = Vert(cx1, cy0, 1f), q2 = Vert(cx0, cy1, 1f), q3 = Vert(cx1, cy1, 1f);
                    Tri(q0, q2, q1); Tri(q1, q2, q3);
                    // A band into each drawn neighbour: solid sea pushed in by a wandering amount, then a fade of a
                    // wandering depth, so the shore that ends at the map's frame thins out along a ragged line.
                    // The wander follows world coordinates: the same edge looks the same from every map.
                    void Strip(bool alongY, float edge, float into, float s0, float s1, float ext0, float ext1)
                    {
                        float a = s0 - ext0, b = s1 + ext1;
                        int n = Math.Max(2, (int)Math.Ceiling((b - a) / VeilStep_));
                        float off = alongY ? worldOff.y : worldOff.x, seed = (edge + (alongY ? worldOff.x : worldOff.y)) * 0.0037f;
                        int pe = -1, pp = -1, pi = -1;
                        for (int k = 0; k <= n; k++)
                        {
                            float t = a + (b - a) * k / n, w = t + off;
                            float alpha = t < s0 && ext0 > 0f ? (t - a) / ext0 : t > s1 && ext1 > 0f ? (b - t) / ext1 : 1f;
                            float push = _veilBand * _veilWander * Wander(w, seed), depth = _veilBand * (0.55f + 0.9f * Wander(w, seed + 5.3f));
                            float e0 = edge, e1 = edge + into * push, e2 = edge + into * (push + depth);
                            int ve = alongY ? Vert(e0, t, alpha) : Vert(t, e0, alpha);
                            int vp = alongY ? Vert(e1, t, alpha) : Vert(t, e1, alpha);
                            int vi = alongY ? Vert(e2, t, 0f) : Vert(t, e2, 0f);
                            if (k > 0) { Tri(pe, pp, ve); Tri(ve, pp, vp); Tri(pp, pi, vp); Tri(vp, pi, vi); }
                            pe = ve; pp = vp; pi = vi;
                        }
                    }
                    if (bl > 0f) Strip(true, cx0, -1f, cy0, cy1, bb, bt);
                    if (br > 0f) Strip(true, cx1, 1f, cy0, cy1, bb, bt);
                    if (bb > 0f) Strip(false, cy0, -1f, cx0, cx1, bl, br);
                    if (bt > 0f) Strip(false, cy1, 1f, cx0, cx1, bl, br);
                    var P = PL.ToArray(); var C = CL.ToArray(); var U = new Vector2[P.Length];
                    for (int k = 0; k < U.Length; k++) U[k] = new Vector2(0.5f, 0.5f);
                    VeilStep($"mesh {gx},{gy}: {P.Length} vertices, {I.Count} indices");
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
                    rend.sharedMaterial = _veilColourPlain && Alive(_veilPlainMat) ? _veilPlainMat : _veilMat;
                    rend.sortingLayerID = _veilLayer;
                    rend.sortingOrder = _veilOrder;
                    go.transform.position = new Vector3(centre.x, centre.y, 0f);
                    var near = anchors.OrderBy(a => Vec.Sq(Vec.Xy(a.at), Vec.Xy(centre))).Take(3)
                                      .Select(a => (a.t, centre - a.at)).ToList();
                    if (clientRoot != null) near.Add((clientRoot, centre - PositionOf(clientRoot)));
                    Veils.Add(new Veil { Go = go, T = go.transform, Mesh = mesh, Anchors = near });
                    made++;
                }
            VeilStep("done");
            VeilNote = $"{made} veils, colour {_veilColour}, band {_veilBand}, order {_veilOrder}, {(_veilColourPlain ? "as shown" : "the map's picture, " + VeilPiece)}";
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
        internal static bool _veilScreen = true;
        internal static bool _veilPlain = true;

        private static Shader PlainSpriteShader()
        {
            if (!_veilPlain) return null;
            var sh = Shader.Find("Sprites/Default");
            if (sh != null) return sh;
            foreach (var sr in UnityEngine.Object.FindObjectsOfType<SpriteRenderer>(true))
            {
                var m = sr.sharedMaterial;
                if (m != null && m.shader != null && m.shader.name == "Sprites/Default") return m.shader;
            }
            return null;
        }
        private const float ScreenStripNear = 24f, ScreenStripFar = 260f;
        internal static float _veilWander = 0.4f;       // how far the solid veil wanders into the drawn map, in bands
        private const float VeilStep_ = 36f;            // the bands' vertex spacing along an edge

        /// <summary>A smooth value in 0..1 along a line (three sines), the same for the same world position.</summary>
        private static float Wander(float w, float seed) =>
            0.5f + 0.5f * (0.55f * (float)Math.Sin(w * 0.0113f + seed) + 0.3f * (float)Math.Sin(w * 0.0291f + seed * 1.7f) + 0.15f * (float)Math.Sin(w * 0.0667f + seed * 2.3f));

        /// <summary>What turns scene coordinates into world-map ones (cells of 1204 x 860, y north) for the current map.</summary>
        private static Vector2 WorldOffset(long mapId, Vector3 origin)
        {
            try
            {
                var at = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(mapId);
                if (at != null) return new Vector2(at.posX * 1204f - origin.x, -at.posY * 860f - origin.y);
            }
            catch { }
            return new Vector2(-origin.x, -origin.y);
        }

        // The colour of what the drawn maps show next to a hole, read back from the screen (no picture, a black
        // clear colour): asked for once per map, it comes some frames later and the veils are made then.
        private static bool _veilColourPlain;           // the colour is as shown on screen: the plain material draws it
        private static Material _veilPlainMat;
        private static readonly Dictionary<long, Color> ScreenColours = new Dictionary<long, Color>();
        // What the whole view showed, read while no strip along a hole was in view (right after a jump): the veils take
        // it until the strips come into view and are read. Before, the hole of a map reached by a jump had no veil at
        // all until then, and showed black for the frames the read took (the Sanctuary's looped maps, walking east).
        private static readonly Dictionary<long, Color> ProvisionalColours = new Dictionary<long, Color>();
        private static bool _screenProvisional, _veilColourProvisional;
        private static List<(MapRenderer r, Vector3 origin, bool centre)> _veilMaps;
        private static long _screenFor; private static int _screenStage, _screenFrame;
        private static RenderTexture _screenBig, _screenSmall;
        private static AsyncGPUReadbackRequest _screenReq;
        private static Vector2 _screenCam; private static float _screenHalfW, _screenHalfH;
        private static List<Box> _screenStrips;
        internal static bool _screenFlip = false;       // the read starts at the bottom row, as Unity textures do
        public static string ScreenNote = "none";

        // A read was taken whenever the cull first wanted a colour, and kept for the session even when it saw nothing:
        // right after a jump, with the camera still on the client's own frame of the map, no strip was on screen and
        // the map's holes went without a veil until the client was started again. It is now taken once no handoff
        // waits, some frames after a step, with a strip on screen; a read that sees no pixel is taken again later.
        private static bool _screenWanted;
        private static int _screenRetryAt;
        private static readonly Dictionary<long, int> ScreenTries = new Dictionary<long, int>();
        private const int ScreenTriesMost = 3;

        private static void AskScreenColour(MapRenderer main, List<Box> strips)
        {
            if (_screenStage != 0 || strips.Count == 0) return;
            var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic && c.isActiveAndEnabled);
            if (cam == null) return;
            if (_handoffId != 0 || HeldLayers.Count > 0 || _frame - _recentredFrame < 30 || _frame < _screenRetryAt) { _screenWanted = true; return; }
            var cp = cam.transform.position;
            float hw = cam.orthographicSize * cam.aspect, hh = cam.orthographicSize;
            bool provisional = false;
            if (!strips.Any(st => st.xMax > cp.x - hw && st.xMin < cp.x + hw && st.yMax > cp.y - hh && st.yMin < cp.y + hh))
            {
                _screenWanted = true; _screenRetryAt = _frame + 30;
                if (ProvisionalColours.ContainsKey(main.dfkf)) return;
                strips = new List<Box> { new Box(cp.x - hw, cp.y - hh, cp.x + hw, cp.y + hh) };
                provisional = true;
            }
            _screenWanted = false;
            try
            {
                // The world camera alone, drawn into a texture: a capture of the screen held the interface too, and
                // where a strip ran under a panel (the followed quests, top right) the veil took the panel's navy.
                _screenBig = RenderTexture.GetTemporary(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
                var was = cam.targetTexture;
                cam.targetTexture = _screenBig;
                try { cam.Render(); } finally { cam.targetTexture = was; }
            }
            catch (Exception ex) { ScreenNote = "capture: " + ex.Message; if (_screenBig != null) RenderTexture.ReleaseTemporary(_screenBig); _screenBig = null; return; }
            var p = cam.transform.position;
            _screenCam = new Vector2(p.x, p.y); _screenHalfH = cam.orthographicSize; _screenHalfW = cam.orthographicSize * cam.aspect;
            _screenFor = main.dfkf; _screenStrips = strips; _screenStage = 1; _screenFrame = _frame; _screenProvisional = provisional;
            VeilStep($"screen asked for {main.dfkf}, {strips.Count} strips");
        }

        private static void ScreenColourTick()
        {
            if (_screenStage == 0)
            {
                if (_screenWanted && _frame >= _screenRetryAt && _frame % 15 == 0) { _screenWanted = false; VeilsAgain(Main()); }
                return;
            }
            if (_screenStage == 1)
            {
                if (_frame == _screenFrame) return;          // the capture is made at the end of its frame
                try
                {
                    _screenSmall = RenderTexture.GetTemporary(Math.Max(8, Screen.width / 8), Math.Max(8, Screen.height / 8), 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(_screenBig, _screenSmall);
                    _screenReq = AsyncGPUReadback.Request(_screenSmall, 0, TextureFormat.RGBA32);
                    _screenStage = 2;
                }
                catch (Exception ex) { ScreenNote = "blit: " + ex.Message; EndScreen(); }
                finally { if (_screenBig != null) { RenderTexture.ReleaseTemporary(_screenBig); _screenBig = null; } }
                return;
            }
            if (!_screenReq.done && _frame - _screenFrame < 300) return;
            Color? found = null;
            try
            {
                if (_screenReq.done && !_screenReq.hasError)
                {
                    int w = _screenSmall.width, h = _screenSmall.height;
                    var data = _screenReq.GetData<byte>(0);
                    IntPtr buf; unsafe { buf = (IntPtr)data.m_Buffer; }
                    if (buf != IntPtr.Zero && data.m_Length >= w * h * 4)
                    {
                        var groups = new Dictionary<int, (float r, float g, float b, int n)>();
                        int seen = 0;
                        unsafe
                        {
                            byte* px = (byte*)buf;
                            foreach (var st in _screenStrips)
                            {
                                int x0 = (int)((st.xMin - _screenCam.x + _screenHalfW) / (2 * _screenHalfW) * w), x1 = (int)((st.xMax - _screenCam.x + _screenHalfW) / (2 * _screenHalfW) * w);
                                int y0 = (int)((st.yMin - _screenCam.y + _screenHalfH) / (2 * _screenHalfH) * h), y1 = (int)((st.yMax - _screenCam.y + _screenHalfH) / (2 * _screenHalfH) * h);
                                for (int y = Math.Max(0, y0); y < Math.Min(h, y1); y++)
                                    for (int x = Math.Max(0, x0); x < Math.Min(w, x1); x++)
                                    {
                                        int row = _screenFlip ? h - 1 - y : y;
                                        byte* q = px + (row * w + x) * 4;
                                        float r = q[0] / 255f, g = q[1] / 255f, b = q[2] / 255f;
                                        if (r + g + b < 0.06f) continue;      // the hole itself, where a strip reaches it
                                        int key = (int)(r * 7.99f) * 64 + (int)(g * 7.99f) * 8 + (int)(b * 7.99f);
                                        groups.TryGetValue(key, out var gs);
                                        groups[key] = (gs.r + r, gs.g + g, gs.b + b, gs.n + 1);
                                        seen++;
                                    }
                            }
                        }
                        if (groups.Count > 0)
                        {
                            var best = groups.Values.OrderByDescending(v => v.n).First();
                            found = new Color(best.r / best.n, best.g / best.n, best.b / best.n, 1f);
                        }
                        ScreenNote = $"{_screenFor}: {seen} pixels, {(found.HasValue ? found.Value.ToString() : "none")}";
                    }
                    else ScreenNote = "empty read";
                }
                else ScreenNote = _screenReq.hasError ? "read failed" : "read late";
            }
            catch (Exception ex) { ScreenNote = "read: " + ex.Message; }
            VeilStep("screen " + ScreenNote);
            if (_screenProvisional)
            {
                if (found.HasValue) { if (ProvisionalColours.Count > 200) ProvisionalColours.Clear(); ProvisionalColours[_screenFor] = found.Value; }
            }
            else if (found.HasValue) { if (ScreenColours.Count > 200) ScreenColours.Clear(); ScreenColours[_screenFor] = found.Value; ScreenTries.Remove(_screenFor); }
            else
            {
                ScreenTries.TryGetValue(_screenFor, out int tries);
                if (++tries < ScreenTriesMost) { ScreenTries[_screenFor] = tries; _screenWanted = true; _screenRetryAt = _frame + 90; }
                else { ScreenTries.Remove(_screenFor); ScreenColours[_screenFor] = Color.clear; }    // the hole stays as it is
            }
            EndScreen();
            var main = Main();
            if (main != null && main.dfkf == _screenFor) VeilsAgain(main);
        }

        /// <summary>The veils of the last cull made again, once the colour they wait for is known or can be read.</summary>
        private static void VeilsAgain(MapRenderer main)
        {
            if (_veilMaps != null && main != null && _veilMaps.Count > 0 && Alive(_veilMaps[0].r) && _veilMaps[0].r.Pointer == main.Pointer)
                try { _veilSignature = null; VeilCullEnd(_veilMaps); } catch (Exception ex) { VeilNote = "failed: " + ex.Message; }
        }

        private static void EndScreen()
        {
            _screenStage = 0;
            if (_screenSmall != null) { RenderTexture.ReleaseTemporary(_screenSmall); _screenSmall = null; }
            if (_screenBig != null) { RenderTexture.ReleaseTemporary(_screenBig); _screenBig = null; }
        }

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

        /// <summary>
        /// Whether the maps of the centre's world map at the square <paramref name="c"/> all stand drawn at other squares:
        /// maps that loop (the Sanctuary's monochrome works) are drawn once, on the side nearer the player
        /// (World.cs, Discover), and the other side would show black with straight edges instead of a veil.
        /// </summary>
        private static bool DrawnElsewhere(long centre, (int x, int y) c, Vector3 mainOrigin)
        {
            try
            {
                var infos = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot;
                var at = infos.GetMapInformationById(centre);
                if (at == null) return false;
                var coords = Il2CppCore.DataCenter.DataCenterModule.mapsCoordinatesDataRoot?.GetMapsCoordinateByCoords(at.posX + c.x, at.posY - c.y);
                if (coords?.mapIds == null) return false;
                bool any = false;
                foreach (long id in coords.mapIds)
                {
                    var info = infos.GetMapInformationById(id);
                    if (info == null || info.worldMap != at.worldMap || !IsOutdoor(id) || IsInstanceMap(id)) continue;
                    if (id == centre || !Wanted.TryGetValue(id, out var o) || CellOf(o - mainOrigin) == c) return false;
                    any = true;
                }
                return any;
            }
            catch { return false; }
        }

        /// <summary>A copy of the map's ground material drawing plain vertex colour, outside the clip.</summary>
        private static bool VeilMaterial(MapRenderer main)
        {
            if (Alive(_veilMat) && (!_veilColourPlain || Alive(_veilPlainMat))) return true;
            if (Alive(_veilMat)) UnityEngine.Object.Destroy(_veilMat);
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
            // The map's picture colour goes through the ground's own shader, which shows it as the map's pictures are
            // shown. A colour read as shown (the clear colour, the screen) goes through a plain sprite shader: the
            // ground's brightens its vertex colour (0.40 showed at 0.80).
            _veilMat = new Material(m) { name = "OpenWorld veil" };
            _veilMat.mainTexture = _veilTex;
            if (StencilTouched.TryGetValue(m.Pointer, out var was)) RestoreStencil(was, _veilMat);
            else if (_veilMat.HasProperty("_StencilComp")) _veilMat.SetFloat("_StencilComp", 8f);
            var plain = PlainSpriteShader();
            if (plain != null) { _veilPlainMat = new Material(plain) { name = "OpenWorld veil (as shown)" }; _veilPlainMat.mainTexture = _veilTex; _veilPlainMat.renderQueue = m.renderQueue; }
            _veilLayer = src.sortingLayerID;
            return true;
        }

        /// <summary>The colour of the current map's picture where the void meets it: its rim's dominant colour; without
        /// a picture the clear colour the map set, or, when that is black, what the drawn maps show along the hole.</summary>
        private static bool VeilColour(MapRenderer main, List<Box> strips)
        {
            if (_veilColourFor == main.dfkf && _veilColour.a > 0f && !_veilColourProvisional && _veilColourTex == (_voidTexture == null ? IntPtr.Zero : _voidTexture.Pointer)) return true;
            bool provisional = false;
            Color? c = null;
            bool plain = false;
            if (_voidCandidateMap == main.dfkf && Alive(_voidTexture))
            {
                c = DominantRim(_voidTexture, _voidU0, _voidDu, _voidDv);
                // The veil's vertices carry the colour through the ground's shader, which doubles it over the veil's
                // white texture: the picture's texture colour times the colour its own piece carries shows as the
                // picture does. Taken as it was, the rim of a picture drawn at 0.5 (Astrub's coves) showed twice as
                // bright: a white sea next to the shore of a turquoise one.
                if (c.HasValue)
                {
                    var k = _voidPieceColour;
                    c = new Color(c.Value.r * k.r, c.Value.g * k.g, c.Value.b * k.b, 1f);
                    VeilPiece = $"piece colour {k.r:0.00},{k.g:0.00},{k.b:0.00}";
                }
            }
            if (!c.HasValue)
            {
                // No picture: the camera's own clear colour, as the client set it. The last map's colour stays until
                // this one has a picture only while that map is still drawn (a step along the shore); after a jump
                // elsewhere it was another island's sea.
                // The map walked off after a teleport is drawn by its ghost until its copy comes (no map of the list):
                // it counts as drawn. Without it the veils went for that second, and the empty squares round the map
                // showed the camera's black with straight edges (Cania's walkways, 14418181 -> 14419205).
                if (_veilColour.a > 0f && (_veilColourFor != main.dfkf || !_veilColourProvisional) && ((ByMap.TryGetValue(_veilColourFor, out var last) && Alive(last)) || (_ghost != null && _ghostId == _veilColourFor)))
                    return true;
                c = _mainBackground; plain = true;
                // A black clear colour (Sidimote's dead lands) never shows on the client's one-map screen: the hole
                // takes what the drawn maps show along it, read back from the screen once.
                if (c.Value.r + c.Value.g + c.Value.b < 0.06f)
                {
                    c = null;
                    if (_veilScreen)
                    {
                        if (ScreenColours.TryGetValue(main.dfkf, out var seen)) { if (seen.a > 0f) c = seen; }
                        else
                        {
                            AskScreenColour(main, strips);
                            if (ProvisionalColours.TryGetValue(main.dfkf, out var guess)) { c = guess; provisional = true; }
                        }
                    }
                }
                if (!c.HasValue) return false;
            }
            _veilColour = c.Value; _veilColour.a = 1f; _veilColourPlain = plain; _veilColourProvisional = provisional;
            _veilColourFor = main.dfkf; _veilColourTex = _voidTexture == null ? IntPtr.Zero : _voidTexture.Pointer;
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
                var px = Managed(read.GetPixels());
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
