using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Services.Entities.EntityIconService.Icons;

namespace JondoOpenWorld
{
    /// <summary>
    /// The icons over entities (a quest to give, an archmonster in a group) are placed by the client over the
    /// entity's cell at a height worked out for its own zoom: at the open world's wider zoom the icon came down to
    /// the entity's feet, under a group or beside an NPC, and looked like an icon with nobody under it. Each frame
    /// every icon is put over the top of its entity's sprite, wherever the entity stands (a neighbour's actor
    /// included).
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _fixIcons = true;
        private const float IconGap = 12f;
        private const int IconQueue = 4500;
        private static readonly HashSet<IntPtr> IconsRaised = new HashSet<IntPtr>();
        private static EntityIconContainer[] _iconContainers = Array.Empty<EntityIconContainer>();
        private static readonly Dictionary<string, Transform> EntityByName = new Dictionary<string, Transform>();
        private static int _iconsListed = -1000;
        public static int IconsPlaced, IconErrors;

        // A quest mark ("!" or "?") is a child of its NPC. When an actor of a neighbour map leaves the view the
        // client lets its mark go to the scene root still drawn, at the world's origin: the middle of the map the
        // player stands on, an "!" with nobody under it. Marks without a parent are hidden, and shown again when
        // the client gives them to an NPC.
        private const string QuestMarkPrefix = "Assets/Content/Graphics/quest/";
        private static readonly List<Renderer> LostMarks = new List<Renderer>();
        public static int MarksHidden;

        private static void HideLostQuestMarks()
        {
            for (int i = LostMarks.Count - 1; i >= 0; i--)
            {
                var r = LostMarks[i];
                if (!Alive(r)) { LostMarks.RemoveAt(i); continue; }
                if (r.transform.parent == null) continue;
                r.enabled = true;
                LostMarks.RemoveAt(i);
            }
            for (int s = 0; s < UnityEngine.SceneManagement.SceneManager.sceneCount; s++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (var go in scene.GetRootGameObjects())
                {
                    if (!go.activeSelf || !go.name.StartsWith(QuestMarkPrefix, StringComparison.Ordinal)) continue;
                    var r = go.GetComponent<Renderer>();
                    if (!Alive(r) || !r.enabled) continue;
                    r.enabled = false;
                    LostMarks.Add(r);
                    MarksHidden++;
                }
            }
        }

        internal static void IconTick()
        {
            if (!_fixIcons || _mode == 0 || !Alive(_entitiesRoot)) return;
            if (_frame - _iconsListed >= 30)
            {
                _iconsListed = _frame;
                _iconContainers = UnityEngine.Object.FindObjectsOfType<EntityIconContainer>();
                // The icon's sprite keeps the first transparent queue: under the open world's ground, which the
                // mod draws at later queues to order the maps, it was hidden. Each icon gets a queue over everything.
                foreach (var box in _iconContainers)
                    foreach (var sr in box.GetComponentsInChildren<SpriteRenderer>(true))
                        if (IconsRaised.Add(sr.Pointer)) sr.material.renderQueue = IconQueue;
                EntityByName.Clear();
                for (int i = 0; i < _entitiesRoot.childCount; i++)
                {
                    var c = _entitiesRoot.GetChild(i);
                    EntityByName[c.name] = c;
                }
                HideLostQuestMarks();
            }
            foreach (var box in _iconContainers)
            {
                try
                {
                    if (!Alive(box)) continue;
                    var entity = box.dnre;
                    long id = entity != null ? entity.dgdl : 0;
                    if (id == 0 || !EntityByName.TryGetValue("entity_character_" + id, out var t) || !Alive(t)) continue;
                    var rend = t.GetComponent<Renderer>();
                    if (!Alive(rend)) continue;
                    var top = rend.bounds.max.y;
                    var at = PositionOf(t);
                    var bt = box.transform;
                    var now = PositionOf(bt);
                    float x = at.x, y = top + IconGap;
                    if (Math.Abs(now.x - x) > 0.5f || Math.Abs(now.y - y) > 0.5f) { bt.position = new Vector3(x, y, now.z); IconsPlaced++; }
                }
                catch (Exception ex) { if (IconErrors++ < 3) MelonLogger.Warning("[OpenWorld] icon: " + ex.Message); }
            }
        }
    }
}
