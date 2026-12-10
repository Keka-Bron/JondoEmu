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
                // cell across the border was not walkable): it slides there too, at no more than the walk's pace.
                float most = _frame - _standLastHeld <= 2 ? 300f : 140f;
                if (d2 > least * least && d2 < most * most)
                {
                    _slideT = pl; _slideOffset = jump; _slideBase = cur; _slideStart = Time.unscaledTime; Slides++;
                    _slideLength = Math.Max(_slideSeconds, (float)Math.Sqrt(d2) / 600f);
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
    /// on the border cell: a copy of its current mesh and materials stands in for it while it is missing, and goes
    /// once the client has made it again (which then slides from there, see SlideTick).
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _standIn = true;
        internal static bool _standInEarly = true;        // shown at the request, the character hidden at once
        internal static float _standGlideSeconds = 0f;     // the one cell's walk lasts at least this long (0: the walk's pace)
        private static Vector2 _walkVel, _standVel;
        private static int _walkVelFrame = -1000;
        private static float _standGlideLeft, _standSince;
        private static float _standMissing = 0.22f;        // how long the client leaves the character out, averaged
        private static Renderer _standHidden;
        private static GameObject _standGo;
        private static Mesh _standMesh;
        private static Material[] _standMats;
        private static int _standFor = -1000;
        private static bool _standShown;
        public static int StandIns, StandInsShown;
        public static string StandInNote = "-";

        /// <summary>At the map change request: the character as it stands now, hidden until it is missing.</summary>
        private static void StandInSnapshot(Vector3 toward)
        {
            StandInClear();
            if (!_standIn || _mode == 0) return;
            try
            {
                var pl = Player();
                if (!Alive(pl)) { StandInNote = "no character"; return; }
                var mf = pl.GetComponent<MeshFilter>();
                var mr = pl.GetComponent<MeshRenderer>();
                if (mf == null || mr == null || mf.sharedMesh == null) { StandInNote = "no mesh"; return; }
                _standMesh = UnityEngine.Object.Instantiate(mf.sharedMesh);
                var src = (Material[])mr.sharedMaterials;
                _standMats = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                    if (src[i] != null) { _standMats[i] = new Material(src[i]); _standMats[i].renderQueue = src[i].renderQueue; }
                _standGo = new GameObject("OpenWorld stand-in") { layer = pl.gameObject.layer };
                var t = _standGo.transform;
                t.position = pl.position; t.rotation = pl.rotation; t.localScale = pl.lossyScale;
                _standGo.AddComponent<MeshFilter>().sharedMesh = _standMesh;
                var rend = _standGo.AddComponent<MeshRenderer>();
                rend.sharedMaterials = _standMats;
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
                _standGo.SetActive(false);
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
                    mr.enabled = false; _standHidden = mr;
                    if (_trace) TraceMain($"character stand-in shown at the request, walking on at {_standVel.x:0},{_standVel.y:0}");
                }
                StandInNote = $"made t{_frame}: {src.Length} materials, queue {(src.Length > 0 && src[0] != null ? src[0].renderQueue : -1)}, order {mr.sortingOrder}";
            }
            catch (Exception ex) { StandInNote = "failed: " + ex.Message; StandInClear(); }
        }

        /// <summary>Every frame: shown while the character is missing, gone once it is back (or after four seconds).</summary>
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

        private static bool StandInHolds(Transform pl)
        {
            if (_standGo == null) return false;
            bool here = Alive(pl);
            // No recentre soon after the request: the server kept the character where it was (a refused change).
            if (_frame - _standFor > 600 || _mode == 0 || (_recentredFrame < _standFor && _frame - _standFor > 150)) { StandInClear(); return false; }
            if (!here && !_standShown) { _standGo.SetActive(true); _standShown = true; StandInsShown++; if (_trace) TraceMain("character stand-in shown"); }
            if (!_standShown) return false;
            // The old character, hidden at the request, until the client drops it; any other is the new one.
            bool old = here && _standHidden != null && Alive(_standHidden) && pl.GetComponent<MeshRenderer>() is { } own && own.Pointer == _standHidden.Pointer;
            if (here && !old)
            {
                float gone = Time.unscaledTime - _standSince;
                if (gone > 0.05f && gone < 0.6f) _standMissing = Mathf.Lerp(_standMissing, gone, 0.3f);
                StandInClear(); return false;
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
            if (_standMesh != null) UnityEngine.Object.Destroy(_standMesh);
            if (_standMats != null) foreach (var m in _standMats) if (m != null) UnityEngine.Object.Destroy(m);
            if (_standHidden != null) { try { if (Alive(_standHidden)) _standHidden.enabled = true; } catch { } _standHidden = null; }
            _standGo = null; _standMesh = null; _standMats = null; _standShown = false;
        }
    }
}
