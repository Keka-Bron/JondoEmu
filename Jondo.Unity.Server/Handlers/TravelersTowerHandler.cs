using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The Travelers' Tower's interactives (TravelersTower): the rooms' teleporters, the
    /// dimensional portal's mechanism and portal, and the dimensions' portals back.
    /// </summary>
    /// <remarks>
    /// Each use as the captures have it: the element in use (iwn) to the map, then its effect --
    /// the room's «TP» staging and the map change, or on the mechanism the portal redeclared to
    /// everybody, each with the skill his alterations give him (iwm), its stagings (hpm), and the
    /// mechanism redeclared two seconds later, as the capture's comes; through the portal, the
    /// dimension's entry; through a portal back, the tower's cell 315.
    /// </remarks>
    public static class TravelersTowerHandler
    {
        /// <summary>How long the mechanism stays in use before it is offered again: the capture's 2.1 s.</summary>
        private static readonly TimeSpan MechanismBusy = TimeSpan.FromSeconds(2);

        /// <summary>
        /// What of these elements a character is offered, or null for an element that is not
        /// theirs: the mechanism's «Cerrar el portal» and his dimensions; the portal's way through
        /// only while it is open to one of them.
        /// </summary>
        public static IReadOnlyList<InteractiveAction> VisibleActions(RegisteredInteractive interactive, long characterId)
        {
            // A dimension's portal back may also carry a quest's passage: only those whose quest
            // asks for it are offered it, as a statue's ways are.
            if (TravelersTower.WaysBack.Contains((interactive.MapId, interactive.Element.Id)))
                return interactive.Actions.Where(a => a.Kind != InteractiveActionKind.Teleport
                    || !TeleportManager.TryGet(interactive.MapId, interactive.Element.Id, out var route)
                    || ItemCriteria.Holds(route.Criterion)).ToList();
            if (interactive.MapId != TravelersTower.PortalRoom) return null;
            if (interactive.Element.Id == TravelersTower.Creator)
            {
                var names = TravelersTower.CreatorNamesFor(characterId, Alterations.Has);
                return interactive.Actions.Where(a => names.Contains(a.SkillNameId)).ToList();
            }
            if (interactive.Element.Id == TravelersTower.Portal)
                return TravelersTower.LetsThrough(characterId, Alterations.Has) ? interactive.Actions : Array.Empty<InteractiveAction>();
            return null;
        }

        /// <summary>An element as a character sees it (iwm): f3 { f1 1, f4 each skill { uid, skill, name }, f5, f6 }.</summary>
        internal static InteractiveElementUpdatedEvent ElementFor(RegisteredInteractive interactive, long characterId)
        {
            var skills = (VisibleActions(interactive, characterId) ?? interactive.Actions).Select(action =>
                new InteractiveElementSkill(action.SkillId, action.SkillInstanceId, action.SkillNameId == 0 ? null : action.SkillNameId)).ToArray();
            return new(MapInteractiveMessages.Declaration(interactive.Element.Id, interactive.Type, skills, true));
        }

        private static RegisteredInteractive Element(long mapId, int elementId)
            => InteractiveRegistry.OnMap(mapId).FirstOrDefault(i => i.Element.Id == elementId);

        /// <summary>An element redeclared to everybody on its map, each with what he is offered.</summary>
        private static async Task RedeclareAsync(GameMapAudience audience, int elementId)
        {
            var interactive = Element(audience.MapId, elementId);
            if (interactive == null) return;
            await SessionRegistry.SendToAsync(audience.Recipients().Where(s => !s.State.IsInFight).ToArray(),
                viewer => viewer.SendAsync(ElementFor(interactive, viewer.CharacterId)));
        }

        // ─── The rooms ──────────────────────────────────────────────────────

        /// <summary>
        /// A room's teleporter: its «TP», then to the room its skill names -- or, being there, back
        /// onto its landing cell (jse), as the capture's «Sala del portal dimensional» from itself.
        /// </summary>
        public static async Task UseRoomAsync(GameSession session, RegisteredInteractive interactive, InteractiveAction action)
        {
            var room = TravelersTower.RoomOf(action.SkillId);
            if (room == null) return;
            var state = session.State;
            long mapId = state.MapId;
            var audience = session.Map;
            await audience.SendAsync(InteractiveUseMessages.Started(session, interactive.Element.Id, action.SkillId));
            await audience.SendAsync(GuildRaidStagings.PlayEvent(TravelersTower.TeleporterStaging));
            if (room.MapId == mapId)
            {
                state.CellId = room.Cell;
                await audience.SendAsync(new MapTeleportOnSameEvent(state.CharacterId, room.Cell));
                return;
            }
            Console.WriteLine($"[Tower] {state.CharacterName} goes to the {room.Name}.");
            await TeleportHandler.ToMapAsync(session, room.MapId, room.Cell);
        }

        // ─── The dimensional portal ─────────────────────────────────────────

        /// <summary>
        /// The mechanism: the portal opened to one of his dimensions, or closed. Everybody on the
        /// map sees the portal change (each offered it as his alterations allow) and its stagings.
        /// </summary>
        public static async Task UseCreatorAsync(GameSession session, RegisteredInteractive interactive, InteractiveAction action)
        {
            var state = session.State;
            TravelersTower.Dimension to = null;
            if (action.SkillNameId != TravelersTower.CloseName)
            {
                to = TravelersTower.DimensionOf(action.SkillNameId);
                if (to == null || !Alterations.Has(state.CharacterId, to.Alteration)) return;
            }
            var audience = session.Map;
            var stagings = TravelersTower.Switch(to);
            Console.WriteLine($"[Tower] {state.CharacterName} " + (to == null ? "closes the portal." : $"opens the portal to {to.Name}."));

            await audience.SendAsync(InteractiveUseMessages.Started(session, interactive.Element.Id, action.SkillId));
            await RedeclareAsync(audience, TravelersTower.Portal);
            foreach (int staging in stagings) await audience.SendAsync(GuildRaidStagings.PlayEvent(staging));
            _ = ReleaseCreatorAsync(audience);
        }

        private static async Task ReleaseCreatorAsync(GameMapAudience audience)
        {
            await Task.Delay(MechanismBusy);
            await RedeclareAsync(audience, TravelersTower.Creator);
        }

        /// <summary>The portal: into the dimension it is open to, for whoever has its alteration.</summary>
        public static async Task UsePortalAsync(GameSession session, RegisteredInteractive interactive, InteractiveAction action)
        {
            var state = session.State;
            var open = TravelersTower.Open;
            if (open == null || !Alterations.Has(state.CharacterId, open.Alteration)) return;
            await session.Map.SendAsync(InteractiveUseMessages.Started(session, interactive.Element.Id, action.SkillId));
            Console.WriteLine($"[Tower] {state.CharacterName} goes through the portal to {open.Name}.");
            await TeleportHandler.ToMapAsync(session, open.EntryMap, open.EntryCell);
        }

        /// <summary>A dimension's portal back: «Salir de la dimensión» to the tower, «Permanecer» nothing.</summary>
        public static async Task UseWayBackAsync(GameSession session, RegisteredInteractive interactive, InteractiveAction action)
        {
            if (action.SkillId != TravelersTower.LeaveSkill) return;
            var state = session.State;
            await session.Map.SendAsync(InteractiveUseMessages.Started(session, interactive.Element.Id, action.SkillId));
            Console.WriteLine($"[Tower] {state.CharacterName} leaves the dimension.");
            await TeleportHandler.ToMapAsync(session, TravelersTower.PortalRoom, TravelersTower.BackCell);
        }

        /// <summary>The portal room loaded: the portal as it stands, its staging at its end (the capture's «hpm 100, 100, 4»).</summary>
        public static async Task OnMapLoadedAsync(GameSession session)
        {
            if (session.MapId != TravelersTower.PortalRoom) return;
            var open = TravelersTower.Open;
            if (open != null)
                await session.SendAsync(GuildRaidStagings.StandingEvent(open.Staging));
        }
    }
}
