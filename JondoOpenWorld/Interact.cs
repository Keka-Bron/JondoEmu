using System;
using System.Linq;
using MelonLoader;
using UnityEngine;

namespace JondoOpenWorld
{
    /// <summary>
    /// A click on an actor of a drawn neighbour (an alias, Actors.cs) walks to that map and then acts on the real
    /// actor the way a click on it would on the current map:
    /// - an NPC is talked to at once (the client sends iov {action 3, map, npc} without walking: eaa.uov);
    /// - a monster group becomes the walk's target (RoleplayMovementService eoo.dpjv, set by bajo; the entity comes from the object's EntitySprite) and the
    ///   character walks to its cell; the client sends the attack (hqa, eoo.bajt) when the walk ends;
    /// - a player is walked to.
    /// The real actor is the one standing where the alias stood (a roaming group may have stepped: the nearest
    /// within three cells). Its kind comes from the server's id ranges (ActorIds): NPCs -999999..-20000, monster
    /// groups -1000000 and below, players above 0.
    /// </summary>
    public partial class OpenWorldMod
    {
        private const long FirstNpc = -20000, LastNpc = -999999, FirstGroup = -1000000;
        public static int Talks, Attacks, WalksToActor, AliasClicks;

        /// <summary>
        /// The neighbour's actor drawn under a point, or null: the smallest one whose sprite covers it. Only the
        /// actors standing near the point are measured (where each was left is known without asking the game).
        /// </summary>
        private static AliasActor AliasUnder(Vector3 w)
        {
            if (_mode == 0 || !_liveActors) return null;
            AliasActor best = null;
            float bestArea = float.MaxValue;
            foreach (var a in Aliased.Values)
            {
                if (a.Map == 0 || !a.Placed || Math.Abs(w.x - a.At.x) > 220f || w.y < a.At.y - 120f || w.y > a.At.y + 420f) continue;
                if (!Alive(a.T) || !Wanted.ContainsKey(a.Map) || !a.T.gameObject.activeInHierarchy) continue;
                bool any = false;
                var b = new Bounds();
                foreach (var r in a.T.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled || r.forceRenderingOff) continue;
                    if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
                }
                if (!any || w.x < b.min.x || w.x > b.max.x || w.y < b.min.y || w.y > b.max.y) continue;
                float area = b.size.x * b.size.y;
                if (area < bestArea) { bestArea = area; best = a; }
            }
            return best;
        }

        /// <summary>Where the alias clicked on stands (its feet), or null.</summary>
        private static Vector3? AliasAt(Vector3 w)
        {
            var best = AliasUnder(w);
            if (best == null) return null;
            AliasClicks++;
            MelonLogger.Msg($"[OpenWorld] click on an actor of {best.Map}");
            return new Vector3(best.T.position.x, best.T.position.y, 0);
        }

        /// <summary>The id an entity's name ends with (entity_character_-20003), or 0.</summary>
        private static long IdOf(string name)
        {
            int i = name.LastIndexOf('_');
            return i >= 0 && long.TryParse(name.Substring(i + 1), out long id) ? id : 0;
        }

        /// <summary>
        /// Acts on the real actor standing at (or, for a group, nearest to) the point: true when done, false when
        /// there is nothing to do but walk there, null when the map's actors are not shown yet.
        /// </summary>
        private static bool? ActOn(Il2CppCore.Rendering.MapRenderer main, Vector3 at)
        {
            if (_entitiesRoot == null) return null;
            var player = Player();
            Transform found = null;
            long foundId = 0;
            float bestD = 3 * 86f;
            for (int i = 0; i < _entitiesRoot.childCount; i++)
            {
                var c = _entitiesRoot.GetChild(i);
                if (c == player || !c.gameObject.activeInHierarchy || !c.name.StartsWith("entity_character_")) continue;
                long id = IdOf(c.name);
                if (id == 0 || id <= -AliasBase) continue;
                float d = Vector2.Distance(c.position, at);
                if (d < bestD) { bestD = d; found = c; foundId = id; }
            }
            if (found == null) return null;
            int cell = Il2Cpp.oh.oxa(found.position);
            if (cell < 0) return false;
            int aliasCell = Il2Cpp.oh.oxa(at);
            if (aliasCell != cell) MelonLogger.Msg($"[OpenWorld] the actor stood on cell {aliasCell} as an alias and stands on {cell}");
            if (foundId <= FirstNpc && foundId >= LastNpc) return Talk(main, foundId);
            if (foundId <= FirstGroup) return Attack(main, found, foundId, cell);
            WalksToActor++;
            _goal = new Vector3(found.position.x, found.position.y, 0);     // the walk goes to its cell
            return false;
        }

        private static bool Talk(Il2CppCore.Rendering.MapRenderer main, long npc)
        {
            var connection = main?.dfjw?.TryCast<Il2Cpp.ecj>();
            if (connection == null) return false;
            var talk = new Il2Cpp.iov();
            talk.ejet = 3;                  // NpcActionId: talk
            talk.ejev = main.dfkf;          // NpcMapId
            talk.ejex = (int)npc;           // NpcId
            connection.vrb(talk.Cast<Il2CppGoogle.Protobuf.IMessage>());
            Talks++;
            MelonLogger.Msg($"[OpenWorld] talk to the NPC {npc} of {main.dfkf}");
            return true;
        }

        private static bool Attack(Il2CppCore.Rendering.MapRenderer main, Transform t, long group, int cell)
        {
            var move = Movement();
            var entity = EntityOf(t, group);
            if (move == null || entity == null) return false;
            move.bajm();
            move.bajo(entity);
            move.bajr(Il2CppCore.PathFinding.WorldData.MapPoint.bjgb(cell));
            Attacks++;
            MelonLogger.Msg($"[OpenWorld] attack the group {group} on cell {cell} of {main.dfkf}");
            return true;
        }

        /// <summary>The client's entity of a scene object: its EntitySprite (a MonoBehaviour) holds it (qyd).</summary>
        private static Il2CppCore.Rendering.Entity.Entity EntityOf(Transform t, long id)
        {
            try
            {
                var sprite = t.GetComponentInChildren<Il2CppCore.Rendering.Entity.Sprites.EntitySprite>(true);
                var entity = sprite?.dghn;
                if (entity == null) MelonLogger.Warning($"[OpenWorld] no entity for {id} ({(sprite == null ? "no sprite" : "sprite without entity")})");
                return entity;
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] entity: " + ex.Message); return null; }
        }

        /// <summary>aliases: every drawn alias with its map, the centre of its sprite on screen (top-left origin) and the stats.</summary>
        internal static void AliasList(System.Text.StringBuilder sb)
        {
            sb.AppendLine(InteractStats());
            var cam = Camera.allCameras.FirstOrDefault(c => c.orthographic);
            if (cam == null) return;
            foreach (var a in Aliased.Values.Where(v => v.Map != 0 && v.T != null && v.Placed && Wanted.ContainsKey(v.Map)))
            {
                bool any = false;
                var b = new Bounds();
                foreach (var r in a.T.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled || r.forceRenderingOff) continue;
                    if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
                }
                if (!any) continue;
                var s = cam.WorldToScreenPoint(b.center);
                if (s.x < 0 || s.y < 0 || s.x > Screen.width || s.y > Screen.height) continue;
                sb.AppendLine($"alias of {a.Map} feet {a.T.position.x:F0},{a.T.position.y:F0} size {b.size.x:F0}x{b.size.y:F0} screen {s.x:F0},{Screen.height - s.y:F0} of {Screen.width}x{Screen.height}");
            }
        }

        internal static string InteractStats()
            => $"clicks on neighbours' actors {AliasClicks}: talks {Talks}, attacks {Attacks}, walks to a player {WalksToActor}";
    }
}
