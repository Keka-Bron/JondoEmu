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
    /// the server says the state for the current map's only, and the game plays that animation. A neighbour's were
    /// shown with the animator's first animation, whichever it was: for a field of wheat the passage from growing
    /// to cut, so every field stood cut on the maps around and grew the moment the player stepped onto its map.
    /// A neighbour's are shown full (state 0), as the server states nearly all of them; the ones the player left
    /// in another state are the game's own sprites and keep it (Elements.cs).
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _elementStates = true;
        private const string FullState = "AnimState0_0";
        private static readonly Dictionary<string, bool> HasFullState = new Dictionary<string, bool>();    // by the picture's number
        public static int ElementsStated, ElementStateErrors;

        /// <summary>A neighbour's usable thing about to be shown: its full state, when its animator has one.</summary>
        private static void StateAsFull(Transform o, string name)
        {
            if (!_elementStates) return;
            try
            {
                // "entity_animated_element_<picture>_<element>": things of one picture share their animations.
                int cut = name.LastIndexOf('_');
                string picture = name.Substring(AnimatedPrefix.Length, cut - AnimatedPrefix.Length);
                if (HasFullState.TryGetValue(picture, out bool known) && !known) return;
                var an = o.GetComponent<Animator2D>();
                if (an == null) return;
                if (!known)
                {
                    var list = an.definition?.animations;
                    if (list == null) return;
                    bool has = false;
                    foreach (var x in list) if (x != null && x.name == FullState) { has = true; break; }
                    if (HasFullState.Count > 4000) HasFullState.Clear();
                    HasFullState[picture] = has;
                    if (!has) return;
                }
                if (an.fljj == FullState) return;
                // As the game does on the server's word: looping, from its first frame.
                an.bnry(FullState, true, false, 0);
                ElementsStated++;
            }
            catch { ElementStateErrors++; }
        }

        /// <summary>Console "animstate text": the animator of every object whose name holds the text.</summary>
        internal static void AnimStateCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && (a[1] == "0" || a[1] == "1")) _elementStates = a[1] == "1";
            if (a.Length < 2 || a[1] == "0" || a[1] == "1")
            {
                sb.AppendLine($"neighbours' usable things shown full {_elementStates}: {ElementsStated} set, {ElementStateErrors} failed, {HasFullState.Count(kv => kv.Value)} pictures with a full state, {HasFullState.Count(kv => !kv.Value)} without");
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
