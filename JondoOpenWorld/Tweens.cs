using System;
using System.Collections.Generic;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "tweens <frames>": for that many frames, every tween the client starts (DOTween) is written to the log
    /// with its target and length, and each frame's count of playing tweens. To find what the client waits on between
    /// the server's answer to a map change and the start of its load (some 280 ms with the character standing still).
    /// </summary>
    public partial class OpenWorldMod
    {
        private static int _tweenFrames;
        private static readonly HashSet<IntPtr> TweensSeen = new HashSet<IntPtr>();

        private static void TweenTick()
        {
            if (_tweenFrames <= 0) return;
            _tweenFrames--;
            try
            {
                var list = Il2CppDG.Tweening.DOTween.PlayingTweens(null);
                int n = list == null ? 0 : list.Count;
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    var t = list[i];
                    if (t == null || !TweensSeen.Add(t.Pointer)) continue;
                    string what = "?";
                    try
                    {
                        var target = t.target;
                        if (target != null)
                        {
                            var c = target.TryCast<Component>();
                            var g = target.TryCast<GameObject>();
                            string path = c != null ? PathOf(c.transform) : g != null ? PathOf(g.transform) : "";
                            what = target.GetIl2CppType().Name + " " + path;
                        }
                    }
                    catch { }
                    float d = 0, e = 0;
                    try { d = Il2CppDG.Tweening.TweenExtensions.Duration(t, true); e = Il2CppDG.Tweening.TweenExtensions.Elapsed(t, true); } catch { }
                    sb.Append($" | new {t.GetIl2CppType().Name} {d * 1000f:0} ms (at {e * 1000f:0}) delay {t.delay * 1000f:0} on {what}");
                }
                MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} tweens {n} dt {Time.unscaledDeltaTime * 1000f:0}{sb}");
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} tweens failed: {ex.Message}"); _tweenFrames = 0; }
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (int k = 0; t != null && k < 4; k++, t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }
    }
}
