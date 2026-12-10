using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppCore.Rendering;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Console "whitewatch [frames]": every other frame, the materials drawn by the maps (the client's, the
    /// neighbours, the shadow and the ghost) are looked at; a material destroyed under a renderer, or a texture a
    /// material had and lost, is logged with the frame, the map and where it is on screen. A lost texture is drawn
    /// white: the pale patches seen for a few frames after a map change.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static int _whiteWatchLeft;
        private static readonly Dictionary<IntPtr, (int prop, Texture tex)[]> WhiteHadTex = new Dictionary<IntPtr, (int, Texture)[]>();
        private static readonly HashSet<string> WhiteSeen = new HashSet<string>();
        public static int WhiteFound;
        private static bool _whiteMain;

        internal static void WhiteWatch(string[] a, StringBuilder sb)
        {
            _whiteWatchLeft = a.Length > 1 ? int.Parse(a[1]) : 600;
            _whiteMain = a.Length > 2 && a[2] == "main";
            if (_whiteWatchLeft == 0) { WhiteHadTex.Clear(); WhiteSeen.Clear(); }
            sb.AppendLine($"white watch for {_whiteWatchLeft} frames; found so far {WhiteFound} (materials known {WhiteHadTex.Count})");
        }

        private static readonly Dictionary<IntPtr, string> DestroyedAt = new Dictionary<IntPtr, string>();
        private static void NoteDestroy(UnityEngine.Object o)
        {
            var tx = o.TryCast<Texture>();
            if (tx == null) return;
            IntPtr p = o.Pointer;
            DestroyedAt[p] = $"'{tx.name}' id {tx.GetInstanceID()} {tx.width}x{tx.height} destroy asked t{_frame} in the metadata step of {WhoseRenderer(_metaRendererNow)} (shielded {Shielded.Contains(p)}) by {string.Join("<", new System.Diagnostics.StackTrace(2, false).GetFrames().Take(5).Select(f => f.GetMethod()?.Name ?? "?"))}";
        }

        private static string WhoseRenderer(IntPtr r)
        {
            if (r == IntPtr.Zero) return "none";
            var m = Main();
            if (m != null && m.Pointer == r) return "the client's map " + m.dfkf;
            foreach (var kv in ByMap) if (kv.Value != null && kv.Value.Pointer == r) return "copy " + kv.Key;
            if (_shadow != null && _shadow.Pointer == r) return "shadow " + _shadowId;
            return "another renderer";
        }

        private static HashSet<IntPtr> _mainMats;
        private static int _mainMatsFrame = -1;
        private static HashSet<IntPtr> MainMaterials()
        {
            if (_mainMatsFrame == _frame && _mainMats != null) return _mainMats;
            _mainMatsFrame = _frame; _mainMats = new HashSet<IntPtr>();
            var main = Main();
            if (main == null) return _mainMats;
            foreach (var g in new[] { main.dfkh, main.dfkn })
                if (g != null)
                    foreach (var r in g.GetComponentsInChildren<Renderer>(true))
                        foreach (var m in r.sharedMaterials) if (m != null) _mainMats.Add(m.Pointer);
            return _mainMats;
        }

        private static void WhiteWatchTick()
        {
            if (_whiteWatchLeft <= 0) return;
            _whiteWatchLeft--;
            if ((_frame & 1) != 0) return;
            var main = Main();
            var roots = new List<(string who, GameObject g)>();
            void Map(string who, MapRenderer r) { if (r == null) return; roots.Add((who, r.dfkh)); roots.Add((who, r.dfkn)); }
            if (main != null && _whiteMain) Map("main " + main.dfkf, main);
            foreach (var kv in ByMap) Map("map " + kv.Key, kv.Value);
            if (_shadow != null) Map("shadow " + _shadowId, _shadow);
            if (_ghost != null) roots.Add(("ghost", _ghost));
            var cam = Camera.main;
            foreach (var (who, g) in roots)
            {
                if (g == null) continue;
                foreach (var rend in g.GetComponentsInChildren<Renderer>(false))
                {
                    if (rend == null || !rend.enabled) continue;
                    var mats = rend.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var m = mats[i];
                        string what = null;
                        if (ReferenceEquals(m, null)) continue;
                        if (m == null) what = $"material {i} destroyed";
                        else
                        {
                            var ids = m.GetTexturePropertyNameIDs();
                            if (!WhiteHadTex.TryGetValue(m.Pointer, out var had))
                            {
                                WhiteHadTex[m.Pointer] = ids.Select(p => (p, m.GetTexture(p))).Where(x => x.Item2 != null).ToArray();
                                continue;
                            }
                            foreach (var (p, tex) in had)
                                if (m.GetTexture(p) == null)
                                {
                                    string how = tex == null
                                        ? "destroyed: " + (DestroyedAt.TryGetValue(tex.Pointer, out var d) ? d : "no Destroy call seen")
                                        : $"unset (texture '{tex.name}' alive, id {tex.GetInstanceID()})";
                                    what = $"material {i} '{m.name}' lost texture {p}: {how}{(MainMaterials().Contains(m.Pointer) ? ", material shared with the client's map" : "")}";
                                    break;
                                }
                        }
                        if (what == null) continue;
                        string key = rend.Pointer + what;
                        if (!WhiteSeen.Add(key)) continue;
                        WhiteFound++;
                        string at = "-";
                        try { if (cam != null) { var s = cam.WorldToScreenPoint(rend.bounds.center); at = $"{s.x:0},{Screen.height - s.y:0}"; } } catch { }
                        MelonLoader.MelonLogger.Msg($"[OpenWorld] white f{_frame} {who} {rend.gameObject.name}: {what}; screen {at}; " +
                                                    $"recentred {_recentredFrame}");
                    }
                }
            }
        }
    }
}
