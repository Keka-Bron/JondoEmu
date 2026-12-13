using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MelonLoader;
using UnityEngine;
using UnityEngine.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "burst &lt;folder&gt; &lt;frames&gt; &lt;every&gt; fast [scale]": the game's frames as the player sees them, at
    /// the game's own speed. The plain burst saves a PNG at the end of each frame (70 ms): the game runs at 12 frames
    /// a second while it lasts, and whatever is paced by frames (a neighbour's load takes ten) falls behind the
    /// walk, so the pictures showed faults no player sees (a black strip where the next map was still loading) and
    /// hid the real pace. Here a frame is copied on the graphics card, at a fraction of its size, and read back some
    /// frames later; the pictures are kept in memory and written as raw files when the burst ends.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static bool _fastBurst, _fastRunning;
        private static int _fastScale = 2, _fastName;
        private static RenderTexture _fastFull;
        private static readonly List<(int frame, AsyncGPUReadbackRequest req, RenderTexture rt, int w, int h)> FastPending =
            new List<(int, AsyncGPUReadbackRequest, RenderTexture, int, int)>();
        private static readonly List<(int frame, int w, int h, byte[] px)> FastFrames = new List<(int, int, int, byte[])>();
        public static int GrabsDone, GrabsLost;
        public static string GrabNote = "";

        // "ring <after>": armed, it keeps only the last <frames> pictures; when the client asks for a map change it
        // goes on for <after> more and stops, so the burst holds the crossing however long the walk to it took.
        private static int _fastRing, _fastRingAfter;

        internal static void FastBurstTrigger()
        {
            if (!_fastBurst || _fastRing == 0 || _fastRingAfter <= 0) return;
            _burstLeft = _fastRingAfter; _fastRingAfter = 0;
        }

        private static void StartFastBurst()
        {
            _fastBurst = true;
            GrabsDone = 0; GrabsLost = 0; GrabNote = "";
            if (!_fastRunning) { _fastRunning = true; MelonCoroutines.Start(FastBurstRoutine()); }
        }

        private static System.Collections.IEnumerator FastBurstRoutine()
        {
            var wait = new WaitForEndOfFrame();
            while (_fastBurst && _burstLeft > 0)
            {
                yield return wait;
                if (_fastName % _burstEvery != 0) continue;
                try { FastGrab(); }
                catch (Exception ex) { GrabNote = "grab: " + ex.Message; _fastBurst = false; }
            }
            _fastRunning = false;
        }

        private static void FastGrab()
        {
            int w = Screen.width, h = Screen.height;
            if (_fastFull == null || _fastFull.width != w || _fastFull.height != h)
            {
                if (_fastFull != null) UnityEngine.Object.Destroy(_fastFull);
                _fastFull = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "OpenWorld burst" };
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(_fastFull);
            int sw = Math.Max(1, w / _fastScale), sh = Math.Max(1, h / _fastScale);
            var small = RenderTexture.GetTemporary(sw, sh, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(_fastFull, small);
            FastPending.Add((_fastName, AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32), small, sw, sh));
            GrabsDone++;
        }

        /// <summary>Each frame: the reads that came are kept; with the burst over and none waiting, the files are written.</summary>
        private static void FastBurstTick()
        {
            _fastName = _frame;
            for (int i = FastPending.Count - 1; i >= 0; i--)
            {
                var p = FastPending[i];
                bool late = _frame - p.frame > 600;
                if (!p.req.done && !late) continue;
                FastPending.RemoveAt(i);
                try
                {
                    if (p.req.done && !p.req.hasError)
                    {
                        var data = p.req.GetData<byte>(0);
                        IntPtr buf; unsafe { buf = (IntPtr)data.m_Buffer; }
                        int length = data.m_Length, want = p.w * p.h * 4;
                        if (buf != IntPtr.Zero && length >= want)
                        {
                            var px = new byte[want];
                            Marshal.Copy(buf, px, 0, want);
                            FastFrames.Add((p.frame, p.w, p.h, px));
                            if (_fastRing > 0 && FastFrames.Count > _fastRing) FastFrames.RemoveAt(0);
                        }
                        else GrabsLost++;
                    }
                    else GrabsLost++;
                }
                catch (Exception ex) { GrabsLost++; GrabNote = "read: " + ex.Message; }
                RenderTexture.ReleaseTemporary(p.rt);
            }
            if (_burstLeft > 0 || FastPending.Count > 0 || FastFrames.Count == 0) return;
            _fastBurst = false;
            FastFrames.Sort((x, y) => x.frame.CompareTo(y.frame));
            var frames = FastFrames.ToArray();
            FastFrames.Clear();
            string dir = _burstDir;
            // Written off the game's thread; "fast.txt" comes last and tells the reader the burst is whole.
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    foreach (var f in frames) System.IO.File.WriteAllBytes($"{dir}/b_{f.frame:000000}.rgba", f.px);
                    System.IO.File.WriteAllText(dir + "/fast.txt", $"{frames[0].w} {frames[0].h} {frames.Length} frames, {GrabsLost} lost {GrabNote}");
                }
                catch (Exception ex) { GrabNote = "write: " + ex.Message; }
            });
        }
    }
}
