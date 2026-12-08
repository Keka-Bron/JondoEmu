using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace JondoOpenWorld
{
    public partial class OpenWorldMod
    {
        /// <summary>
        /// An estimate of the draw calls: per drawn map, the renderers the cameras see and their materials (one
        /// call each at most), grouped by the kind of object. The rest of the scene is counted together.
        /// </summary>
        /// <summary>What tells one decor material from another on a map's sortable layer: shaders, keywords,
        /// textures and, per shader property, how many different values the materials hold.</summary>
        private static void MatStats(string[] a, StringBuilder sb)
        {
            long id = a.Length > 1 ? long.Parse(a[1]) : _centerId;
            if (!ByMap.TryGetValue(id, out var r) || r == null || r.dfkk == null) { sb.AppendLine("no such map"); return; }
            var mats = r.dfkk.sharedMaterials.Where(m => m != null).ToList();
            sb.AppendLine($"map {id}: {mats.Count} materials, shaders {string.Join(",", mats.Select(m => m.shader.name).Distinct())}");
            sb.AppendLine("keyword sets: " + string.Join(" | ", mats.GroupBy(m => string.Join("+", m.shaderKeywords)).Select(g => $"{g.Key}:{g.Count()}")));
            sb.AppendLine($"textures {mats.Select(m => m.mainTexture != null ? m.mainTexture.GetInstanceID() : 0).Distinct().Count()}, queues {mats.Select(m => m.renderQueue).Distinct().Count()}");
            var sh = mats[0].shader;
            for (int i = 0; i < sh.GetPropertyCount(); i++)
            {
                string name = sh.GetPropertyName(i);
                var type = sh.GetPropertyType(i);
                var vals = new HashSet<string>();
                foreach (var m in mats)
                {
                    if (!m.HasProperty(name)) continue;
                    string v = type == UnityEngine.Rendering.ShaderPropertyType.Texture ? (m.GetTexture(name)?.GetInstanceID().ToString() ?? "-")
                             : type == UnityEngine.Rendering.ShaderPropertyType.Vector || type == UnityEngine.Rendering.ShaderPropertyType.Color ? m.GetVector(name).ToString()
                             : m.GetFloat(name).ToString("0.###");
                    vals.Add(v);
                }
                sb.AppendLine($"  {name} ({type}): {vals.Count} values" + (vals.Count <= 3 ? " = " + string.Join(" ; ", vals) : ""));
            }
        }

        /// <summary>Test switch: shows or hides one kind of renderer (layer, MergedBackground, MergedForeground) on the neighbours.</summary>
        private static void RendSwitch(string[] a, StringBuilder sb)
        {
            string kind = a[1]; bool on = a[2] == "1"; int n = 0;
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || r.dfkh == null || mapId == _centerId) continue;
                foreach (var rend in r.dfkh.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string name = rend.gameObject.name;
                    bool match = kind == "layer" ? name.StartsWith("Layer_") : name.StartsWith(kind);
                    if (match && rend.enabled != on) { rend.enabled = on; n++; }
                }
            }
            sb.AppendLine($"{kind} {(on ? "shown" : "hidden")} on {n} renderers");
        }

        private static void Draws(StringBuilder sb)
        {
            var seen = new HashSet<System.IntPtr>();
            int totalR = 0, totalM = 0;
            var rows = new List<(string what, int rends, int mats, int verts)>();
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null) continue;
                var kinds = new Dictionary<string, (int r, int m, int v)>();
                foreach (var root in new[] { r.dfkh, r.dfkn }.Where(g => g != null))
                    foreach (var rend in root.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!seen.Add(rend.Pointer) || !rend.enabled || !rend.isVisible) continue;
                        string n = rend.gameObject.name;
                        string kind = n.StartsWith("Layer_") ? "layer" : n.StartsWith("Merged") ? n.Split('_')[0] : rend.GetType().Name;
                        int m = rend.sharedMaterials.Count(x => x != null), v = 0;
                        var mf = rend.GetComponent<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null) v = mf.sharedMesh.vertexCount;
                        kinds.TryGetValue(kind, out var k);
                        kinds[kind] = (k.r + 1, k.m + m, k.v + v);
                    }
                int rs = kinds.Values.Sum(k => k.r), ms = kinds.Values.Sum(k => k.m);
                totalR += rs; totalM += ms;
                rows.Add(($"map {mapId}{(mapId == _centerId ? " (centre)" : "")}: " +
                          string.Join(" ", kinds.OrderByDescending(k => k.Value.m).Select(k => $"{k.Key} {k.Value.r}r/{k.Value.m}m/{k.Value.v}v")), rs, ms, 0));
            }
            int otherR = 0, otherM = 0;
            foreach (var rend in Object.FindObjectsOfType<Renderer>())
            {
                if (seen.Contains(rend.Pointer) || !rend.enabled || !rend.isVisible) continue;
                otherR++; otherM += rend.sharedMaterials.Count(x => x != null);
            }
            sb.AppendLine($"visible: maps {totalR} renderers {totalM} materials; the rest of the scene {otherR} renderers {otherM} materials");
            foreach (var row in rows.OrderByDescending(x => x.mats).Take(30)) sb.AppendLine($"  {row.mats} mats: {row.what}");
            // How far the calls could shrink: consecutive materials with the same shader, texture and queue
            // could be one call; and how many of them carry a wind pivot of their own.
            int runs = 0, runsTex = 0, all = 0, windy = 0;
            var texIds = new HashSet<int>();
            foreach (var (mapId, r) in ByMap)
            {
                if (r == null || r.dfkk == null || !r.dfkk.isVisible) continue;
                var mats = r.dfkk.sharedMaterials;
                string last = null, lastTex = null;
                foreach (var m in mats)
                {
                    if (m == null) continue;
                    all++;
                    var t = m.HasProperty("_MainTex") ? m.mainTexture : null;
                    int tid = t != null ? t.GetInstanceID() : 0;
                    texIds.Add(tid);
                    string key = m.shader.name + "|" + tid + "|" + m.renderQueue, keyTex = m.shader.name + "|" + tid;
                    if (key != last) runs++;
                    if (keyTex != lastTex) runsTex++;
                    last = key; lastTex = keyTex;
                    foreach (var prop in _pivotProps) if (m.HasProperty(prop) && m.GetVector(prop) != Vector4.zero) { windy++; break; }
                }
            }
            foreach (var (mapId, r) in ByMap.Take(4))
                if (r != null && r.dfkk != null)
                {
                    var b = r.dfkk.bounds; var mf = r.dfkk.GetComponent<MeshFilter>();
                    var mb = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : default;
                    Bounds fresh = default;
                    if (mf != null && mf.sharedMesh != null)
                    {
                        var vs = (Vector3[])mf.sharedMesh.vertices;
                        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                        foreach (var q in vs) { if (q.x < x0) x0 = q.x; if (q.x > x1) x1 = q.x; if (q.y < y0) y0 = q.y; if (q.y > y1) y1 = q.y; }
                        fresh = new Bounds(new Vector3((x0 + x1) / 2, (y0 + y1) / 2, 0), new Vector3(x1 - x0, y1 - y0, 0));
                    }
                    Wanted.TryGetValue(mapId, out var off);
                    sb.AppendLine($"  map {mapId} at {off.x:0},{off.y:0}: layer bounds centre {b.center.x:0},{b.center.y:0} size {b.size.x:0}x{b.size.y:0}; mesh bounds centre {mb.center.x:0},{mb.center.y:0} size {mb.size.x:0}x{mb.size.y:0}; visible {r.dfkk.isVisible}; vertices span {fresh.size.x:0}x{fresh.size.y:0}");
                }
            sb.AppendLine($"sortable layers: {all} materials, {texIds.Count} textures; runs by shader+texture+queue {runs}, by shader+texture {runsTex}; with a wind pivot {windy}");
        }
    }
}
