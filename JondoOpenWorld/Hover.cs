using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using MelonLoader;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// Diagnostics for the pointer over an actor (the fixes are in ActorInfo.cs and Pick.cs). Console:
    /// "aliasinfo" (which actors have their information, and both fixes' numbers; "held", "here", "ghosts",
    /// "keep 0|1", "pick 0|1"), "hoverprobe 1|2|pick" (what the tooltip's handler and the picker do for the
    /// actor under the pointer) and "infowatch 1" (who empties the actors' information). The probes patch the
    /// client only when asked for.
    /// </summary>
    public partial class OpenWorldMod
    {
        private static IEnumerable<(long id, string name)> EntityIds()
        {
            if (_entitiesRoot == null) yield break;
            for (int i = 0; i < _entitiesRoot.childCount; i++)
            {
                string name = _entitiesRoot.GetChild(i).name;
                int dash = name.LastIndexOf('-');
                long id;
                if (dash >= 0 && long.TryParse(name.Substring(dash), out id)) yield return (id, name);
                else
                {
                    int us = name.LastIndexOf('_');
                    if (us >= 0 && long.TryParse(name.Substring(us + 1), out id)) yield return (id, name);
                }
            }
        }

        // Console "hoverprobe 1": the client's tooltip controller tells which of its handlers runs for the entity
        // under the pointer, what it answers and whether it throws; "hoverprobe" prints what was told.
        private static bool _hoverProbed;
        private static readonly List<string> HoverLog = new List<string>();
        private static void HoverNote(string s) { if (HoverLog.Count > 120) HoverLog.RemoveRange(0, 40); HoverLog.Add($"t{_frame} {s}"); }

        private static long _hoverLast; private static int _hoverLastFrame;
        private static readonly HashSet<string> _hoverTold = new HashSet<string>();
        public static void HoverPre(MethodBase __originalMethod, Il2Cpp.fnl __instance, Il2Cpp.csf __0)
        {
            try
            {
                var d = __0?.dhfp;
                long id = d != null ? d.dfdx : 0;
                // The same entity frame after frame is told once a second.
                if (id == _hoverLast && _frame - _hoverLastFrame < 60) return;
                _hoverLast = id; _hoverLastFrame = _frame;
                string held = "";
                var reg = __instance?.dtzj?.dlfn?.TryCast<Il2Cpp.eik>();
                if (reg != null && id != 0)
                {
                    var groups = reg.dnmm; var more = reg.dnmn;
                    held = $" group data {(groups != null && groups.yjl(id) != null ? "held" : "none")}, second {(more != null && more.yjl(id) != null ? "held" : "none")}";
                }
                var infos = Main()?.dfjn?.TryCast<Il2Cpp.eif>();
                if (infos != null && id != 0) held += $", information {(infos.yfz(id) != null ? "held" : "none")}";
                string where = "";
                try
                {
                    var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                    var mouse = UnityEngine.InputSystem.Mouse.current;
                    if (cam != null && mouse != null && d != null)
                    {
                        var mp = mouse.position.ReadValue();
                        var w = cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, 0f));
                        var r = d.pyv();
                        where = $" pointer {w.x:F0},{w.y:F0}; its place {d.dfdw.x:F0},{d.dfdw.y:F0} box {r}";
                    }
                }
                catch (Exception ex) { where = " (" + ex.Message + ")"; }
                HoverNote($"{__originalMethod.Name}(csf id {(d != null ? id.ToString() : "none")} flags {__0?.dhfq} {__0?.dhfr}){held}{where}");
            }
            catch (Exception ex) { HoverNote(__originalMethod.Name + " pre: " + ex.Message); }
        }
        public static void HoverPreAny(MethodBase __originalMethod) => HoverNote("  -> " + __originalMethod.Name);
        public static void HoverPostBool(MethodBase __originalMethod, bool __result) => HoverNote($"  {__originalMethod.Name} = {__result}");
        public static void HoverPostObj(MethodBase __originalMethod, object __result) => HoverNote($"  {__originalMethod.Name} = {(__result == null ? "null" : "a builder")}");
        public static void HoverFinal(MethodBase __originalMethod, Exception __exception)
        {
            if (__exception == null) return;
            // The client's own stack comes inside the message: told whole once, then only its first line.
            var lines = __exception.Message.Split((char)10);
            string key = __originalMethod.Name + lines.Length;
            if (_hoverTold.Add(key)) HoverNote($"  {__originalMethod.Name} THREW {__exception.GetType().Name}: {string.Join(" | ", lines.Take(14).Select(l => l.Trim()))}");
            else HoverNote($"  {__originalMethod.Name} THREW {lines[0].Trim()}");
        }

        private static string RectText(object r)
        {
            if (r == null) return "none";
            var parts = new List<string>();
            foreach (var pr in r.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (pr.PropertyType != typeof(int) && pr.PropertyType != typeof(float) && pr.PropertyType != typeof(double)) continue;
                try { parts.Add(pr.Name + " " + Convert.ToDouble(pr.GetValue(r)).ToString("F0")); } catch { }
            }
            return string.Join(" ", parts);
        }

        private static int _pickNotes;
        private static long _pickLast = long.MinValue;
        /// <summary>The hovered displayable the client's picker reports each frame: told when it changes.</summary>
        public static void PickPre(Il2Cpp.zd __0)
        {
            try
            {
                long id = ReferenceEquals(__0, null) ? 0 : __0.dfdx;
                if (id == _pickLast || _pickNotes > 400) return;
                _pickLast = id; _pickNotes++;
                if (id == 0) { HoverNote("picked nothing"); return; }
                string at = "";
                var comp = __0.TryCast<Component>();
                if (comp != null) { var p = comp.transform.position; at = $" drawn at {p.x:F0},{p.y:F0}"; }
                string pointer = "";
                var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                var mouse = UnityEngine.InputSystem.Mouse.current;
                if (cam != null && mouse != null)
                {
                    var mp = mouse.position.ReadValue();
                    var w = cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, 0f));
                    pointer = $" pointer {w.x:F0},{w.y:F0}";
                }
                string cls = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(
                    Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(__0.Pointer)));
                var prop = typeof(Il2Cpp.zd).GetProperty("dfdw");
                var r = __0.pyv();
                HoverNote($"picked {id} class {cls} place {__0.dfdw.x:F0},{__0.dfdw.y:F0} (settable {prop?.CanWrite}){at} box {r.x:F0},{r.y:F0} {r.width:F0}x{r.height:F0}{pointer} screen {Screen.width}x{Screen.height}");
            }
            catch (Exception ex) { HoverNote("pick: " + ex.Message); }
        }
        private static int _pickOutFrame = -1, _pickOuts;
        public static void PickOut(MethodBase __originalMethod)
        {
            // Called many times a frame: told once a frame at most, and only near a pick.
            _pickOuts++;
            if (_pickOutFrame == _frame || _pickNotes > 400) return;
            _pickOutFrame = _frame;
            if (_pickLast != 0 && _pickLast != long.MinValue) { _pickNotes++; HoverNote($"{__originalMethod.Name} while {_pickLast} is the picked one ({_pickOuts} calls so far)"); }
        }

        private static bool _infoWatched;
        private static readonly List<string> InfoLog = new List<string>();
        private static string ModFrames()
        {
            // The mod's own methods on the stack: who asked the client for this.
            var st = new System.Diagnostics.StackTrace(2, false);
            var names = new List<string>();
            for (int i = 0; i < st.FrameCount && names.Count < 6; i++)
            {
                var m = st.GetFrame(i)?.GetMethod();
                if (m?.DeclaringType == null) continue;
                string t = m.DeclaringType.FullName ?? "";
                if (t.StartsWith("JondoOpenWorld") || t.StartsWith("Il2Cpp")) names.Add(m.DeclaringType.Name + "." + m.Name);
            }
            return names.Count == 0 ? "the client itself" : string.Join(" < ", names);
        }
        private static void InfoNote(string s) { if (InfoLog.Count > 160) InfoLog.RemoveRange(0, 60); InfoLog.Add($"t{_frame} mode {_mode} {s}"); }
        private static readonly Dictionary<string, int> InfoCalls = new Dictionary<string, int>();
        public static void InfoPre(MethodBase __originalMethod)
        {
            // A method called every frame is told three times and then only counted.
            string k = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            InfoCalls.TryGetValue(k, out int n);
            InfoCalls[k] = n + 1;
            if (n < 3) InfoNote($"{k}() by {ModFrames()}");
        }
        public static void InfoPreId(MethodBase __originalMethod, long __0)
        {
            string k = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            if (__0 <= -AliasBase)
            {
                // Neighbours' actors are many: counted, the first of each method told.
                k += " of neighbours' actors";
                InfoCalls.TryGetValue(k, out int n);
                InfoCalls[k] = n + 1;
                if (n > 0) return;
            }
            InfoNote($"{k}({(__0 > 0 ? "a player" : __0.ToString())}) by {ModFrames()} | {new System.Diagnostics.StackTrace(1, false).ToString().Replace((char)10, '|').Replace((char)13, ' ')}");
        }

        /// <summary>"infowatch 1": tells every call that clears or removes the actors' information; "infowatch": prints them.</summary>
        internal static void InfoWatch(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && a[1] == "1" && !_infoWatched)
            {
                _infoWatched = true;
                int n = 0;
                HarmonyLib.HarmonyMethod H(string name) => new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(name));
                foreach (var t in new[] { typeof(Il2Cpp.eif), typeof(Il2Cpp.eik) })
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    {
                        if (m.ReturnType != typeof(void)) continue;
                        var ps = m.GetParameters();
                        try
                        {
                            if (ps.Length == 0) { _harmony.Patch(m, prefix: H(nameof(InfoPre))); n++; }
                            else if (ps.Length == 1 && ps[0].ParameterType == typeof(long)) { _harmony.Patch(m, prefix: H(nameof(InfoPreId))); n++; }
                        }
                        catch (Exception ex) { sb.AppendLine($"{t.Name}.{m.Name}: {ex.Message}"); }
                    }
                sb.AppendLine($"watching {n} methods that clear the actors' information");
                return;
            }
            foreach (var l in InfoLog) sb.AppendLine(l);
            sb.AppendLine("calls: " + string.Join(", ", InfoCalls.Select(kv => kv.Key + " " + kv.Value)));
            InfoLog.Clear(); InfoCalls.Clear();
        }

        internal static void HoverProbe(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && a[1] == "pick")
            {
                // "hoverprobe pick": what the client's picker reports under the pointer, each time it changes.
                int n = 0;
                foreach (var m in typeof(Il2Cpp.zc).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    var ps = m.GetParameters();
                    try
                    {
                        if (m.Name == "Update" && ps.Length == 1 && ps[0].ParameterType == typeof(Il2Cpp.zd))
                        { _harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(PickPre)))); n++; }
                        else if (ps.Length == 0 && m.ReturnType == typeof(void))
                        { _harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(PickOut)))); n++; }
                    }
                    catch (Exception ex) { sb.AppendLine($"{m.Name}: {ex.Message}"); }
                }
                sb.AppendLine($"watching {n} methods of the picker");
                return;
            }
            if (a.Length > 1 && (a[1] == "1" || a[1] == "2") && !_hoverProbed)
            {
                _hoverProbed = true;
                bool light = a[1] == "1";       // "1": only the handlers' call and answer; "2": the builders and what is thrown too
                var me = typeof(OpenWorldMod);
                HarmonyLib.HarmonyMethod H(string n) => new HarmonyLib.HarmonyMethod(me.GetMethod(n));
                int n = 0;
                foreach (var m in typeof(Il2Cpp.fnl).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    var ps = m.GetParameters();
                    try
                    {
                        if (m.ReturnType == typeof(bool) && ps.Length == 1 && ps[0].ParameterType == typeof(Il2Cpp.csf))
                        {
                            if (light) _harmony.Patch(m, prefix: H(nameof(HoverPre)), postfix: H(nameof(HoverPostBool)));
                            else _harmony.Patch(m, prefix: H(nameof(HoverPre)), postfix: H(nameof(HoverPostBool)), finalizer: H(nameof(HoverFinal)));
                            n++;
                        }
                        else if (!light && m.ReturnType.Name == "IBaseTooltipBuilder")
                        { _harmony.Patch(m, prefix: H(nameof(HoverPreAny)), postfix: H(nameof(HoverPostObj)), finalizer: H(nameof(HoverFinal))); n++; }
                    }
                    catch (Exception ex) { sb.AppendLine($"not watching {m.Name}: {ex.Message}"); }
                }
                sb.AppendLine($"watching {n} methods of the tooltip controller");
                return;
            }
            foreach (var l in HoverLog) sb.AppendLine(l);
            HoverLog.Clear();
        }

        internal static void AliasInfo(string[] a, StringBuilder sb)
        {
            var main = Main();
            var infos = main?.dfjn?.TryCast<Il2Cpp.eif>();
            if (infos == null) { sb.AppendLine("no entity information service"); return; }
            if (a.Length > 1 && a[1] == "methods")
            {
                foreach (var t in new[] { typeof(Il2Cpp.eif), typeof(Il2Cpp.fnk) })
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName))
                        sb.AppendLine($"{t.Name}.{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))}) : {m.ReturnType.Name}");
                foreach (var t in new[] { typeof(Il2Cpp.eif), typeof(Il2Cpp.fnk) })
                    foreach (var p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                        sb.AppendLine($"{t.Name}.{p.Name} : {p.PropertyType.Name}");
                return;
            }
            if (a.Length > 2 && a[1] == "pick")
            {
                // "aliasinfo pick 0|1": the pointer over neighbours' actors left to the client, or given to it (Pick.cs).
                _pickNeighbours = a[2] != "0";
                if (!_pickNeighbours) _hoverAlias = null;
                sb.AppendLine(PickStats());
                return;
            }
            if (a.Length > 2 && a[1] == "keep")
            {
                // "aliasinfo keep 0|1": the client's own resets again, or the actors' information kept (ActorInfo.cs).
                _keepActorInfo = a[2] != "0";
                sb.AppendLine(ActorInfoStats());
                return;
            }
            if (a.Length > 1 && a[1] == "ghosts")
            {
                // "aliasinfo ghosts": where each neighbour's actor is drawn and where the client's picker believes it is.
                var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                if (cam == null) return;
                var dt = typeof(Il2CppCore.Rendering.Entity.Display.EntityDisplay);
                sb.AppendLine($"place settable {dt.GetProperty("dfdw")?.CanWrite}, fhsd settable {dt.GetProperty("fhsd")?.CanWrite}, dgru settable {dt.GetProperty("dgru")?.CanWrite}");
                int told = 0;
                foreach (var al in Aliased.Values.Where(v => v.Map != 0 && v.T != null && v.Placed && Wanted.ContainsKey(v.Map)))
                {
                    if (told >= 12) break;
                    var sprite = al.T.GetComponentInChildren<Il2CppCore.Rendering.Entity.Sprites.EntitySprite>(true);
                    var disp = sprite?.dghn?.dgdc;
                    if (disp == null) { sb.AppendLine($"{al.T.name}: no display"); continue; }
                    var p = al.T.position; var pl = disp.dfdw; var f = disp.fhsd; var g = disp.dgru;
                    var sp = cam.WorldToScreenPoint(p); var gs = cam.WorldToScreenPoint(pl);
                    var box = disp.pyv();
                    sb.AppendLine($"{al.T.name.Substring(al.T.name.IndexOf('-'))}: drawn {p.x:F0},{p.y:F0} (screen {sp.x:F0},{Screen.height - sp.y:F0}) offset {al.Off.x:F0},{al.Off.y:F0} place {pl.x:F0},{pl.y:F0} (screen {gs.x:F0},{Screen.height - gs.y:F0}) fhsd {f.x:F0},{f.y:F0} dgru {g.x:F0},{g.y:F0} box {box.x:F0},{box.y:F0} {box.width:F0}x{box.height:F0} sprite at {sprite.transform.position.x:F0},{sprite.transform.position.y:F0}");
                    told++;
                }
                return;
            }
            if (a.Length > 1 && a[1] == "held")
            {
                // "aliasinfo held": the ids the service holds information for.
                var dict = infos.dnlr;
                var keys = new List<long>();
                foreach (var kv in dict) keys.Add(kv.Key);
                keys.Sort();
                sb.AppendLine($"information held for {keys.Count} ids: {keys.Count(k => k <= -AliasBase)} of neighbours' actors, {keys.Count(k => k > -AliasBase && k < 0)} other negative, {keys.Count(k => k > 0)} positive");
                sb.AppendLine("negative: " + string.Join(" ", keys.Where(k => k < 0).Take(60)));
                return;
            }
            if (a.Length > 1 && a[1] == "here")
            {
                // "aliasinfo here": where on the screen the current map's own monsters and NPCs stand.
                var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
                if (cam == null || _entitiesRoot == null) return;
                for (int i = 0; i < _entitiesRoot.childCount; i++)
                {
                    var t = _entitiesRoot.GetChild(i);
                    if (!t.name.StartsWith("entity_character_-") || AliasMapOf(t.name) != 0) continue;
                    bool any = false; var b = new Bounds();
                    foreach (var r in t.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!r.enabled || r.forceRenderingOff) continue;
                        if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
                    }
                    if (!any) continue;
                    var sp = cam.WorldToScreenPoint(b.center);
                    if (sp.x < 0 || sp.y < 0 || sp.x > Screen.width || sp.y > Screen.height) continue;
                    sb.AppendLine($"own {t.name.Substring("entity_character_".Length)} screen {sp.x:F0},{Screen.height - sp.y:F0}");
                }
                return;
            }
            int aliases = 0, aliasWith = 0, real = 0, realWith = 0, shown = 0;
            foreach (var (id, name) in EntityIds())
            {
                bool alias = id <= -AliasBase;
                object info = null; string err = null;
                try { info = infos.yfz(id); } catch (Exception ex) { err = ex.GetType().Name; }
                bool has = info != null;
                if (alias) { aliases++; if (has) aliasWith++; } else { real++; if (has) realWith++; }
                if (shown++ < 14 || (a.Length > 1 && a[1] == "all")) sb.AppendLine($"  {name}: information {(has ? "kept" : err ?? "none")}");
            }
            sb.AppendLine($"neighbours' actors {aliases}, with their information {aliasWith}; the map's own {real}, with theirs {realWith}");
            sb.AppendLine(ActorInfoStats());
            sb.AppendLine(PickStats());
        }
    }
}
