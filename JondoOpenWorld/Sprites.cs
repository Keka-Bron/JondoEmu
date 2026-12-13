using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppCore.Rendering;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// The interactive elements of a map (doors, levers, resources: renderers named by their element id) draw
    /// with materials the client takes over when it loads that map itself, from the copy that stood in for it.
    /// When the player walks off, the client takes each sprite's texture off those materials, and the copy shown
    /// again in its place drew the elements as white rectangles until the map was loaded anew (seconds, or for
    /// good). The shadow's sprites are noted when it is made; after the next map change the ones left without
    /// their texture get a material of their own that has it.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _keepSprites = true;
        private sealed class SpriteNote { public Renderer Rend; public (int prop, Texture tex)[] Texs; public Material Own; }
        private static readonly Dictionary<long, List<SpriteNote>> SpritesOf = new Dictionary<long, List<SpriteNote>>();
        private static readonly List<Material> SpriteMaterials = new List<Material>();
        public static int SpritesNoted, SpritesMended;

        private static bool IsElementName(string n)
        {
            if (string.IsNullOrEmpty(n) || n.Length < 4) return false;
            foreach (char ch in n) if (ch < '0' || ch > '9') return false;
            return true;
        }

        private static void NoteSprites(long mapId, MapRenderer r)
        {
            if (!_keepSprites || r == null) return;
            var list = new List<SpriteNote>();
            foreach (var root in new[] { r.dfkh, r.dfkn })
            foreach (var rend in root == null ? new MeshRenderer[0] : (MeshRenderer[])root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (rend == null || !IsElementName(rend.gameObject.name)) continue;
                var m = rend.sharedMaterial;
                if (m == null) continue;
                var texs = m.GetTexturePropertyNameIDs().Select(p => (p, m.GetTexture(p))).Where(x => x.Item2 != null).ToArray();
                if (texs.Length == 0) continue;
                list.Add(new SpriteNote { Rend = rend, Texs = texs });
            }
            if (list.Count > 0) SpritesOf[mapId] = list; else SpritesOf.Remove(mapId);
            SpritesNoted += list.Count;
        }

        /// <summary>The client's own elements the shadow took over (AdoptObjects): their sprites, before the client lets them go.</summary>
        // Noted in the next frame: the step that takes them over is the client's first load step (15-30 ms), and
        // the client lets the sprites go at its reset, 5-6 frames after it.
        private static long _adoptedMap; private static List<Transform> _adoptedLater; private static int _adoptedFrame;
        private static void NoteAdopted(long mapId, List<Transform> adopted)
        {
            if (!_keepSprites || adopted.Count == 0) return;
            if (_adoptedLater != null && _adoptedLater.Count > 0) NoteAdoptedNow(_adoptedMap, _adoptedLater);
            _adoptedMap = mapId; _adoptedLater = adopted; _adoptedFrame = Time.frameCount;
        }
        private static void NoteAdoptedLater()
        {
            // Unity's own count: the mod's _frame moves on in LateUpdate, after the load step of the same frame.
            if (_adoptedLater == null || Time.frameCount == _adoptedFrame) return;
            long t = Clock();
            var l = _adoptedLater; _adoptedLater = null;
            NoteAdoptedNow(_adoptedMap, l);
            Spend("sprites.adopted", t);
        }
        private static void NoteAdoptedNow(long mapId, List<Transform> adopted)
        {
            if (!SpritesOf.TryGetValue(mapId, out var list)) SpritesOf[mapId] = list = new List<SpriteNote>();
            list.RemoveAll(n => !Alive(n.Rend));
            foreach (var t in adopted)
            {
                if (t == null) continue;
                foreach (var rend in t.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var m = rend.sharedMaterial;
                    if (m == null) continue;
                    var texs = m.GetTexturePropertyNameIDs().Select(p => (p, m.GetTexture(p))).Where(x => x.Item2 != null).ToArray();
                    if (texs.Length == 0) continue;
                    list.Add(new SpriteNote { Rend = rend, Texs = texs });
                    SpritesNoted++;
                }
            }
        }

        private static void SpritesTick()
        {
            NoteAdoptedLater();
            if (!_keepSprites || SpritesOf.Count == 0) return;
            int since = _frame - _recentredFrame;
            if (since < 1 || since > 240 || (since > 8 && since % 8 != 0))
            {
                if (_frame % 600 == 0) ForgetSprites();
                return;
            }
            long t0 = Clock();
            foreach (var (id, notes) in SpritesOf)
            {
                if (id == _shadowId || !ByMap.ContainsKey(id)) continue;      // only a copy drawn again
                if (_whiteWatchLeft > 0 && since <= 8)
                    MelonLoader.MelonLogger.Msg($"[OpenWorld] sprites f{_frame} map {id}: " + string.Join(" ", notes.Select(n => !Alive(n.Rend) ? "dead" :
                        n.Rend.gameObject.name + (n.Rend.sharedMaterial == null ? ":nomat" : n.Texs.Any(x => n.Rend.sharedMaterial.GetTexture(x.prop) == null) ? ":bare" : ":ok"))));
                foreach (var n in notes)
                {
                    if (n.Own != null || !Alive(n.Rend)) continue;
                    var m = n.Rend.sharedMaterial;
                    if (m == null || !n.Texs.Any(x => x.tex != null && m.GetTexture(x.prop) == null)) continue;
                    var own = new Material(m) { name = "OpenWorld sprite" };
                    foreach (var (prop, tex) in n.Texs) if (tex != null) own.SetTexture(prop, tex);
                    n.Rend.sharedMaterial = own;
                    n.Own = own;
                    SpriteMaterials.Add(own);
                    SpritesMended++;
                }
            }
            Spend("sprites", t0);
        }

        internal static void SpritesCommand(System.Text.StringBuilder sb)
        {
            sb.AppendLine($"element sprites: on {_keepSprites}, noted {SpritesNoted}, mended {SpritesMended}, shadow {_shadowId}, recentred {_recentredFrame} now {_frame}");
            foreach (var (id, notes) in SpritesOf)
            {
                int alive = notes.Count(n => Alive(n.Rend)), bare = 0;
                foreach (var n in notes)
                {
                    if (!Alive(n.Rend)) continue;
                    var m = n.Rend.sharedMaterial;
                    if (m != null && n.Texs.Any(x => x.tex != null && m.GetTexture(x.prop) == null)) bare++;
                }
                sb.AppendLine($"  {id}: {notes.Count} noted ({string.Join(" ", notes.Take(6).Select(n => Alive(n.Rend) ? n.Rend.gameObject.name : "dead"))}), alive {alive}, without texture now {bare}, drawn {ByMap.ContainsKey(id)}");
            }
        }

        /// <summary>The notes of maps no longer drawn go, with the materials made for them.</summary>
        private static void ForgetSprites()
        {
            foreach (var id in SpritesOf.Keys.Where(id => id != _shadowId && !ByMap.ContainsKey(id)).ToList())
            {
                foreach (var n in SpritesOf[id])
                    if (n.Own != null) { SpriteMaterials.Remove(n.Own); UnityEngine.Object.Destroy(n.Own); }
                SpritesOf.Remove(id);
            }
        }
    }
}
