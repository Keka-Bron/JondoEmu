using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppCore.Rendering;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// A map's animated things that can be used (a well, a zaap, a field's wheat) are built unseen and shown when the
    /// server says in what state each one stands, and it says so for the current map only. On the maps round it
    /// they were missing, and came into sight the moment the player stepped onto their map. A neighbour's are shown
    /// as they stand in the map's own data, save the ones the game itself kept unseen when that map was last the
    /// current one.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _showStated = true;
        private const string AnimatedPrefix = "entity_animated_element_";
        private const int ElementTries = 12;
        private static readonly HashSet<string> ElementsLeftOff = new HashSet<string>();
        private static readonly Dictionary<IntPtr, int> ElementsAsked = new Dictionary<IntPtr, int>();
        private static int _elementTurn, _elementFastTurn;
        // A neighbour placed a moment ago is looked at every other frame for a while: in its turn among a dozen
        // maps, its well or its wheat came into sight up to a second after its ground.
        private static readonly Dictionary<long, (IntPtr root, int since, bool done)> ElementsFresh = new Dictionary<long, (IntPtr, int, bool)>();
        private static readonly List<long> ElementsFirst = new List<long>();
        public static int ElementsShown, ElementsKeptOff, ElementsFast;

        /// <summary>The element's own id when the name is that of a thing that can be used (the plain decor's are negative).</summary>
        private static bool IsStatedName(string name)
        {
            if (name == null || !name.StartsWith(AnimatedPrefix)) return false;
            int cut = name.LastIndexOf('_');
            return cut > AnimatedPrefix.Length && cut + 1 < name.Length && name[cut + 1] != '-';
        }

        /// <summary>Every few frames, one neighbour: its usable animated things that have a picture are shown.</summary>
        internal static void ElementTick()
        {
            if (!_showStated || _mode == 0 || ByMap.Count == 0 || _frame % 2 != 0) return;
            try
            {
                var maps = ByMap.Where(kv => Alive(kv.Value) && Placed.Contains(kv.Value.Pointer) && kv.Key != _centerId && kv.Key != _handoffId)
                    .Select(kv => kv.Key).OrderBy(id => id).ToList();
                if (maps.Count == 0) return;
                if (ElementsFresh.Count > 256) foreach (var k in ElementsFresh.Keys.Where(k => !ByMap.ContainsKey(k)).ToList()) ElementsFresh.Remove(k);
                ElementsFirst.Clear();
                foreach (long id in maps)
                {
                    IntPtr root = ByMap[id].Pointer;
                    if (!ElementsFresh.TryGetValue(id, out var f) || f.root != root) ElementsFresh[id] = f = (root, _frame, false);
                    if (!f.done) ElementsFirst.Add(id);
                }
                bool fast = ElementsFirst.Count > 0;
                if (!fast && _frame % 4 != 0) return;
                long mapId = fast ? ElementsFirst[_elementFastTurn++ % ElementsFirst.Count] : maps[_elementTurn++ % maps.Count];
                var r = ByMap[mapId];
                int pending = 0;
                if (fast) ElementsFast++;
                if (ElementsAsked.Count > 8192) ElementsAsked.Clear();
                void Roots(Transform root)
                {
                    if (!Alive(root)) return;
                    foreach (var c in ChildrenOf(root))
                    {
                        string cn;
                        try { cn = NameCached(c); } catch { continue; }
                        if (cn != "AnimatedObjectRoot") continue;
                        foreach (var o in ChildrenOf(c))
                        {
                            if (ElementsAsked.TryGetValue(o.Pointer, out int tries) && tries >= ElementTries) continue;
                            string name;
                            try { name = NameCached(o); } catch { continue; }
                            if (!IsStatedName(name)) { ElementsAsked[o.Pointer] = ElementTries; continue; }
                            if (ElementsLeftOff.Contains(name)) { ElementsAsked[o.Pointer] = ElementTries; ElementsKeptOff++; continue; }
                            var rend = o.GetComponent<MeshRenderer>();
                            // The looks every other frame do not use up its tries.
                            int next = fast ? tries : tries + 1;
                            if (rend == null) { ElementsAsked[o.Pointer] = next; pending++; continue; }
                            if (EnabledOf(rend)) { ElementsAsked[o.Pointer] = ElementTries; continue; }
                            // Its picture is built a while after the map is drawn: asked again until it is there.
                            var mf = o.GetComponent<MeshFilter>();
                            var mesh = mf != null ? mf.sharedMesh : null;
                            if (mesh == null || mesh.vertexCount == 0 || rend.sharedMaterial == null) { ElementsAsked[o.Pointer] = next; pending++; continue; }
                            rend.enabled = true;
                            ElementsAsked[o.Pointer] = ElementTries;
                            ElementsShown++;
                        }
                    }
                }
                var (ra, rb) = MapRoots(r);
                Roots(ra);
                if (rb != null && (ra == null || rb.Pointer != ra.Pointer)) Roots(rb);
                if (OtherRoots.TryGetValue(mapId, out var list))
                    foreach (var t in list) if (t != null && (ra == null || t.Pointer != ra.Pointer) && (rb == null || t.Pointer != rb.Pointer)) Roots(t);
                if (fast)
                {
                    // Its things are made a few frames after it is placed: nothing left to wait for counts only then.
                    var f = ElementsFresh[mapId];
                    int age = _frame - f.since;
                    if ((pending == 0 && age > 40) || age > 150) ElementsFresh[mapId] = (f.root, f.since, true);
                }
            }
            catch (Exception ex) { if (_frame % 300 == 0) MelonLoader.MelonLogger.Warning("[OpenWorld] elements: " + ex.Message); }
        }

        /// <summary>The current map's own things as the player leaves it: which ones the game kept unseen.</summary>
        private static void NoteElementsLeft(List<Transform> adopted)
        {
            if (!_showStated) return;
            foreach (var t in adopted)
            {
                if (t == null) continue;
                string name = t.name;
                if (!IsStatedName(name)) continue;
                var rend = t.GetComponent<MeshRenderer>();
                if (rend == null) continue;
                if (rend.enabled) ElementsLeftOff.Remove(name); else ElementsLeftOff.Add(name);
            }
            if (ElementsLeftOff.Count > 20000) ElementsLeftOff.Clear();
        }

        internal static string ElementStats() => $"usable animated things of the neighbours {_showStated}: shown {ElementsShown} ({ElementsFast} looks at maps just placed), kept unseen as the game left them {ElementsKeptOff} (known {ElementsLeftOff.Count})";
    }
}
