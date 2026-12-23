using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    // One journal entry covers six people or groups in four locations.
    // The bridge may be the first or the last, so listen for wins as well as replies.
    internal static class NightmareInvestigation
    {
        // The formula's native 209 gives 26143. The reveal lasts one map visit,
        // including a single attempt against the guards. Do not persist the draw.
        private const int GuardedAnchor = -2439001;
        internal static bool IsAnchor(long map, Func<int, bool> done) =>
            Enumerable.Range(18380, 10).Any(id => Quests.Bindings.Of(id)?.MapId == map && !done(id));

        internal static async Task RevealAnchorAsync(GameSession session, Equipment.Item formula)
        {
            var state = session.State;
            if (state.IsInFight || state.Quests?.Active(2439) != true ||
                !IsAnchor(session.MapId, id => state.Quests.ObjectiveDone(id)) ||
                Equipment.HowMany(session, 26143) != 0 ||
                !await Handlers.ItemUseHandler.CriterionHoldsAsync(session, formula)) return;

            if (!await Handlers.ItemUseHandler.SpendOneAsync(session, formula.Uid)) return;
            if (Random.Shared.Next(2) == 0) state.ElementsUsed.Add(GuardedAnchor);
            else state.ElementsUsed.Remove(GuardedAnchor);
            if (await Equipment.GiveAsync(session, 26143, 1) &&
                DatabaseManager.GetCharacterById(session.CharacterId) is { } character)
                await MapInformationService.Live.RefreshActorsAsync(session, character);
        }

        internal static async Task LeaveAnchorAsync(GameSession session)
        {
            session.State.ElementsUsed.Remove(GuardedAnchor);
            // The final guarded anchor can finish the quest before the return to the map.
            if (session.State.Quests?.Run(2439) == null) return;
            int reveals = Equipment.HowMany(session, 26143);
            if (reveals > 0) await Equipment.TakeAsync(session, 26143, reveals);
        }

        private static readonly int[] Sleepers = { -2421011, -2421012, -2421013, -2421014, -2421015, -2421016 };
        private static readonly int[] Spirits = { -2421021, -2421022, -2421023 };

        internal static int Resolved(int mark, Func<int, bool> has)
        {
            if (mark is <= -2421011 and >= -2421016 && Sleepers.All(has)) return 18259;
            if (mark is <= -2421021 and >= -2421023 && Spirits.All(has)) return 18261;
            return 0;
        }

        internal static async Task AfterMarkAsync(GameSession session, int mark)
        {
            var state = session.State;
            // The first conversation on deck assigns the shortest fishbone once.
            // Only the first two crew templates have a five or six in their dialogue.
            if (mark == -2422007 && state.Quests?.Active(2422) == true &&
                !state.ElementsUsed.Contains(-2422010) && !state.ElementsUsed.Contains(-2422011))
            {
                int watch = -2422010 - Random.Shared.Next(2);
                state.ElementsUsed.Add(watch);
                DatabaseManager.RememberElement(state.CharacterId, watch);
            }
            if (mark is > -2421011 or < -2421023) return;
            if (state.Quests?.Active(2421) != true || !state.Quests.ObjectiveDone(18258)) return;
            int objective = Resolved(mark, state.ElementsUsed.Contains);
            if (objective != 0 && !state.Quests.ObjectiveDone(objective))
                await Quests.TickAsync(session, 2421, objective);
        }
    }
}
