using System;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// The border cells of two maps stand one cell apart (86 units): the character leaves from the last column of one
    /// map and is put on the first column of the next when the server's actor list comes. The client hides that jump
    /// behind its fade; here the world is continuous and the character popped forward a cell. The pop is turned into a
    /// short slide: the object is drawn from where it was, eased onto its cell over <see cref="_slideSeconds"/>.
    /// The client writes the object's position when it moves it; a frame it did not, the mod's last write is still
    /// there. Once the client moves it, the client's move goes on from wherever the object stands.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _slideArrival = true;
        internal static float _slideSeconds = 0.16f;
        internal static bool _slideCutOnWalk;          // console "fasthop ... cut": the client's first move ends the slide
        private static Transform _slideT;
        private static Vector2 _slidePrev, _slideOffset;
        private static Vector3 _slideBase, _slideWritten;
        private static float _slideStart = -1f, _slideLength = 0.16f;
        private static bool _slidePrevOk;
        public static int Slides, SlidesCut, SlideCalls, SlideErrors, SlideFollows;
        public static string SlideLastJump = "-", SlideError = "-";

        /// <summary>Every frame before the camera reads the player: notes a one-cell pop after a map change and eases it.</summary>
        private static void SlideTick(Transform pl)
        {
            if (StandInTick(pl)) { _slideStart = -1f; return; }
            if (!_slideArrival || _mode == 0) { _slidePrevOk = false; _slideStart = -1f; return; }
            // The client drops the character between the map change and the server's actor list and makes it again
            // on its cell: the last place it stood is kept meanwhile, so the new one slides from there.
            if (!Alive(pl)) { _slideStart = -1f; return; }
            var cur = PositionOf(pl);
            if (_slideStart >= 0f && _slideT != null && _slideT.Pointer == pl.Pointer)
            {
                // The client moved it since the last write (a walk step, written from the path's cells each frame):
                // the eased offset rides on the client's own place.
                if ((cur - _slideWritten).sqrMagnitude > 0.01f)
                {
                    if (_slideCutOnWalk) { _slideStart = -1f; SlidesCut++; _slidePrev = Vec.Xy(cur); return; }
                    _slideBase = cur; SlideFollows++;
                }
                float t = (Time.unscaledTime - _slideStart) / _slideLength;
                if (t >= 1f) { pl.position = _slideBase; _slideStart = -1f; _slidePrev = Vec.Xy(_slideBase); return; }
                float left = 1f - (float)System.Math.Sin(t * System.Math.PI / 2);        // the Wakfu camera's ease
                var at = _slideBase + new Vector3(_slideOffset.x * left, _slideOffset.y * left, 0f);
                pl.position = at; _slideWritten = at;
                _slidePrev = Vec.Xy(at);
                return;
            }
            var now = Vec.Xy(cur);
            SlideCalls++;
            if (!_slidePrevOk) SlideLastJump = $"t{_frame} no last place";
            if (_slidePrevOk && _frame - _recentredFrame < 120)
            {
                var jump = Vec.Sub(_slidePrev, now);
                float d2 = Vec.Sq(jump);
                if (d2 > 50f * 50f) SlideLastJump = $"t{_frame} jump {Math.Sqrt(d2):0} from {_slidePrev.x:0},{_slidePrev.y:0} to {now.x:0},{now.y:0}, {_frame - _recentredFrame} frames after the recentre";
                float least = _frame - _standLastHeld <= 2 ? 6f : 50f;   // after a stand-in any gap is the client's
                // After a stand-in the server may put the character a few cells from where the stand-in walked (the
                // cell across the border was not walkable; four cells past the corals of a Sufokian beach): it slides
                // there too, in half a second at most. Popped there, the camera lurched 46 pixels in one frame.
                float most = _frame - _standLastHeld <= 2 ? 520f : 140f;
                if (d2 > least * least && d2 < most * most)
                {
                    _slideT = pl; _slideOffset = jump; _slideBase = cur; _slideStart = Time.unscaledTime; Slides++;
                    _slideLength = Math.Min(0.6f, Math.Max(_slideSeconds, (float)Math.Sqrt(d2) / 600f));
                    var at = cur + new Vector3(jump.x, jump.y, 0f);
                    pl.position = at; _slideWritten = at; _slidePrev = jump + now;
                    if (_trace) TraceMain($"arrival slide of {System.Math.Sqrt(d2):0} units");
                    return;
                }
            }
            if (_slidePrevOk)
            {
                var step = Vec.Sub(now, _slidePrev);
                float s2 = Vec.Sq(step), dt = Time.unscaledDeltaTime;
                if (s2 > 0.09f && s2 < 15f * 15f && dt > 0.0005f) { _walkVel = Vec.Mul(step, 1f / dt); _walkVelFrame = _frame; }
            }
            _slidePrev = now; _slidePrevOk = true;
        }
    }
}

namespace JondoOpenWorld
{
    /// <summary>
    /// Between the map change and the server's actor list the client has no character object (about a third of a
    /// second; the fade hid it): the character blinked out at every border. At the request (jqk) the character stands
    /// on the border cell: a copy of it as it is drawn then stands in for it while it is missing, and goes once the
    /// client has made it again whole (which then slides from there, see SlideTick).
    /// The copy takes every part of the character: a mounted character is its mount with the rider as a child
    /// object, each with its own mesh, and a copy of the root alone showed half of it. The copy draws with pictures
    /// of its own: the client frees the character's when it drops it, and the copy went blank at the reset.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _standIn = true;
        internal static bool _standInEarly = true;        // shown at the request, the character hidden at once
        internal static bool _standOwnTextures = true;    // the copy draws with pictures of its own
        internal static bool _standWaitsWhole = true;     // the copy stays until the new character has all its parts
        internal static float _standGlideSeconds = 0f;     // the one cell's walk lasts at least this long (0: the walk's pace)
        private static Vector2 _walkVel, _standVel;
        private static int _walkVelFrame = -1000;
        private static float _standGlideLeft, _standSince;
        private static float _standMissing = 0.22f;        // how long the client leaves the character out, averaged
        private static GameObject _standGo;
        private static IntPtr _standOld;                   // the character the copy was taken from
        private static readonly System.Collections.Generic.List<UnityEngine.Object> StandOwned = new System.Collections.Generic.List<UnityEngine.Object>();
        private static readonly System.Collections.Generic.List<Renderer> StandHid = new System.Collections.Generic.List<Renderer>();
        private static int _standFor = -1000, _standParts, _standVerts, _standNewAt = -1;
        private static bool _standShown;
        public static int StandIns, StandInsShown, StandInsWaited, StandInsGivenUp;
        public static string StandInNote = "-";

        /// <summary>A picture of the copy's own: the client's is freed with the character.</summary>
        private static Texture StandTexture(Texture t, System.Collections.Generic.Dictionary<IntPtr, Texture> made)
        {
            if (made.TryGetValue(t.Pointer, out var copy)) return copy;
            copy = null;
            try
            {
                var t2 = t.TryCast<Texture2D>();
                if (t2 != null)
                {
                    var c = new Texture2D(t2.width, t2.height, t2.graphicsFormat, t2.mipmapCount,
                                          t2.mipmapCount > 1 ? UnityEngine.Experimental.Rendering.TextureCreationFlags.MipChain : UnityEngine.Experimental.Rendering.TextureCreationFlags.None)
                    { name = "openworld_standin_" + t2.name, filterMode = t2.filterMode, wrapMode = t2.wrapMode, anisoLevel = t2.anisoLevel };
                    Graphics.CopyTexture(t2, c);
                    copy = c;
                    StandOwned.Add(c);
                }
            }
            catch (Exception ex) { StandInNote = "texture: " + ex.Message; }
            return made[t.Pointer] = copy;
        }

        /// <summary>The parts of a character that are drawn now, and how many vertices they hold.</summary>
        private static (int parts, int verts) DrawnParts(Transform pl)
        {
            int parts = 0, verts = 0;
            foreach (var mr in pl.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (mr == null || !mr.enabled) continue;
                var mf = mr.GetComponent<MeshFilter>();
                var sm = mf != null ? mf.sharedMesh : null;
                if (sm == null) continue;
                int v = sm.vertexCount;
                if (v == 0) continue;
                parts++; verts += v;
            }
            return (parts, verts);
        }

        /// <summary>At the map change request: the character as it stands now, hidden until it is missing.</summary>
        private static void StandInSnapshot(Vector3 toward)
        {
            StandInClear();
            if (!_standIn || _mode == 0) return;
            long t0 = Clock();
            try
            {
                var pl = Player();
                if (!Alive(pl)) { StandInNote = "no character"; return; }
                _standGo = new GameObject("OpenWorld stand-in") { layer = pl.gameObject.layer };
                var rootT = _standGo.transform;
                rootT.position = pl.position;
                var textures = new System.Collections.Generic.Dictionary<IntPtr, Texture>();
                var olds = new System.Collections.Generic.List<Renderer>();
                int parts = 0, verts = 0, pictures = 0;
                foreach (var mr in pl.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (mr == null || !mr.enabled || mr.forceRenderingOff) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    var sm = mf != null ? mf.sharedMesh : null;
                    if (sm == null || sm.vertexCount == 0) continue;
                    var mesh = UnityEngine.Object.Instantiate(sm);
                    StandOwned.Add(mesh);
                    var src = (Material[])mr.sharedMaterials;
                    var mats = new Material[src.Length];
                    for (int i = 0; i < src.Length; i++)
                    {
                        if (src[i] == null) continue;
                        var m = new Material(src[i]);
                        m.renderQueue = src[i].renderQueue;
                        StandOwned.Add(m);
                        if (_standOwnTextures)
                            foreach (int prop in src[i].GetTexturePropertyNameIDs())
                            {
                                var tex = src[i].GetTexture(prop);
                                if (tex == null) continue;
                                var own = StandTexture(tex, textures);
                                if (own != null) m.SetTexture(prop, own);
                            }
                        mats[i] = m;
                    }
                    var go = new GameObject("part") { layer = mr.gameObject.layer };
                    var t = go.transform; var st = mr.transform;
                    t.SetParent(rootT, false);
                    t.position = st.position; t.rotation = st.rotation; t.localScale = st.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var rend = go.AddComponent<MeshRenderer>();
                    rend.sharedMaterials = mats;
                    rend.sortingLayerID = mr.sortingLayerID;
                    rend.sortingOrder = mr.sortingOrder;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    // The client's sprite shader takes the frame's place in its atlas (turned or not) from the renderer's
                    // property block: without it the copy was drawn lying on its side.
                    if (mr.HasPropertyBlock())
                    {
                        var block = new MaterialPropertyBlock();
                        mr.GetPropertyBlock(block);
                        rend.SetPropertyBlock(block);
                    }
                    olds.Add(mr);
                    parts++; verts += sm.vertexCount;
                }
                foreach (var own in textures.Values) if (own != null) pictures++;
                if (parts == 0) { StandInNote = "nothing drawn"; StandInClear(); return; }
                _standGo.SetActive(false);
                _standOld = pl.Pointer; _standParts = parts; _standVerts = verts; _standNewAt = -1;
                _standFor = _frame; _standSince = Time.unscaledTime; _standShown = false; StandIns++;
                // The server puts the character one cell into the next map: the stand-in walks there, toward that
                // map, at the walk's pace of the last frames (the client stops it on the border cell at the request).
                float speed = _frame - _walkVelFrame < 40 ? (float)Math.Sqrt(Vec.Sq(_walkVel)) : 0f;
                speed = speed < 100f ? 400f : Math.Min(speed, 700f);
                var dir = new Vector2(toward.x, toward.y);
                float len = (float)Math.Sqrt(Vec.Sq(dir));
                if (len > 1f && _standGlideSeconds >= 0f)
                {
                    dir = Vec.Mul(dir, 1f / len);
                    // The client gives the character back some 150 ms after the request: the stand-in walks on at
                    // the walk's pace and the new character slides the rest of the cell (SlideTick).
                    // The walk lasts as long as the character is usually missing (measured at each change), so the
                    // stand-in does not stand still on the arrival cell: a vertical cell (43 units) took 0.13 s and
                    // the character came back 0.12 s later. Never slower than about half the walk's pace.
                    float cell = Math.Abs(dir.x) >= Math.Abs(dir.y) ? 86f : 43f;
                    float lasts = _standGlideSeconds > 0f ? _standGlideSeconds : Mathf.Clamp(_standMissing, cell / speed, cell / (0.45f * speed));
                    _standGlideLeft = Math.Max(cell / speed, lasts);
                    _standVel = Vec.Mul(dir, cell / _standGlideLeft);
                }
                else { _standVel = default(Vector2); _standGlideLeft = 0f; }
                if (_standInEarly)
                {
                    _standGo.SetActive(true); _standShown = true; StandInsShown++;
                    foreach (var old in olds) { old.forceRenderingOff = true; StandHid.Add(old); }
                    if (_trace) TraceMain($"character stand-in shown at the request, walking on at {_standVel.x:0},{_standVel.y:0}");
                }
                StandInNote = $"made t{_frame}: {parts} parts, {verts} vertices, {pictures} pictures of its own, {MsSince(t0):0.0} ms";
                if (_trace) TraceMain("character stand-in " + StandInNote);
            }
            catch (Exception ex) { StandInNote = "failed: " + ex.Message; StandInClear(); }
            Spend("standin.take", t0);
        }

        /// <summary>Where the stand-in stands while it holds the character's place (the camera follows it).</summary>
        private static bool StandInPlace(out Vector2 at)
        {
            at = default(Vector2);
            if (!_standHolding || _standGo == null) return false;
            at = Vec.Xy(_standGo.transform.position);
            return true;
        }
        private static bool _standHolding;
        private static int _standLastHeld = -1000;

        /// <summary>True while the stand-in holds the character's place (the old one hidden or gone).</summary>
        private static bool StandInTick(Transform pl)
        {
            _standHolding = StandInHolds(pl);
            return _standHolding;
        }

        /// <summary>Every frame: shown while the character is missing, gone once it is back (or after four seconds).</summary>
        private static bool StandInHolds(Transform pl)
        {
            if (_standGo == null) return false;
            bool here = Alive(pl);
            // No recentre soon after the request: the server kept the character where it was (a refused change).
            if (_frame - _standFor > 600 || _mode == 0 || (_recentredFrame < _standFor && _frame - _standFor > 150)) { StandInClear(); return false; }
            if (!here && !_standShown) { _standGo.SetActive(true); _standShown = true; StandInsShown++; if (_trace) TraceMain("character stand-in shown"); }
            if (!_standShown) return false;
            // The old character, hidden at the request, until the client drops it; any other is the new one.
            bool old = here && pl.Pointer == _standOld;
            if (here && !old)
            {
                // The client builds the new character over some frames (the mount, then the rider and what it
                // wears): the copy stays, and the new one out of sight, until it has all the parts the old one had.
                var (parts, verts) = DrawnParts(pl);
                if (_standNewAt < 0)
                {
                    _standNewAt = _frame;
                    if (_trace) TraceMain($"the new character is there with {parts} parts, {verts} vertices (the old one had {_standParts}, {_standVerts})");
                }
                bool whole = parts >= _standParts && verts * 10 >= _standVerts * 6;
                bool tooLong = _frame - _standNewAt > 90;
                if (_standWaitsWhole && !whole && !tooLong)
                {
                    if (_frame == _standNewAt) StandInsWaited++;
                    foreach (var mr in pl.GetComponentsInChildren<MeshRenderer>(true))
                        if (mr != null && !mr.forceRenderingOff) { mr.forceRenderingOff = true; StandHid.Add(mr); }
                }
                else
                {
                    if (tooLong && !whole) StandInsGivenUp++;
                    float gone = Time.unscaledTime - _standSince;
                    if (gone > 0.05f && gone < 0.6f) _standMissing = Mathf.Lerp(_standMissing, gone, 0.3f);
                    if (_trace) TraceMain($"character stand-in goes, {_frame - _standFor} frames after the request, {_frame - _standNewAt} after the new character came ({parts} parts, {verts} vertices)");
                    StandInClear(); return false;
                }
            }
            if (_standGlideLeft > 0f)
            {
                float dt = Math.Min(Time.unscaledDeltaTime, _standGlideLeft);
                _standGlideLeft -= dt;
                _standGo.transform.position += new Vector3(_standVel.x * dt, _standVel.y * dt, 0f);
            }
            // The new character slides from where the stand-in is.
            _slidePrev = Vec.Xy(_standGo.transform.position); _slidePrevOk = true;
            _standLastHeld = _frame;
            return true;
        }

        private static void StandInShift(Vector3 shift)
        {
            if (_standGo != null) _standGo.transform.position -= shift;
        }

        private static void StandInClear()
        {
            if (_standGo != null) UnityEngine.Object.Destroy(_standGo);
            foreach (var o in StandOwned) if (o != null) UnityEngine.Object.Destroy(o);
            StandOwned.Clear();
            foreach (var r in StandHid) { try { if (Alive(r)) r.forceRenderingOff = false; } catch { } }
            StandHid.Clear();
            _standGo = null; _standShown = false; _standOld = IntPtr.Zero; _standNewAt = -1;
        }
    }
}
