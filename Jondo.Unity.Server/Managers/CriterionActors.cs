using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The actors of a character's map that only some see -- written monster groups and NPC
    /// placements with a criterion -- judged again for him when what they ask about changed under
    /// his feet: shown if their criterion now holds, taken off if it no longer does.
    /// </summary>
    /// <remarks>
    /// A map load judges them all (MapInformationMessages), which covers every change made on
    /// another map. What happens while he stands still is an item that wears off
    /// (<see cref="ItemLifetimes"/>): the tanuki he beat an hour ago stands up again in front of
    /// him. Only the actors whose criterion names one of the items that changed are touched, so
    /// nothing else on the map is drawn twice.
    /// </remarks>
    public static class CriterionActors
    {
        private static readonly Regex HeldItem = new(@"PO[=!<>EX](\d+)", RegexOptions.CultureInvariant);
        private static readonly Regex QuestState = new(@"Q[afco][=!<>]\d+", RegexOptions.CultureInvariant);
        private static readonly Regex HeldAlteration = new(@"HA[=!](\d+)", RegexOptions.CultureInvariant);

        /// <summary>Whether a criterion asks about any of these item templates (its «PO» terms).</summary>
        public static bool Names(string criterion, IReadOnlyCollection<int> templates)
            => Names(HeldItem, criterion, templates);

        public static bool NamesAlterations(string criterion, IReadOnlyCollection<int> alterations)
            => Names(HeldAlteration, criterion, alterations);

        private static bool Names(Regex pattern, string criterion, IReadOnlyCollection<int> templates)
        {
            if (string.IsNullOrWhiteSpace(criterion) || templates.Count == 0) return false;
            foreach (Match match in pattern.Matches(criterion))
            {
                if (int.TryParse(match.Groups[1].Value, out int template) && templates.Contains(template)) return true;
            }
            return false;
        }

        /// <summary>
        /// Shows or takes off, for this session alone, the actors of its map whose criterion names
        /// one of <paramref name="templates"/>.
        /// </summary>
        public static Task RefreshAsync(GameSession session, IReadOnlyCollection<int> templates)
            => templates.Count == 0 ? Task.CompletedTask : RefreshMatchingAsync(session, criterion => Names(criterion, templates));

        public static Task RefreshAlterationsAsync(GameSession session, IReadOnlyCollection<int> alterations)
            => alterations.Count == 0 ? Task.CompletedTask : RefreshMatchingAsync(session, criterion => NamesAlterations(criterion, alterations));

        // Quest start/progress/finish can change a conditional NPC while its map is already open.
        // Unlike a complementary map snapshot, the explicit show/remove events also remove actors
        // that have disappeared. Only send the changed actors to this viewer; never broadcast.
        private sealed class QuestNpcState
        {
            internal int Depth;
            internal long Map;
            internal Dictionary<long, Npcs.Spawn>? Before;
            /// <summary>Who should have left, but is still talking to him (<see cref="ReleaseHeldAsync"/>); 0 for nobody.</summary>
            internal long Held;
            internal long HeldMap;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameSession, QuestNpcState>
            QuestNpcStates = new();

        private static bool CanRefreshQuestNpcs(GameSession session)
            => session.IsInWorld && session.HasTransport && session.MapId != 0 && !session.State.IsInFight;

        /// <summary>
        /// Whether an NPC's placement hangs on quest state, so the tick that brings it in already
        /// draws it (<see cref="TrackQuestNpcs"/>). Whoever a use or a reply «shows» is then not
        /// sent a second time: the spirit the holy water calls up in «Le repos est dans le champ»
        /// stood twice on the map.
        /// </summary>
        internal static bool FollowsQuestState(Npcs.Spawn spawn) => QuestState.IsMatch(spawn.Criterion ?? "");

        private static Dictionary<long, Npcs.Spawn> VisibleQuestNpcs(long map)
            => Npcs.Of(map).Where(n => QuestState.IsMatch(n.Criterion) && Npcs.VisibleNow(n))
                .ToDictionary(n => n.ContextualId);

        internal static IAsyncDisposable TrackQuestNpcs(GameSession session)
        {
            var state = QuestNpcStates.GetValue(session, _ => new QuestNpcState());
            if (state.Depth++ == 0)
            {
                state.Map = session.MapId;
                using var context = SessionContext.Push(session);
                state.Before = CanRefreshQuestNpcs(session) && Npcs.Of(state.Map).Any(n => QuestState.IsMatch(n.Criterion))
                    ? VisibleQuestNpcs(state.Map) : null;
            }
            return new QuestNpcScope(session, state);
        }

        private sealed class QuestNpcScope(GameSession session, QuestNpcState state) : IAsyncDisposable
        {
            private bool _disposed;
            public async ValueTask DisposeAsync()
            {
                if (_disposed) return;
                _disposed = true;
                if (--state.Depth != 0) return;
                var before = state.Before;
                var map = state.Map;
                state.Before = null;
                if (before == null || !CanRefreshQuestNpcs(session) || session.MapId != map) return;
                using var context = SessionContext.Push(session);
                var after = VisibleQuestNpcs(map);
                foreach (var npc in before.Values)
                    if (!after.TryGetValue(npc.ContextualId, out var current)
                        || current.NpcId != npc.NpcId || current.Cell != npc.Cell)
                    {
                        if (HoldsToTalk(session, npc, map, after.Values)) continue;
                        await session.SendAsync(new Game.ContextRemoveElementEvent(npc.ContextualId));
                    }
                foreach (var npc in after.Values)
                    if (!before.TryGetValue(npc.ContextualId, out var previous)
                        || previous.NpcId != npc.NpcId || previous.Cell != npc.Cell)
                        await session.SendAsync(MapActorMessages.NpcShown(session, npc, map));
            }
        }

        private static bool IsTalking(GameSession session, Npcs.Spawn npc, long map)
            => session.State.OpenDialogueNpcId == npc.NpcId && session.State.OpenDialogueMapId == map;

        /// <summary>Keeps on the map an NPC who should leave it but is being talked to, until <see cref="ReleaseHeldAsync"/>.</summary>
        /// <returns>False when nobody talks to him, or when he or another takes his place on the map.</returns>
        private static bool HoldsToTalk(GameSession session, Npcs.Spawn npc, long map, IEnumerable<Npcs.Spawn> visible)
        {
            if (!IsTalking(session, npc, map) || visible.Any(other => other.NpcId == npc.NpcId || other.Cell == npc.Cell)) return false;
            var state = QuestNpcStates.GetValue(session, _ => new QuestNpcState());
            state.Held = npc.ContextualId;
            state.HeldMap = map;
            return true;
        }

        /// <summary>
        /// The conversation is over: whoever a quest step sent away in the middle of it leaves now.
        /// </summary>
        /// <remarks>
        /// The client shuts the window of an NPC that is taken off its map, and the rest of what he
        /// had to say was lost with it: Rosal is there for the step that ends at his twelfth answer,
        /// and the one that hands over the four dragons («Un remedio draconiano») is the thirteenth.
        /// </remarks>
        internal static async Task ReleaseHeldAsync(GameSession session)
        {
            if (!QuestNpcStates.TryGetValue(session, out var state) || state.Held == 0) return;
            long actor = state.Held, map = state.HeldMap;
            state.Held = 0;
            if (session.MapId != map || !CanRefreshQuestNpcs(session)) return;
            using var context = SessionContext.Push(session);
            if (Npcs.Of(map).Any(n => n.ContextualId == actor && Npcs.VisibleNow(n))) return;
            await session.SendAsync(new Game.ContextRemoveElementEvent(actor));
        }

        // A shared crop can be harvested by a different character. Re-evaluate the
        // affected placements in each viewer's own quest and inventory context.
        internal static async Task CropChangedAsync(Resources.Resource plant, bool harvested)
        {
            string term = "Rd=" + plant.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var actors = Npcs.Of(plant.MapId).Where(s => s.Criterion.Contains("Rd=", StringComparison.Ordinal) && s.Criterion.Split('&').Contains(term)).ToList();
            if (actors.Count == 0 || harvested && !Resources.AllDepleted(plant.MapId, plant.ItemId)) return;
            await SessionRegistry.SendToAsync(SessionRegistry.OnMap(plant.MapId), async viewer =>
            {
                if (!CanRefreshQuestNpcs(viewer) || viewer.MapId != plant.MapId) return;
                using var scope = SessionContext.Push(viewer);
                foreach (var actor in actors)
                {
                    if (Npcs.VisibleNow(actor))
                        await viewer.SendAsync(MapActorMessages.NpcShown(viewer, actor, plant.MapId));
                    else if (!harvested)
                        await viewer.SendAsync(new Game.ContextRemoveElementEvent(actor.ContextualId));
                }
            });
        }

        private static async Task RefreshMatchingAsync(GameSession session, Func<string, bool> matches)
        {
            if (session == null || !session.IsInWorld) return;
            using var context = SessionContext.Push(session);
            long mapId = session.MapId;

            foreach (var group in MobSpawnManager.GetMobsForMap(mapId).ToList())
            {
                if (!matches(group.Criterion) || group.Members.Count == 0
                    || FightHandler.IsGroupFighting(group.MobId)) continue;
                if (MobSpawnManager.SeenBy(group, mapId))
                    await session.SendAsync(new Game.GameRolePlayShowActorsEvent([MapActorMessages.MonsterGroup(group)]));
                else
                    await session.SendAsync(new Game.ContextRemoveElementEvent(group.MobId));
            }

            foreach (var npc in Npcs.Of(mapId))
            {
                if (!matches(npc.Criterion)) continue;
                if (Npcs.VisibleNow(npc))
                    await session.SendAsync(MapActorMessages.NpcShown(session, npc, mapId));
                // Rathrosk hands himself over as a follower with a last sentence still to say.
                else if (!HoldsToTalk(session, npc, mapId, Npcs.Of(mapId).Where(Npcs.VisibleNow)))
                    await session.SendAsync(new Game.ContextRemoveElementEvent(npc.ContextualId));
            }
        }
    }
}
