using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using Il2CppCore.Rendering;

namespace JondoOpenWorld
{
    /// <summary>Live inspection helpers for finding the played character (camera follow).</summary>
    public partial class OpenWorldMod
    {
        /// <summary>ents: every entity GameObject with its world position.</summary>
        /// <summary>roots: every scene root (name x count); for map_* roots, their children and a few animated ones.</summary>
        internal static void Roots(System.Text.StringBuilder sb)
        {
            var roots = UnityEngine.Object.FindObjectsOfType<Transform>().Where(t => t.parent == null).ToList();
            foreach (var g in roots.GroupBy(t => t.name.StartsWith("map_") ? t.name : t.name).OrderBy(g => g.Key))
                if (!g.Key.StartsWith("map_")) sb.Append(g.Key).Append(g.Count() > 1 ? " x" + g.Count() : "").Append("; ");
            sb.AppendLine();
            foreach (var t in roots.Where(t => t.name.StartsWith("map_")).OrderBy(t => t.name))
            {
                sb.Append($"{t.name} pos=({t.position.x:0},{t.position.y:0}) active={t.gameObject.activeSelf}:");
                for (int i = 0; i < t.childCount; i++)
                {
                    var c = t.GetChild(i);
                    sb.Append($" {c.name}[{c.childCount}{(c.gameObject.activeSelf ? "" : " off")}]");
                }
                sb.AppendLine();
                var anim = t.Find("AnimatedObjectRoot");
                if (anim != null)
                    for (int i = 0; i < Math.Min(anim.childCount, 6); i++)
                    {
                        var c = anim.GetChild(i);
                        sb.AppendLine($"    {c.name} world=({c.position.x:0},{c.position.y:0}) local=({c.localPosition.x:0},{c.localPosition.y:0}) active={c.gameObject.activeInHierarchy}");
                    }
            }
        }

        internal static void Cams(System.Text.StringBuilder sb)
        {
            foreach (var c in Camera.allCameras)
                sb.AppendLine($"{c.name} parent={(c.transform.parent ? c.transform.parent.name : "-")} ortho={c.orthographic} size={c.orthographicSize:0} pos=({c.transform.position.x:0},{c.transform.position.y:0},{c.transform.position.z:0}) local=({c.transform.localPosition.x:0},{c.transform.localPosition.y:0}) depth={c.depth} mask={c.cullingMask} rt={(c.targetTexture ? c.targetTexture.name : "-")}");
        }

        /// <summary>tree &lt;rootName&gt; &lt;depth&gt;: a root's children with their components.</summary>
        internal static void Tree(string name, int depth, System.Text.StringBuilder sb)
        {
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>(true).Where(t => t.parent == null && t.name == name))
                TreeNode(t, 0, depth, sb);
        }

        private static void TreeNode(Transform t, int level, int depth, System.Text.StringBuilder sb)
        {
            var comps = string.Join(",", t.GetComponents<Component>().Select(c => c.GetIl2CppType().Name).Where(n => n != "Transform"));
            var r = t.GetComponent<Renderer>();
            sb.AppendLine($"{new string(' ', level * 2)}{t.name} [{comps}] active={t.gameObject.activeSelf}{(r != null ? $" rend={r.enabled} q={(r.sharedMaterial ? r.sharedMaterial.renderQueue : 0)} b={r.bounds.size.x:0}x{r.bounds.size.y:0}@{r.bounds.center.x:0},{r.bounds.center.y:0}" : "")}");
            if (level >= depth) return;
            for (int i = 0; i < t.childCount && i < 25; i++) TreeNode(t.GetChild(i), level + 1, depth, sb);
        }

        /// <summary>globals: the textures behind MapRenderer's shader ids, and the sortable layer's shader properties.</summary>
        internal static void Globals(System.Text.StringBuilder sb, bool props)
        {
            foreach (var p in typeof(Il2CppCore.Rendering.MapRenderer).GetProperties(BindingFlags.Static | BindingFlags.Public).Where(p => p.PropertyType == typeof(string)))
            {
                string id;
                try { id = (string)p.GetValue(null); } catch { continue; }
                if (string.IsNullOrEmpty(id)) continue;
                foreach (var name in new[] { id, "_" + id, "_" + id + "Tex" })
                {
                    var t = Shader.GetGlobalTexture(name);
                    if (t != null || name == id) sb.AppendLine($"{p.Name} '{name}' = {(t != null ? $"{t.name} {t.width}x{t.height} #{t.GetInstanceID()}" : "null")}");
                }
            }
            if (!props) return;
            var main = Main();
            foreach (var mr in main.dfkh.GetComponentsInChildren<MeshRenderer>(true))
            {
                var m = mr.sharedMaterial;
                if (m == null) continue;
                var sh = m.shader;
                sb.AppendLine($"{mr.gameObject.name}: shader {sh.name} materials {mr.sharedMaterials.Length} keywords [{string.Join(",", m.GetShaderKeywords())}]");
                if (mr.gameObject.name != "Layer_0") continue;
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                    sb.Append(sh.GetPropertyName(i)).Append(':').Append(sh.GetPropertyType(i)).Append(' ');
                sb.AppendLine();
            }
        }

        /// <summary>shader: every property of the sortable layer's shader, one per line with the first material's value.</summary>
        internal static void ShaderProps(System.Text.StringBuilder sb)
        {
            var main = Main();
            var mr = main.dfkh.GetComponentsInChildren<MeshRenderer>(true).First(r => r.gameObject.name == "Layer_0");
            var sh = mr.sharedMaterial.shader;
            for (int i = 0; i < sh.GetPropertyCount(); i++)
                sb.Append(sh.GetPropertyName(i)).Append(':').Append(sh.GetPropertyType(i).ToString()[0]).Append(' ');
            sb.AppendLine();
        }

        /// <summary>mesh &lt;mapId|0&gt; &lt;layerName&gt;: vertex channels, then the swinging submeshes with a few vertices each.</summary>
        internal static void MeshProbe(string[] a, System.Text.StringBuilder sb)
        {
            long id = long.Parse(a[1]);
            string layer = a.Length > 2 ? a[2] : "Layer_0";
            int max = a.Length > 3 ? int.Parse(a[3]) : 3;
            var main = Main();
            var r = id == 0 || id == main.dfkf ? main : ByMap.TryGetValue(id, out var x) ? x : null;
            if (r?.dfkh == null) { sb.AppendLine("no such map"); return; }
            var mf = r.dfkh.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.gameObject.name == layer);
            if (mf == null) { sb.AppendLine("no such layer"); return; }
            var mesh = mf.sharedMesh;
            var rend = mf.GetComponent<MeshRenderer>();
            sb.Append($"{layer} verts {mesh.vertexCount} submeshes {mesh.subMeshCount} root=({mf.transform.position.x:0},{mf.transform.position.y:0}) attrs:");
            foreach (UnityEngine.Rendering.VertexAttribute va in Enum.GetValues(typeof(UnityEngine.Rendering.VertexAttribute)))
                if (mesh.HasVertexAttribute(va)) sb.Append($" {va}x{mesh.GetVertexAttributeDimension(va)}");
            sb.AppendLine();
            var verts = (Vector3[])mesh.vertices;
            var uvs = new System.Collections.Generic.List<Il2CppSystem.Collections.Generic.List<Vector4>>();
            for (int ch = 0; ch < 8; ch++)
            {
                var l = new Il2CppSystem.Collections.Generic.List<Vector4>();
                try { mesh.GetUVs(ch, l); } catch { }
                uvs.Add(l);
            }
            var cols = new Il2CppSystem.Collections.Generic.List<Color>();
            try { mesh.GetColors(cols); } catch { }
            var mats = rend.sharedMaterials;
            int shown = 0;
            for (int s = 0; s < mesh.subMeshCount && shown < max; s++)
            {
                var m = s < mats.Length ? mats[s] : null;
                if (m == null) continue;
                var swing = m.HasProperty("_ShouldSwingArray") ? m.GetVector("_ShouldSwingArray") : Vector4.zero;
                if (swing == Vector4.zero) continue;
                shown++;
                var d = mesh.GetSubMesh(s);
                sb.AppendLine($"submesh {s} q={m.renderQueue} firstVertex {d.firstVertex} count {d.vertexCount} swing={swing} flex={m.GetVector("_Flexibilities")} depth={m.GetFloat("_WindHierarchyDepth")} amp={m.GetVector("_WindSwingNoiseAmplitudes")} speed={m.GetVector("_WindSwingNoiseSpeedCoefs")}");
                int[] idx;
                try { idx = (int[])mesh.GetIndices(s); } catch { idx = new int[0]; }
                foreach (int v in idx.Distinct().Take(8))
                {
                    sb.Append($"   v{v} pos=({verts[v].x:0.#},{verts[v].y:0.#},{verts[v].z:0.##})");
                    if (cols.Count > v) sb.Append($" col=({cols[v].r:0.##},{cols[v].g:0.##},{cols[v].b:0.##},{cols[v].a:0.##})");
                    for (int ch = 0; ch < 8; ch++)
                        if (uvs[ch].Count > v) sb.Append($" uv{ch}=({uvs[ch][v].x:0.###},{uvs[ch][v].y:0.###},{uvs[ch][v].z:0.###},{uvs[ch][v].w:0.###})");
                    sb.AppendLine();
                }
            }
        }

        internal static void Ents(StringBuilder sb)
        {
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
                if (t.name.StartsWith("entity_character") || t.name.StartsWith("entity_mount") || t.name.StartsWith("entity_npc"))
                {
                    // How it is drawn: its renderers (on = enabled and active, seen = drawn by a camera this frame).
                    var rs = t.GetComponentsInChildren<Renderer>(true);
                    int on = 0, seen = 0, verts = 0;
                    foreach (var r in rs) { if (r.enabled && r.gameObject.activeInHierarchy) on++; if (r.isVisible) seen++; }
                    foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true)) { var m = mf.sharedMesh; if (m != null) verts += m.vertexCount; }
                    sb.AppendLine($"{t.name} pos={V(t.position)} parent={(t.parent ? t.parent.name : "-")} active={t.gameObject.activeInHierarchy} renderers {rs.Length} on {on} seen {seen} verts {verts}");
                }
            sb.AppendLine("duplicates refused lately: " + string.Join(" ", RefusedNames));
        }

        /// <summary>svc: the simple-valued properties of the main renderer's services, and one level into their objects.</summary>
        internal static void Services(StringBuilder sb)
        {
            var main = Main();
            foreach (var p in typeof(Il2CppCore.Rendering.MapRenderer).GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!p.Name.StartsWith("dfj") && !p.Name.StartsWith("dfka") && !p.Name.StartsWith("dfkb")) continue;
                object svc;
                try { svc = p.GetValue(main); } catch { continue; }
                if (svc == null) continue;
                string cls = svc is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ob
                    ? System.Runtime.InteropServices.Marshal.PtrToStringAnsi(Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(
                        Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(ob.Pointer))) : svc.GetType().Name;
                sb.AppendLine($"{p.Name}: {p.PropertyType.Name} runtime {cls}");
                var rt = FindType(cls);
                object real = svc;
                if (rt != null && svc is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase b2)
                    try { real = Activator.CreateInstance(rt, b2.Pointer); } catch { }
                Dump(real, sb, "    ");
            }
        }

        private static System.Collections.Generic.Dictionary<string, Type> _types;
        internal static Type FindType(string name)
        {
            if (_types == null)
            {
                _types = new System.Collections.Generic.Dictionary<string, Type>();
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies().Where(x => x.GetName().Name.StartsWith("Il2Cpp")))
                {
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); }
                    foreach (var t in types) _types.TryAdd(t.Name, t);
                }
            }
            return _types.TryGetValue(name, out var r) ? r : null;
        }

        private static void Dump(object o, StringBuilder sb, string indent)
        {
            foreach (var q in o.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                var t = q.PropertyType;
                if (!(t.IsPrimitive || t.IsEnum || t == typeof(string))) continue;
                if (q.Name is "ObjectClass" or "Pointer" or "WasCollected") continue;
                try { sb.AppendLine($"{indent}{q.Name} = {q.GetValue(o)}"); } catch { }
            }
        }

        /// <summary>probe &lt;TypeName&gt;: the live MonoBehaviours of an Il2Cpp type and their simple-valued properties.</summary>
        internal static void ProbeType(string name, StringBuilder sb)
        {
            Type type = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies().Where(x => x.GetName().Name.StartsWith("Il2Cpp")))
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); }
                type = types.FirstOrDefault(x => x.Name == name);
                if (type != null) break;
            }
            if (type == null) { sb.AppendLine("type not found"); return; }
            sb.AppendLine("type " + type.FullName + " : " + type.BaseType?.Name);
            if (!typeof(UnityEngine.Object).IsAssignableFrom(type)) { sb.AppendLine("not a Unity object"); return; }
            var il2 = Il2CppInterop.Runtime.Il2CppType.From(type);
            foreach (var o in UnityEngine.Object.FindObjectsOfType(il2))
            {
                var obj = Activator.CreateInstance(type, o.Pointer);
                sb.AppendLine($"- {o.name}");
                foreach (var p in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    var pt = p.PropertyType;
                    if (!(pt.IsPrimitive || pt == typeof(string) || pt.IsEnum)) continue;
                    try { sb.AppendLine($"    {p.Name} = {p.GetValue(obj)}"); } catch { }
                }
            }
        }
    
        internal static bool _inOwnStep;
        internal static readonly Dictionary<string, int> DestroyTally = new Dictionary<string, int>(), DestroyNames = new Dictionary<string, int>();
        internal static void PrintDestroyTally(string when)
        {
            if (DestroyTally.Count == 0) return;
            MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} destroyed {when}: " + string.Join(" ", DestroyTally.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + ":" + kv.Value)) +
                                        " || " + string.Join(", ", DestroyNames.OrderByDescending(kv => kv.Value).Take(40).Select(kv => kv.Key + (kv.Value > 1 ? " x" + kv.Value : ""))));
            DestroyTally.Clear(); DestroyNames.Clear();
        }

        // Diagnostic: who destroys a map's roots (console "watchdestroy").
        private static bool _destroyWatched;
        internal static int DestroysSeen;
        public static void WatchDestroy(UnityEngine.Object __0)
        {
            if (__0 == null) return;
            try
            {
                var gone = __0.TryCast<GameObject>();
                if (gone != null && gone.name == "ParticlesParent")
                {
                    string root = gone.transform.root != null ? gone.transform.root.name : "-";
                    MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} destroy of {root}/ParticlesParent; extra step {_stepExtra != IntPtr.Zero} suppress {_suppress} centre {_centerId}");
                }
            }
            catch { }
            if (!_trace) return;
            try
            {
                if (_inOwnStep)
                {
                    string type = __0.GetIl2CppType().Name;
                    DestroyTally.TryGetValue(type, out int n); DestroyTally[type] = n + 1;
                    if (type.Contains("Texture") || type == "Material" || type == "Shader")
                    {
                        string nm = type + " " + __0.name;
                        DestroyNames.TryGetValue(nm, out int k); DestroyNames[nm] = k + 1;
                    }
                }
                var mesh = __0.TryCast<Mesh>();
                if (mesh != null)
                {
                    if (WatchedMeshes.Any(w => w.ptr == mesh.Pointer))
                        MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} destroy of the shadow's mesh {mesh.name}@{mesh.Pointer.ToString("X")} client step {_stepExtra == IntPtr.Zero} managed stack {new System.Diagnostics.StackTrace().FrameCount}");
                    return;
                }
                var go = __0.TryCast<GameObject>();
                if (go != null && _entityStacks > 0 && go.name.StartsWith("entity_"))
                {
                    _entityStacks--;
                    string st;
                    try { st = Il2CppSystem.Environment.StackTrace; } catch (Exception ex) { st = "no stack: " + ex.Message; }
                    MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} destroy {go.name} by " + st.Replace((char)10, (char)124));
                    return;
                }
                if (go == null || !go.name.StartsWith("map_")) return;
                DestroysSeen++;
                string stack;
                try { stack = Il2CppSystem.Environment.StackTrace; } catch (Exception ex) { stack = "no stack: " + ex.Message; }
                MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} destroy {go.name}#{go.GetInstanceID()} children {go.transform.childCount} by " + stack.Replace((char)10, (char)124));
            }
            catch (Exception ex) { MelonLoader.MelonLogger.Msg("[OpenWorld] watch: " + ex.Message); }
        }

        internal static int _entityStacks;
        private static void PatchDestroyWatch(System.Text.StringBuilder sb)
        {
            if (_destroyWatched) { sb.AppendLine("destroy watch already on, seen " + DestroysSeen); return; }
            _destroyWatched = true;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(WatchDestroy)));
            foreach (var m in typeof(UnityEngine.Object).GetMethods().Where(m => m.Name == "Destroy" || m.Name == "DestroyImmediate"))
            {
                try { _harmony.Patch(m, prefix: prefix); sb.AppendLine("watching " + m); }
                catch (Exception ex) { sb.AppendLine("not watching " + m + ": " + ex.Message); }
            }
        }

        // Console "unloadwatch": who asks Unity to unload unused assets (a full scan of every asset, and a
        // collection), and when.
        private static bool _unloadWatched;
        public static int UnloadsSeen;
        public static void WatchUnload()
        {
            UnloadsSeen++;
            string stack;
            try { stack = Il2CppSystem.Environment.StackTrace; } catch (Exception ex) { stack = "no stack: " + ex.Message; }
            MelonLoader.MelonLogger.Msg($"[OpenWorld] t{_frame} unload unused assets by " + stack.Replace((char)10, (char)124));
        }

        private static void PatchUnloadWatch(System.Text.StringBuilder sb)
        {
            if (_unloadWatched) { sb.AppendLine("unload watch already on, seen " + UnloadsSeen); return; }
            _unloadWatched = true;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(WatchUnload)));
            foreach (var m in typeof(UnityEngine.Resources).GetMethods().Where(m => m.Name == "UnloadUnusedAssets"))
            {
                try { _harmony.Patch(m, prefix: prefix); sb.AppendLine("watching " + m); }
                catch (Exception ex) { sb.AppendLine("not watching " + m + ": " + ex.Message); }
            }
        }

        /// <summary>Console "volume": every post-process volume in the scene and whose it is.</summary>
        private static void Volumes(StringBuilder sb)
        {
            var main = Main();
            var all = UnityEngine.Object.FindObjectsOfType<UnityEngine.Rendering.Volume>(true);
            sb.AppendLine($"volumes {all.Length}; main's {(main == null || main.dfkc == null ? "none" : main.dfkc.gameObject.name + "#" + main.dfkc.GetInstanceID())}");
            foreach (var v in all)
            {
                string owner = "";
                if (main != null && main.dfkc != null && main.dfkc.Pointer == v.Pointer) owner = " MAIN";
                foreach (var e in Extra)
                    if (e != null && e.dfkc != null && e.dfkc.Pointer == v.Pointer) owner += " extra " + e.dfkf;
                var prof = v.sharedProfile;
                string comps = "";
                try
                {
                    if (prof != null && prof.components != null)
                        foreach (var c in prof.components)
                            comps += " " + (c == null ? "null" : c.GetIl2CppType().Name + (c.active ? "" : "(off)"));
                }
                catch (Exception ex) { comps = " ? " + ex.Message; }
                var root = v.transform.root;
                sb.AppendLine($"  '{v.gameObject.name}'#{v.GetInstanceID()} root '{root.name}' active {v.gameObject.activeInHierarchy} enabled {v.enabled} global {v.isGlobal} " +
                              $"weight {v.weight:0.##} priority {v.priority:0.##} layer {v.gameObject.layer} profile {(prof == null ? "none" : prof.name + "#" + prof.GetInstanceID())}{owner};{comps}");
            }
            foreach (var cam in Camera.allCameras)
                sb.AppendLine($"  camera '{cam.name}' background {cam.backgroundColor} clear {cam.clearFlags}");
        }

        /// <summary>Console "meshes": decor meshes alive against those a drawn map still uses.</summary>
        private static void MeshCount(StringBuilder sb)
        {
            var used = new HashSet<IntPtr>();
            foreach (var mf in UnityEngine.Object.FindObjectsOfType<MeshFilter>(true))
                if (mf.sharedMesh != null) used.Add(mf.sharedMesh.Pointer);
            int layer = 0, orphan = 0; long verts = 0;
            foreach (var m in Resources.FindObjectsOfTypeAll<Mesh>())
            {
                if (m.name != "LayerMesh") continue;
                layer++;
                if (used.Contains(m.Pointer)) continue;
                orphan++; verts += m.vertexCount;
            }
            sb.AppendLine($"decor meshes {layer}, not used by any object {orphan} ({verts} vertices); materials {Resources.FindObjectsOfTypeAll<Material>().Length} " +
                          $"textures {Resources.FindObjectsOfTypeAll<Texture2D>().Length}; map renderers {UnityEngine.Object.FindObjectsOfType<MapRenderer>(true).Length} extras {Extra.Count}");
        }
}
}
