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

    // These are the five client-only instructions before the Puch combat. The
    // Unity tutorial occasionally fails to send their idw confirmations before
    // allowing the player to click the Puch. The explicit attack is proof that
    // the player reached the Puch, but never proof of a combat victory.
    private static readonly (int Step, int Objective)[] PuchArrivalInstructions =
    [
        (3163, 19163), (3164, 19164), (3165, 19165),
        (3166, 19166), (3167, 19167),
    ];

    // The second combat has two more client-owned instructions, after the Puch victory
    // and Ganymede dialogue. Entering the pen and attacking cannot credit either victory.
    private static readonly (int Step, int Objective)[] GobballArrivalInstructions =
        [(3170, 19170), (3171, 19171)];

    /// <summary>One safely recoverable, client-owned tutorial instruction, if any.</summary>
    internal static int PendingArrivalObjective(long map, IEnumerable<int> monsters,
        QuestLog? log, QuestCatalogue? book, System.Func<int, bool> clientMayClaim)
    {
        if (log?.Run(PuchQuest) is not { Finished: false } run) return 0;
        var instructions = map == PuchMap && monsters.Contains(PuchMonster)
            ? PuchArrivalInstructions : map == GobballMap && monsters.Contains(GobballMonster)
            ? GobballArrivalInstructions : null;
        if (instructions == null) return 0;
        foreach (var (stepId, objectiveId) in instructions)
        {
            if (run.StepId != stepId) continue;
            var step = book?.Step(stepId);
            return step is { Objectives.Count: 1 }
                && step.Objectives[0].Id == objectiveId
                && step.Objectives[0].TypeId == QuestCatalogue.FreeText
                && clientMayClaim(objectiveId) ? objectiveId : 0;
        }
        return 0;
    }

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
