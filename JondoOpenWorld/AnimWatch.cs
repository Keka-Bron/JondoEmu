using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "animwatch [frames]": samples where every animated element (AnimatedObjectRoot of each drawn map)
    /// is drawn over some frames, then "animwatch" again lists the ones that moved, the widest first.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static int _animWatchLeft;
        private static readonly Dictionary<IntPtr, (string name, long map, float y0, float y1, float x0, float x1, int n)> AnimSeen =
            new Dictionary<IntPtr, (string, long, float, float, float, float, int)>();

        internal static void AnimWatch(string[] a, StringBuilder sb)
        {
            if (_animWatchLeft <= 0 && AnimSeen.Count > 0 && a.Length < 2)
            {
                foreach (var kv in AnimSeen.OrderByDescending(kv => kv.Value.y1 - kv.Value.y0).Take(15))
                {
                    var v = kv.Value;
                    var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                    string screen = "";
                    if (cam != null)
                    {
                        var sp = cam.WorldToScreenPoint(new Vector3((v.x0 + v.x1) / 2, (v.y0 + v.y1) / 2, 0));
                        screen = $" screen ({sp.x:0},{Screen.height - sp.y:0})";
                    }
                    sb.AppendLine($"{v.name} map {v.map} y {v.y0:0}..{v.y1:0} (moves {v.y1 - v.y0:0}) x {v.x0:0}..{v.x1:0} frames {v.n}{screen}");
                }
                AnimSeen.Clear();
                return;
            }
            AnimSeen.Clear();
            _animWatchLeft = a.Length > 1 ? int.Parse(a[1]) : 180;
            sb.AppendLine($"watching {_animWatchLeft} frames");
        }

        private static void AnimWatchTick()
        {
            if (_animWatchLeft <= 0) return;
            _animWatchLeft--;
            try
            {
                var main = Main();
                var maps = new List<(long id, Il2CppCore.Rendering.MapRenderer r)>();
                if (main != null) maps.Add((main.dfkf, main));
                foreach (var (id, r) in ByMap) if (r != null && Placed.Contains(r.Pointer)) maps.Add((id, r));
                foreach (var (id, r) in maps)
                {
                    var root = r.dfkh?.transform.Find("AnimatedObjectRoot");
                    if (root == null) continue;
                    for (int i = 0; i < root.childCount; i++)
                    {
                        var t = root.GetChild(i);
                        var rend = t.GetComponent<Renderer>();
                        if (rend == null || !rend.enabled || !t.gameObject.activeInHierarchy) continue;
                        var c = rend.bounds.center;
                        var key = t.Pointer;
                        if (AnimSeen.TryGetValue(key, out var v))
                            AnimSeen[key] = (v.name, v.map, Math.Min(v.y0, c.y), Math.Max(v.y1, c.y), Math.Min(v.x0, c.x), Math.Max(v.x1, c.x), v.n + 1);
                        else AnimSeen[key] = (t.name, id, c.y, c.y, c.x, c.x, 1);
                    }
                }
            }
            catch { _animWatchLeft = 0; }
        }
    }
}
