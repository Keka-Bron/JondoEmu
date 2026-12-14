using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The first guided fights are visible before the tutorial's next objective has arrived
/// on the client. A double click during that window must not start placement against a
/// stale tutorial overlay; the last step is validated only by actually winning its fight.
/// </summary>
internal static class TutorialCombatGate
{
    internal const long PuchMap = 241438721;
    internal const long GobballMap = 241439745;
    internal const int PuchMonster = 2785;
    internal const int GobballMonster = 8017;
    internal const int PuchQuest = 2502;
    internal const int PuchStep = 3168;
    internal const int GobballStep = 3172;

    /// <summary>All other maps and monsters preserve their original attack policy.</summary>
    internal static bool CanAttack(long map, IEnumerable<int> monsters, QuestLog? log)
    {
        int requiredStep;
        if (map == PuchMap && monsters.Contains(PuchMonster)) requiredStep = PuchStep;
        else if (map == GobballMap && monsters.Contains(GobballMonster)) requiredStep = GobballStep;
        else return true;

        // Finished tutorials can freely refight their monsters. In progress, only the
        // exact intended step is allowed: skipping ahead can strand the client in a
        // fight whose objectives, spellbar and contextual hint have not been activated.
        var quest = log?.Run(PuchQuest);
        return quest?.Finished == true || quest is { Finished: false } && quest.StepId == requiredStep;
    }
}
