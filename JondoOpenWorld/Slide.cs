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
        // Right after a stand-in that walked on, the client leaves the new character standing for a frame or two
        // (30-50 ms) before the walk goes on: the slide keeps the stand-in's walk going over it meanwhile.
        private static float _slideCoastUntil = -1f;
        internal static float _slideCoastMost = 0.25f;
        public static int SlideCoastFrames;
        internal static float _slideRate = 120f;       // most units/s the slide adds to the walk (220 still ran at 1.7 times the pace)
        internal static bool _slideCutOnWalk;          // console "fasthop ... cut": the client's first move ends the slide
        private static Transform _slideT;
        private static Vector2 _slidePrev, _slideOffset;
        private static Vector3 _slideBase, _slideWritten;
        private static float _slideStart = -1f, _slideLength = 0.16f;
        private static bool _slidePrevOk;
        public static int Slides, SlidesCut, SlideCalls, SlideErrors, SlideFollows;
        public static string SlideLastJump = "-", SlideError = "-";

        /// <summary>How long the ease of an offset lasts: _slideMost at most.</summary>
        private static float SlideLengthFor(Vector2 offset)
            => Math.Min(_slideMost, Math.Max(_slideSeconds, (float)Math.Sqrt(Vec.Sq(offset)) / ((1f - SlideBrake / 2f) * _slideRate)));
        // The longest slide: a stand-in that walks on leaves gaps of 100-140 units, which 0.6 s eased at 2-3 times
        // _slideRate.
        internal static float _slideMost = 1.2f;
        private const float SlideBrake = 0.25f;

        /// <summary>What is left of the offset at t (0..1): an even rate, then the last quarter easing out. The sine
        /// ease (the Wakfu camera's) is fastest at its start, pi/2 times the mean: right after a stand-in that walked on
        /// the character went at half the pace there.</summary>
        private static float SlideLeft(float t)
        {
            float even = 1f - SlideBrake, past = t - even;
            float done = t <= even ? t : even + past - past * past / (2f * SlideBrake);
            return 1f - done / (1f - SlideBrake / 2f);
        }

        /// <summary>Every frame before the camera reads the player: notes a one-cell pop after a map change and eases it.</summary>
        private static void SlideTick(Transform pl)
        {
            if (_standGo == null && _hopTo != 0 && _goal.HasValue && Alive(pl)) PoseRecord(pl);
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
                bool clientMoved = (cur - _slideWritten).sqrMagnitude > 0.01f;
                // Before its walk goes on the client writes the character's own cell every frame: only a change of
                // that place is a step (with the write alone the wait below ended on its first frame, every time).
                bool clientStepped = clientMoved && (cur - _slideBase).sqrMagnitude > 0.01f;
                // After a stand-in that walked on, until the client's first step (a quarter of a second at most):
                // the drawn character goes on at the stand-in's pace and the ease waits. Waiting with the character
                // standing showed as one slow frame (9 units in a 44 ms frame) or, ahead of it, a step back.
                if (_slideCoastUntil > 0f)
                {
                    if (clientStepped || Time.unscaledTime >= _slideCoastUntil)
                    {
                        _slideCoastUntil = -1f;
                        _slideLength = SlideLengthFor(_slideOffset);
                    }
                    else
                    {
                        float dt = Time.unscaledDeltaTime;
                        _slideOffset = Vec.Add(_slideOffset, Vec.Mul(_standVel, dt));
                        _slideStart = Time.unscaledTime; SlideCoastFrames++;
                    }
                }
                if (clientMoved)
                {
                    if (clientStepped) NoteWalkRestart();
                    if (_slideCutOnWalk && clientStepped) { _slideStart = -1f; SlidesCut++; _slidePrev = Vec.Xy(cur); return; }
                    _slideBase = cur; SlideFollows++;
                }
                float t = (Time.unscaledTime - _slideStart) / _slideLength;
                if (t >= 1f) { pl.position = _slideBase; _slideStart = -1f; _slidePrev = Vec.Xy(_slideBase); return; }
                float left = SlideLeft(t);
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
                    // Right after a stand-in the slide starts where the stand-in's next step would have put it: from
                    // its last place the character stood still for a frame.
                    // That step is this frame's: the stand-in's last one was of the frame before (9 units of a 31 ms
                    // frame put in a 79 ms one showed as a slow frame at the hand-over).
                    if (_frame - _standLastHeld <= 2)
                    {
                        float k = _standLastDt > 0.0005f ? Math.Min(4f, Time.unscaledDeltaTime / _standLastDt) : 1f;
                        jump = Vec.Add(jump, Vec.Mul(_standLastStep, k)); _standLastStep = default(Vector2);
                    }
                    _slideT = pl; _slideOffset = jump; _slideBase = cur; _slideStart = Time.unscaledTime; Slides++;
                    _slideCoastUntil = _frame - _standLastHeld <= 2 && _standGoesOn && Vec.Sq(_standVel) > 1f
                        ? Time.unscaledTime + _slideCoastMost : -1f;
                    // The eased offset comes on top of the walk: it is spread so that it adds at most _slideRate
                    // units/s (the ease's start is its fastest, pi/2 times the mean). At 0.16 s a 49-unit gap made
                    // the character run at three times its pace for four frames.
                    _slideLength = SlideLengthFor(jump);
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
                if (s2 < 15f * 15f && dt > 0.0005f)
                {
                    bool moved = s2 > 0.09f;
                    if (moved && _frame - _walkVelFrame > 40) _stepCount = 0;      // a new walk: the old frames do not count
                    if (moved || _frame - _walkVelFrame <= 3)
                    {
                        StepDist[_stepNext] = (float)Math.Sqrt(s2); StepDt[_stepNext] = dt;
                        _stepNext = (_stepNext + 1) % StepDist.Length; _stepCount++;
                    }
                    if (moved) { _walkVel = Vec.Mul(step, 1f / dt); _walkVelFrame = _frame; NoteWalkRestart(); }
                }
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
        // The stand-in's slowest pace, a share of the walk's: at 0.45 it fell 12-49 units behind the arrival cell, at
        // 0.7 the slide then ran 1.4 times the pace for half a second to make up the gap.
        internal static float _standSlowest = 1f;
        // From the stand-in's going to the new character's first step (the walk asked again, the client's path):
        // the stand-in's walk is timed to end then, not when the new character is shown.
        private static float _walkRestart = 0.08f, _standGoneAt = -1f;
        // The share of the pace the stand-in walks on at when the client gives the character back late (0: it stands).
        internal static float _standTail = 0.7f;
        private static Vector2 _standTailVel;
        private static float _standTailLeft;
        public static int StandTailFrames;
        internal static bool _standOvershoot = true;     // console "standpace ... 0" walks one cell only
        private static bool _standGoesOn;
        // The last frames of the walk, still ones included: the client does not move the character in every
        // frame, and the moving frames alone (twice the step) gave 740 units/s for a walk of ~470.
        private static readonly float[] StepDist = new float[16], StepDt = new float[16];
        private static int _stepCount, _stepNext;
        private static Vector2 _standLastStep;
        private static float _standLastDt;
        private static void NoteWalkRestart()
        {
            if (_standGoneAt < 0f) return;
            float gap = Time.unscaledTime - _standGoneAt;
            _standGoneAt = -1f;
            if (gap > 0f && gap < 0.5f) _walkRestart = Mathf.Lerp(_walkRestart, gap, 0.3f);
        }

        private static float WalkPace()
        {
            // The still frames at the end are the client waiting on the border cell before it asks the change
            // (4-5 frames northward): counted, they took the stand-in from 371 down to 290 units/s.
            int n = Math.Min(_stepCount, StepDist.Length), used = 0;
            float d = 0f, t = 0f;
            bool trailing = true;
            for (int k = 1; k <= n; k++)
            {
                int i = (_stepNext - k + StepDist.Length) % StepDist.Length;
                if (trailing && StepDist[i] <= 0.3f) continue;
                trailing = false;
                d += StepDist[i]; t += StepDt[i]; used++;
            }
            return used >= 4 && t > 0.01f ? d / t : (float)Math.Sqrt(Vec.Sq(_walkVel));
        }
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
                    var copyFilter = go.AddComponent<MeshFilter>();
                    copyFilter.sharedMesh = mesh;
                    PosePlayFor(mr, copyFilter);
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
                if (StandPlays.Count > 0) StandInsWalked++;
                _standGo.SetActive(false);
                _standOld = pl.Pointer; _standParts = parts; _standVerts = verts; _standNewAt = -1;
                _standFor = _frame; _standSince = Time.unscaledTime; _standShown = false; StandIns++;
                // The server puts the character one cell into the next map: the stand-in walks there, toward that
                // map, at the walk's pace of the last frames (the client stops it on the border cell at the request).
                // The pace is the walk's over its last frames: the step before the request is cut short (the client
                // stops the character on the border cell within that frame), and taken alone it gave 250-300 units/s
                // instead of ~470: the stand-in crawled and the new character then rushed to catch up.
                float speed = _frame - _walkVelFrame < 40 ? WalkPace() : 0f;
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
                    float want = _standMissing + _walkRestart;
                    // A walk that goes on past the arrival cell (a click into the neighbour): the stand-in keeps
                    // walking as long as the character is missing, past that cell if it must, never slower than
                    // _standSlowest of the pace; the new character then eases back into its own place without
                    // stepping back (SlideTick holds the ease until the client moves it). A vertical cell is only
                    // 43 units: walked at the pace the stand-in stood on it for 3-4 frames (93-155 ms).
                    _standGoesOn = _standOvershoot && _goal.HasValue && !_aim && _standGlideSeconds <= 0f;
                    if (_standGoesOn)
                    {
                        // Walking on until it goes (a cell and a half past the arrival cell at most) put it so far
                        // ahead that the new character then crawled at half the pace for 0.6 s.
                        float pace = Math.Max(_standSlowest * speed, cell / Math.Max(want, 0.05f));
                        float far = Math.Min(pace * want, cell + 86f);
                        _standGlideLeft = Math.Max(0.05f, far / pace);
                        _standVel = Vec.Mul(dir, pace);
                        // Should the character be missing longer, the stand-in walks on, slower, toward the click:
                        // a cell further at most, and 20 units short of the click.
                        var from = Vec.Xy(_standGo.transform.position);
                        var goal = Vec.Sub(Vec.Xy(_goal.Value), from);
                        float ahead = goal.x * dir.x + goal.y * dir.y;
                        _standTailLeft = Mathf.Clamp(ahead - far - 20f, 0f, cell);
                        _standTailVel = Vec.Mul(dir, pace * _standTail);
                    }
                    else
                    {
                        _standTailLeft = 0f;
                        float lasts = _standGlideSeconds > 0f ? _standGlideSeconds : Mathf.Clamp(want, cell / speed, cell / (_standSlowest * speed));
                        _standGlideLeft = Math.Max(cell / speed, lasts);
                        _standVel = Vec.Mul(dir, cell / _standGlideLeft);
                    }
                }
                else { _standVel = default(Vector2); _standGlideLeft = 0f; _standTailLeft = 0f; }
                if (_standInEarly)
                {
                    _standGo.SetActive(true); _standShown = true; StandInsShown++;
                    foreach (var old in olds) { old.forceRenderingOff = true; StandHid.Add(old); }
                    if (_trace) TraceMain($"character stand-in shown at the request, walking on at {_standVel.x:0},{_standVel.y:0}");
                }
                StandInNote = $"made t{_frame}: {parts} parts, {verts} vertices, {pictures} pictures of its own, {StandPlays.Count} walking ({string.Join("+", StandPlays.ConvertAll(p => p.Cycle.Count))} poses; kept{PosesNote()}), {MsSince(t0):0.0} ms";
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
            if (_frame - _standFor > 600 || _mode == 0 || (_recentredFrame < _standFor && _frame - _standFor > 150)) { StandInClear(); PosesClear(); return false; }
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
                    _standGoneAt = Time.unscaledTime;
                    if (_trace) TraceMain($"character stand-in goes, {_frame - _standFor} frames after the request, {_frame - _standNewAt} after the new character came ({parts} parts, {verts} vertices)");
                    StandInClear(); PosesClear(); return false;
                }
            }
            StandInWalkTick();
            if (_standGlideLeft > 0f)
            {
                float dt = Math.Min(Time.unscaledDeltaTime, _standGlideLeft);
                _standGlideLeft -= dt;
                _standGo.transform.position += new Vector3(_standVel.x * dt, _standVel.y * dt, 0f);
                _standLastStep = Vec.Mul(_standVel, dt); _standLastDt = Time.unscaledDeltaTime;
            }
            else if (_standTailLeft > 0f && _standTail > 0f)
            {
                // Missing past its usual time (a first visit: the client's own load of the map took 125 ms): the
                // stand-in stood 150-200 ms on the arrival cell, then the slide crawled. It walks on, slower.
                float v = (float)Math.Sqrt(Vec.Sq(_standTailVel));
                float step = Math.Min(v * Time.unscaledDeltaTime, _standTailLeft);
                _standTailLeft -= step;
                var move = Vec.Mul(_standTailVel, step / Math.Max(v, 1f));
                _standGo.transform.position += new Vector3(move.x, move.y, 0f);
                _standLastStep = move; _standLastDt = Time.unscaledDeltaTime; StandTailFrames++;
                // The slide coasts on at this pace until the client's first step; at the end of the walk on, not at all.
                _standVel = _standTailLeft > 0f ? _standTailVel : default(Vector2);
            }
            else _standLastStep = default(Vector2);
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
            StandPlays.Clear();
        }
    }
}
