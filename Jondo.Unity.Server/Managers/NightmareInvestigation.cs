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
            if (mark is > -2421011 or < -2421023) return;
            var state = session.State;
            if (state.Quests?.Active(2421) != true || !state.Quests.ObjectiveDone(18258)) return;
            int objective = Resolved(mark, state.ElementsUsed.Contains);
            if (objective != 0 && !state.Quests.ObjectiveDone(objective))
                await Quests.TickAsync(session, 2421, objective);
        }
    }
}
