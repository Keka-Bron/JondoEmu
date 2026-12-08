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
                    await session.SendAsync(MapActorMessages.NpcShown(npc, mapId));
                else
                    await session.SendAsync(new Game.ContextRemoveElementEvent(npc.ContextualId));
            }
        }
    }
}
