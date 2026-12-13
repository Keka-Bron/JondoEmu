using System;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Where no map draws, the camera's clear colour shows: each map sets its own (Vulkania's sea, Saharach's sand).
    /// Many maps set black, which on the client's own view never shows past the map's frame, but zoomed out over
    /// islands and canopies (Canopea, the Ecaflip dimension) left black holes between the maps. When the current
    /// map's own colour is black and it has a backdrop picture (its sky, its clouds), the clear colour becomes that
    /// picture's mean colour.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _voidFill = true;
        internal static bool _voidRim = true;      // the void takes the picture's rim colour, not its mean
        private static Color _mainBackground = Color.black;
        private static int _mainBackgroundFrame = -1;
        private static bool _settingVoid;
        private static long _voidFor; private static int _voidForFrame = -2; private static IntPtr _voidTex;
        public static string VoidNote = "none";

        // The current map's largest backdrop picture, offered by the cull (Backdrop.cs).
        private static long _voidCandidateMap; private static Texture _voidTexture; private static Vector2 _voidU0, _voidDu, _voidDv; private static float _voidArea;
        // The colour that piece's vertices carry: the ground's shader shows the texture times it, doubled, so a
        // picture drawn at 0.5 shows its texture's colours as they are and one drawn at 1 shows them twice as bright.
        private static Color _voidPieceColour = Color.white;

        private static void OfferVoidBackdrop(long mapId, Texture tex, Vector2 u0, Vector2 du, Vector2 dv, float area, Color pieceColour)
        {
            if (tex == null) return;
            if (_voidCandidateMap == mapId && area <= _voidArea && Alive(_voidTexture)) return;
            _voidCandidateMap = mapId; _voidTexture = tex; _voidU0 = u0; _voidDu = du; _voidDv = dv; _voidArea = area;
            _voidPieceColour = pieceColour;
        }

        /// <summary>Called from the camera's backgroundColor setter (Globals.cs): what the current map asked for.</summary>
        private static void NoteMainBackground(Color c)
        {
            if (_settingVoid) return;
            _mainBackground = c; _mainBackgroundFrame = _frame;
        }

        // Walking onto the next map, its load set its own black, and the void between the maps went black until
        // the next pass worked out the new map's picture colour (a dozen frames of black sky round Pandala's
        // islands). The colour shown is kept until then when the player walks to an outdoor neighbour.
        private static bool _voidHeld;
        private static bool HoldVoidColour(Color c)
        {
            if (_settingVoid || !_voidFill || _mode == 0 || _voidFor == 0 || c.r + c.g + c.b > 0.06f) return false;
            if (_hopTo == 0 || !ByMap.ContainsKey(_hopTo) || !IsOutdoor(_hopTo) || IsInstanceMap(_hopTo)) return false;
            _voidHeld = true;
            return true;
        }

        private static void VoidTick()
        {
            if (!_voidFill || _mode == 0 || (_frame % 15 != 0 && !_voidHeld)) return;
            var main = Main();
            if (main == null) return;
            long id = main.dfkf;
            if (_mainBackground.r + _mainBackground.g + _mainBackground.b > 0.06f) { VoidNote = "the map's own colour"; return; }
            if (_voidCandidateMap != id || !Alive(_voidTexture))
            {
                VoidNote = "no backdrop";
                // The new map has no picture to take a colour from: its own black after all, a second on.
                if (_voidHeld && _frame - _mainBackgroundFrame > 60) ReleaseVoid();
                return;
            }
            if (_voidFor == id && _voidForFrame == _mainBackgroundFrame && _voidTex == _voidTexture.Pointer) return;
            var camGo = GameObject.Find("MainRenderCamera(Clone)");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (cam == null) return;
            long t0 = Clock();
            var mean = MeanOf(_voidTexture, _voidU0, _voidDu, _voidDv);
            if (mean.HasValue)
            {
                _settingVoid = true;
                try { cam.backgroundColor = mean.Value; } finally { _settingVoid = false; }
                VoidNote = $"map {id}: {_voidTexture.name} mean {mean.Value}";
            }
            _voidFor = id; _voidForFrame = _mainBackgroundFrame; _voidTex = _voidTexture.Pointer; _voidHeld = false;
            Spend("late.void", t0);
        }

        private static void ReleaseVoid()
        {
            _voidHeld = false;
            var camGo = GameObject.Find("MainRenderCamera(Clone)");
            var cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            if (cam == null) return;
            _settingVoid = true;
            try { cam.backgroundColor = _mainBackground; } finally { _settingVoid = false; }
            _voidFor = 0;
        }

        /// <summary>The mean colour of a texture's region (u0 + s*du + t*dv), weighted by alpha.</summary>
        private static Color? MeanOf(Texture tex, Vector2 u0, Vector2 du, Vector2 dv)
        {
            const int n = 16;
            var rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var was = RenderTexture.active;
            try
            {
                float sx = Math.Abs(du.x) > Math.Abs(du.y) ? du.x : du.y, sy = Math.Abs(dv.y) > Math.Abs(dv.x) ? dv.y : dv.x;
                Graphics.Blit(tex, rt, new Vector2(sx, sy), u0);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, n, n), 0, 0);
                // The picture's rim, two samples deep: what the void meets is the picture's edge, and an island's
                // edge is its sea (Moon's beaches) while its mean is half sand, a muddy green that drew rectangles
                // round every map past the shore. The whole picture when the rim is see-through.
                var px = Managed(read.GetPixels());
                Color? Mean(bool rimOnly)
                {
                    float r = 0, g = 0, b = 0, w = 0;
                    for (int k = 0; k < px.Length; k++)
                    {
                        int i = k % n, j = k / n;
                        if (rimOnly && i >= 2 && i < n - 2 && j >= 2 && j < n - 2) continue;
                        var c = px[k]; r += c.r * c.a; g += c.g * c.a; b += c.b * c.a; w += c.a;
                    }
                    return w < 1f ? (Color?)null : new Color(r / w, g / w, b / w, 1f);
                }
                return (_voidRim ? Mean(true) : null) ?? Mean(false);
            }
            catch { return null; }
            finally { RenderTexture.active = was; RenderTexture.ReleaseTemporary(rt); UnityEngine.Object.Destroy(read); }
        }
    }
}
