using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    // Atoll of the Possessed [43,-59]. The statue first opens its eyes,
    // then lets the character who offered a Dream of Harmony through.
    internal static class PandamoniumRitual
    {
        internal const long Map = 214962179;
        internal const int Statue = 523611;
        private const string Eyes = "pandamonium-eyes";
        // Same inferred order as the volunteers in content/npcs/spawns.json.
        internal static readonly int[] Circles = { 462, 312, 378, 385, 324, 428, 520, 469, 536, 420, 523, 327 };

        internal static bool Ready(Func<int, bool> paid, IEnumerable<(int Cell, int Breed)> players)
        {
            var standing = players.ToHashSet();
            for (int i = 0; i < Circles.Length; i++)
                if (!paid(-2424001 - i) && !standing.Contains((Circles[i], i + 1))) return false;
            return true;
        }

        internal static string? Refusal(GameSession session, DateTimeOffset now)
        {
            var s = session.State;
            if (s.Quests?.Finished(2424) == true) return null;
            if (s.Quests?.ObjectiveDone(18312) != true) return "gate.offering";
            if (PuzzleMarks.Has(s.CharacterId, Eyes, now) || PuzzleMarks.Has(0, Eyes, now)) return null;

            var players = SessionRegistry.OnMap(Map).Where(p => !p.State.IsInFight)
                .Select(p => ((int)p.State.CellId, (int)p.State.Breed)).ToList();
            if (!Ready(s.ElementsUsed.Contains, players)) return "gate.circles";
            // A group of twelve actual players opens the way for the other
            // participants too. A private hire lasts only for its owner.
            PuzzleMarks.Set(Ready(_ => false, players) ? 0 : s.CharacterId, Eyes, 300, now);
            return "gate.eyes";
        }
    }
}
