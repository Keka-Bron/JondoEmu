using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The time explosives' workshop and places (TimeExplosives): the workshop makes the kind
    /// rolled for the character; a place's detonators set off the one explosive carried, throw out
    /// of the dimension whoever carries more or the wrong one, and bring out the last place's
    /// guardians.
    /// </summary>
    public static class TimeExplosivesHandler
    {
        /// <summary>
        /// What of these elements the character is offered, or null for elements that are not
        /// theirs: the workshop's rolled kind while a place waits for an explosive; a place's
        /// detonators while its objective, or its guardians', is pending.
        /// </summary>
        public static IReadOnlyList<InteractiveAction> VisibleActions(RegisteredInteractive interactive, long characterId)
        {
            if (TimeExplosives.IsWorkshop(interactive.MapId, interactive.Element.Id))
            {
                // A quest that asks for the workshop itself sees all of it.
                if (Quests.ClickWaits(interactive.MapId, interactive.Element.Id)) return interactive.Actions;
                // The workshop's other skills (the soap) stay; of the explosives, only the rolled one.
                int rolled = Wanted() ? TimeExplosives.RolledFor(characterId) : 0;
                return interactive.Actions.Where(a => !TimeExplosives.IsCraftSkill(a.SkillId) || a.SkillId == rolled).ToList();
            }
            var place = TimeExplosives.PlaceAt(interactive.MapId, interactive.Element.Id);
            if (place == null) return null;
            return Pending(place) ? interactive.Actions : Array.Empty<InteractiveAction>();
        }

        /// <summary>Whether some place still waits for an explosive of this character's.</summary>
        private static bool Wanted() => TimeExplosives.Current.Places.Any(Pending);

        private static bool Pending(TimeExplosives.Place place)
        {
            var log = Quests.Log;
            return log != null && (log.ObjectivePending(place.Objective)
                                   || (place.GuardedBy != 0 && log.ObjectivePending(place.GuardedBy)));
        }

        /// <summary>
        /// A use of the workshop or of a place. True when it is dealt with here; a workshop skill
        /// that is the rolled one goes on to the workshop as any other.
        /// </summary>
        public static async Task<bool> TryAsync(GameSession session, long mapId, int elementId, int skillInstanceId)
        {
            if (!InteractiveRegistry.TryResolveUse(mapId, elementId, skillInstanceId, out var interactive, out var action))
                return false;
            var state = SessionContext.State;
            var stream = session.Stream;

            if (TimeExplosives.IsWorkshop(mapId, elementId) && TimeExplosives.IsCraftSkill(action.SkillId))
            {
                if (Wanted() && action.SkillId == TimeExplosives.RolledFor(state.CharacterId)) return false;
                // A quest that asks for the workshop itself is heard first.
                if (Quests.ClickWaits(mapId, elementId)) return false;
                Console.WriteLine($"[TimeExplosives] The workshop does not make skill {action.SkillId}'s explosives now.");
                await TeleportHandler.RefuseAsync(stream, elementId, action.SkillId, interactive.Element.Cell, interactive.Type);
                return true;
            }

            if (action.Kind != InteractiveActionKind.TimeDetonator) return false;
            var place = TimeExplosives.PlaceAt(mapId, elementId);
            var log = Quests.Log;
            if (place == null || log == null || !Pending(place))
            {
                await TeleportHandler.RefuseAsync(stream, elementId, action.SkillId, interactive.Element.Cell, interactive.Type);
                return true;
            }

            var book = TimeExplosives.Current;
            var kind = TimeExplosives.OfDetonatorSkill(action.SkillId);
            var verdict = TimeExplosives.Judge(kind, Equipment.HowMany, kind != null && Equipment.HowMany(kind.Detonator) > 0);
            if (verdict == TimeExplosives.Verdict.Nothing)
            {
                Console.WriteLine($"[TimeExplosives] {state.CharacterName} has nothing to set off with skill {action.SkillId}.");
                await TeleportHandler.RefuseAsync(stream, elementId, action.SkillId, interactive.Element.Cell, interactive.Type);
                return true;
            }

            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Iwn,
                ConnectionProtocol.BuildElementInUse(elementId, action.SkillId, state.CharacterId)));

            if (verdict == TimeExplosives.Verdict.Expel)
            {
                Console.WriteLine($"[TimeExplosives] {state.CharacterName} sets off the wrong explosives and is thrown out of the dimension.");
                await TeleportHandler.ToMapAsync(stream, book.ExpelMap, book.ExpelCell);
                return true;
            }

            if (log.ObjectivePending(place.Objective))
            {
                if (place.GuardedBy == 0)
                {
                    await Equipment.TakeAsync(stream, kind.Explosive, 1);
                    TimeExplosives.Reroll(state.CharacterId);
                    Console.WriteLine($"[TimeExplosives] {state.CharacterName} sets off explosive {kind.Explosive} on {mapId}.");
                    await Quests.TickAsync(session, book.Quest, place.Objective);
                }
                else
                {
                    // The guarded place: the explosive is laid, and its guardians come out.
                    Console.WriteLine($"[TimeExplosives] {state.CharacterName} lays explosive {kind.Explosive} on {mapId}; its guardians come out.");
                    await Quests.TickAsync(session, book.Quest, place.Objective);
                    await GuardiansAsync(session, place);
                }
            }
            else if (state.ElementsUsed.Contains(place.BeatenMark))
            {
                await Equipment.TakeAsync(stream, kind.Explosive, 1);
                TimeExplosives.Reroll(state.CharacterId);
                Console.WriteLine($"[TimeExplosives] {state.CharacterName} sets off the guarded explosive on {mapId}.");
                await Quests.TickAsync(session, book.Quest, place.GuardedBy);
            }
            else
            {
                await GuardiansAsync(session, place);
            }

            await RedeclareAsync(session, interactive);
            return true;
        }

        private static Task GuardiansAsync(GameSession session, TimeExplosives.Place place)
        {
            var guardians = TimeExplosives.Current.Guardians;
            if (guardians.Monster == 0) return Task.CompletedTask;
            return Quests.SpawnForAsync(session, place.GuardedBy,
                new QuestSpawn(guardians.Monster, 1, guardians.With, Attacks: true, Chance: 100, Alone: false));
        }

        /// <summary>The element declared again to the character: what it offers him has changed.</summary>
        private static Task RedeclareAsync(GameSession session, RegisteredInteractive interactive)
        {
            if (session.State.IsInFight) return Task.CompletedTask;
            var declaration = Pb.New().Var(1, 1);
            foreach (var action in VisibleActions(interactive, session.State.CharacterId) ?? interactive.Actions)
                declaration.Msg(4, Pb.New().Var(1, action.SkillInstanceId).Var(2, action.SkillId).VarIfNotZero(3, action.SkillNameId));
            declaration.Var(5, interactive.Element.Id).Var(6, interactive.Type);
            return Jondo.Protocol.NetworkMessage.WriteFrameAsync(session.Stream,
                ConnectionProtocol.Push(Op.Iwm, Pb.New().Msg(3, declaration).Build()));
        }
    }
}
