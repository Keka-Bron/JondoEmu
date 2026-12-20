using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Il2CppAnkama.Animations;

namespace JondoOpenWorld
{
    /// <summary>
    /// The state of a map's usable animated things (a field's wheat grown or cut, a door open or shut). Each one's
    /// animator holds one animation per state ("AnimState0_0", "AnimState1_0", ...) and the passages between them;
    /// the server says the state of the current map's things, and the game plays that animation. A neighbour's were
    /// shown with the animator's first animation, whichever it was: for a field of wheat the passage from growing
    /// to cut, so every field stood cut on the maps around and grew the moment the player stepped onto its map.
    /// The server now tells the state of a neighbour's things when the mod asks for the map, and each change of it
    /// while the map is watched, in a StatedMapUpdateEvent (OpenWorldView) that begins with a map header (an
    /// entry with no element): the mod takes those (the client's own handler never sees them) and plays the told
    /// state. The client also builds that message itself from every map's complementary information, with no
    /// header: that one is the current map's own and must reach the game, or its things stay hidden and cannot
    /// be clicked (12/12 to 20/12 no field, tree or chest could be used by a click). A thing it was
    /// told nothing of is shown full (state 0). The ones the player left in another state are the game's own
    /// sprites and keep it (Elements.cs) until the server tells another. Each message begins with the map its things
    /// are of: maps made from one model share their elements' ids (Incarnam's fields side by side carry the same
    /// wheat, element for element), so a state is kept by map and element.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _elementStates = true;
        private const string FullState = "AnimState0_0";
        private static readonly Dictionary<string, bool> HasState = new Dictionary<string, bool>();    // picture + animation -> has it
        private static readonly Dictionary<(long map, int element), int> ToldStates = new Dictionary<(long, int), int>();             // the state the server told
        private static readonly Dictionary<(long map, int element), Transform> StatedThings = new Dictionary<(long, int), Transform>(); // its sprite on a neighbour
        public static int ElementsStated, ElementStateErrors, StatesTold, StatesShownAtOnce;

        private static int ElementOf(string name)
        {
            int cut = name.LastIndexOf('_');
            return cut > 0 && int.TryParse(name.Substring(cut + 1), out int id) ? id : 0;
        }

        /// <summary>A neighbour's usable thing about to be shown: the state the server told for it, or full.</summary>
        private static void StateAsTold(long map, Transform o, string name)
        {
            if (!_elementStates) return;
            int element = ElementOf(name);
            if (element > 0)
            {
                if (StatedThings.Count > 8192) StatedThings.Clear();
                StatedThings[(map, element)] = o;
            }
            PlayState(o, name, element > 0 && ToldStates.TryGetValue((map, element), out int told) ? told : 0);
        }

        /// <summary>The animation of a state, looping from its first frame (as the game does on the server's word).</summary>
        private static void PlayState(Transform o, string name, int state)
        {
            try
            {
                // "entity_animated_element_<picture>_<element>": things of one picture share their animations.
                int cut = name.LastIndexOf('_');
                string picture = name.Substring(AnimatedPrefix.Length, cut - AnimatedPrefix.Length);
                string wanted = state == 0 ? FullState : "AnimState" + state + "_0";
                string key = picture + "/" + wanted;
                if (HasState.TryGetValue(key, out bool known) && !known)
                {
                    if (state == 0) return;
                    wanted = FullState; key = picture + "/" + wanted;
                    if (HasState.TryGetValue(key, out known) && !known) return;
                }
                var an = o.GetComponent<Animator2D>();
                if (an == null) return;
                if (!HasState.ContainsKey(key))
                {
                    var list = an.definition?.animations;
                    if (list == null) return;
                    bool has = false;
                    foreach (var x in list) if (x != null && x.name == wanted) { has = true; break; }
                    if (HasState.Count > 8000) HasState.Clear();
                    HasState[key] = has;
                    if (!has) { if (state != 0) PlayState(o, name, 0); return; }
                }
                if (an.fljj == wanted) return;
                an.bnry(wanted, true, false, 0);
                ElementsStated++;
            }
            catch { ElementStateErrors++; }
        }

        /// <summary>
        /// The server's word on the things of the maps around (OpenWorldView: a map asked for, or a change on a
        /// watched one). Kept for the things not shown yet; the ones shown play it now. The client never gets it:
        /// it would look for those things on its own map.
        /// </summary>
        public static bool NeighbourStatesPrefix(Il2Cpp.iwj __0)
        {
            bool header = false;
            try
            {
                var list = __0?.frry;
                if (list == null) return true;
                long map = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    var e = list[i];
                    if (e == null) continue;
                    int element = e.gafs, state = e.gaft;
                    // The first names the map: no element, the map's id where the cell goes.
                    if (element < 0) { map = (uint)e.gafr; header = true; continue; }
                    if (!header) return true;   // the client's own, from the map's jss: the game's to play
                    if (map == 0) continue;
                    if (ToldStates.Count > 50000) ToldStates.Clear();
                    ToldStates[(map, element)] = state;
                    StatesTold++;
                    if (!_elementStates || !StatedThings.TryGetValue((map, element), out var o)) continue;
                    if (!Alive(o)) { StatedThings.Remove((map, element)); continue; }
                    string name;
                    try { name = NameCached(o); } catch { continue; }
                    PlayState(o, name, state);
                    StatesShownAtOnce++;
                }
            }
            catch { ElementStateErrors++; return !header; }
            return false;
        }

        /// <summary>The map left: its things are the game's own sprites now drawn by its copy, told like any neighbour's.</summary>
        private static void NoteStatedThings(long map, List<Transform> things)
        {
            foreach (var o in things)
            {
                string name;
                try { name = NameCached(o); } catch { continue; }
                if (!IsStatedName(name)) continue;
                int element = ElementOf(name);
                if (element > 0) StatedThings[(map, element)] = o;
            }
        }

        internal static void PatchNeighbourStates(HarmonyLib.Harmony h)
        {
            var prefix = new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(NeighbourStatesPrefix)));
            foreach (var m in typeof(Il2Cpp.eor).GetMethods())
            {
                var ps = m.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(Il2Cpp.iwj)) continue;
                try { h.Patch(m, prefix: prefix); Patched.Add("states:" + m.Name); }
                catch (Exception ex) { MelonLoader.MelonLogger.Warning("[OpenWorld] neighbour states: " + ex.Message); }
            }
        }

        /// <summary>Console "animstate text": the animator of every object whose name holds the text.</summary>
        internal static void AnimStateCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && (a[1] == "0" || a[1] == "1")) _elementStates = a[1] == "1";
            if (a.Length < 2 || a[1] == "0" || a[1] == "1")
            {
                sb.AppendLine($"neighbours' usable things shown as told {_elementStates}: {ElementsStated} set, {ElementStateErrors} failed, {StatesTold} states told ({ToldStates.Count} things, {StatesShownAtOnce} played at once), {StatedThings.Count} things known, {HasState.Count(kv => kv.Value)} picture states found, {HasState.Count(kv => !kv.Value)} without");
                sb.AppendLine("animstate 0|1 | animstate <name part> [names] | animstate <name part> call <method> [args]");
                return;
            }
            bool names = a.Length > 2 && a[2] == "names";
            int found = 0;
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t == null || !t.name.Contains(a[1])) continue;
                var an = t.GetComponent<Animator2D>();
                if (an == null) continue;
                if (++found > 12) break;
                if (a.Length > 3 && a[2] == "call")
                {
                    // "animstate text call method [args]": tries one of the animator's own calls on it.
                    try
                    {
                        var m = typeof(Animator2D).GetMethods().FirstOrDefault(x => x.Name == a[3] && x.GetParameters().Length == a.Length - 4);
                        if (m == null) sb.AppendLine("  no such method with that many arguments");
                        else
                        {
                            var ps = m.GetParameters();
                            var args = new object[ps.Length];
                            for (int k = 0; k < ps.Length; k++)
                            {
                                string v = a[4 + k]; var pt = ps[k].ParameterType;
                                args[k] = pt == typeof(string) ? v : pt == typeof(bool) ? v == "1" : pt == typeof(int) ? int.Parse(v)
                                        : pt == typeof(float) ? float.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : null;
                            }
                            var back = m.Invoke(an, args);
                            if (m.ReturnType != typeof(void)) sb.AppendLine("  returned " + back);
                        }
                    }
                    catch (Exception ex) { sb.AppendLine("  call failed: " + (ex.InnerException ?? ex).Message); }
                }
                string root = "?";
                for (var p = t.parent; p != null; p = p.parent) if (p.name.StartsWith("map_")) { root = p.name; break; }
                var r = t.GetComponent<MeshRenderer>();
                var mf = t.GetComponent<MeshFilter>();
                var def = an.definition;
                sb.Append($"{root}/{t.name} renderer {(r == null ? "none" : r.enabled ? "on" : "off")} mesh {(mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : -1)}v");
                sb.Append($" | def {(def != null ? def.name : "none")} default '{def?.defaultAnimationName}' loops {def?.defaultAnimationLoops}");
                string S(Func<string> f) { try { return f() ?? "null"; } catch (Exception ex) { return "!" + ex.GetType().Name; } }
                sb.Append($" | eavy '{S(() => an.eavy)}' eawe '{S(() => an.eawe)}' eawg '{S(() => an.eawg)}' eawx '{S(() => an.eawx)}' fljj '{S(() => an.fljj)}' fljm '{S(() => an.fljm)}' fljp '{S(() => an.fljp)}'");
                sb.Append($" | eawf {S(() => an.eawf.ToString())} eawk {S(() => an.eawk.ToString())} eawp {S(() => an.eawp.ToString())} flji {S(() => an.flji.ToString())} fljk {S(() => an.fljk.ToString())} fljl {S(() => an.fljl.ToString())}");
                sb.Append($" | eawh '{S(() => an.eawh?.name)}' eawj '{S(() => an.eawj?.name)}' eawi {S(() => an.eawi.ToString("0.##"))} eawm {S(() => an.eawm.ToString("0.##"))}");
                sb.AppendLine($" | flags {S(() => $"{an.eavv},{an.eavz},{an.eawa},{an.eawb},{an.eawc},{an.eawd},{an.eawl},{an.eawo},{an.eawt},{an.eaxc}")}");
                if (names && def?.animations != null)
                    sb.AppendLine("    animations: " + string.Join(", ", def.animations.Select(x => x?.name ?? "null")));
            }
            sb.AppendLine($"{found} found");
        }
    }
}
