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
    /// The elements with several named ways (InteractiveWays): each viewer is offered the ways
    /// whose condition he meets, and the one he picks takes him to its map.
    /// </summary>
    public static class InteractiveWaysHandler
    {
        /// <summary>What of such an element the current character is offered, or null for any other element.</summary>
        public static IReadOnlyList<InteractiveAction>? VisibleActions(RegisteredInteractive interactive)
        {
            var ways = InteractiveWays.Of(interactive.MapId, interactive.Element.Id);
            if (ways == null) return null;
            // A click on the element takes its first action, so one that goes nowhere comes first:
            // «Rezar» is only offered while «Protección divina» asks for it, and it is what the
            // click is then for; once prayed, the statue is a way to Astrub again.
            // What the element offers besides its ways stays, and first: a zaap with a way keeps
            // its own «Utilizar» (the Arch of Vili and its «Viajar en el tiempo»).
            var own = interactive.Actions.Where(a => a.Kind != InteractiveActionKind.Way);
            var open = interactive.Actions
                .Select(a => (Action: a, Way: a.Kind == InteractiveActionKind.Way
                    ? InteractiveWays.WayOf(ways, a.SkillId, a.SkillNameId) : null))
                .Where(p => p.Way != null && ItemCriteria.Holds(p.Way.Criterion))
                .OrderBy(p => p.Way!.ToMap != 0)
                .Select(p => p.Action);
            return own.Concat(open).ToList();
        }

        /// <summary>
        /// The map's elements with ways, declared again to the current character: what he is
        /// offered changes as he reads his temple's book, in the very room of the statue.
        /// </summary>
        public static async Task RefreshAsync(GameSession session, long mapId)
        {
            using var scope = SessionContext.Push(session);
            foreach (var interactive in InteractiveRegistry.OnMap(mapId))
            {
                if (!InteractiveWays.Has(mapId, interactive.Element.Id)) continue;
                await session.SendAsync(new InteractiveElementUpdatedEvent(MapInteractiveMessages.Registered(interactive, session.AccountId).Element));
            }
        }

        /// <summary>A way taken: the element in use (iwn), then the map its name leads to.</summary>
        public static async Task UseAsync(GameSession actor, RegisteredInteractive interactive, InteractiveAction action)
        {
            using var scope = SessionContext.Push(actor);
            var state = actor.State;
            var ways = InteractiveWays.Of(interactive.MapId, interactive.Element.Id);
            var way = ways == null ? null : InteractiveWays.WayOf(ways, action.SkillId, action.SkillNameId);
            if (way == null) return;
            bool grantsAlteration = way.GivesAlteration > 0 && ItemCriteria.Holds(way.AlterationCriterion);
            if (way.ToMap == 0 && !grantsAlteration) return;
            if (!ItemCriteria.Holds(way.Criterion))
            {
                // Refused as a passage is (TeleportHandler): the client hears why, and the element is
                // released so that it may be asked for again once the criterion holds.
                await actor.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError,
                    ItemCriteria.RefusalOf(way.Criterion), []));
                Console.WriteLine($"[Ways] Element {interactive.Element.Id} on {interactive.MapId}: «{way.Criterion}» not met.");
                await TeleportHandler.RefuseAsync(actor, interactive.Element.Id, action.SkillId,
                                                  interactive.Element.Cell, interactive.Type);
                return;
            }
            var started = InteractiveUseMessages.Started(actor, interactive.Element.Id, action.SkillId);
            // Everyone who saw this use start must see it finish before the traveller leaves.
            var peers = actor.Map.Recipients(actor.Id, fightId: 0);
            async Task Cycle(GameSession viewer)
            {
                await viewer.SendAsync(started);
                await InteractiveUseMessages.ReleaseAsync(viewer, interactive.Element.Id, action.SkillId,
                    interactive.Element.Cell, interactive.Type);
            }
            await Cycle(actor);
            await SessionRegistry.SendToAsync(peers, Cycle);
            if (grantsAlteration)
            {
                await AlterationHandler.GainAsync(actor.Stream, way.GivesAlteration);
                await RefreshAsync(actor, interactive.MapId);
            }
            if (way.ToMap == 0) return;
            Console.WriteLine($"[Ways] {state.CharacterName} takes way {(way.Skill != 0 ? way.Skill : way.Name)} of element {interactive.Element.Id} to {way.ToMap}.");
            await TeleportHandler.ToMapAsync(actor, way.ToMap, way.ToCell);
        }
    }
}
