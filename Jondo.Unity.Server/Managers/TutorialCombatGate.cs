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

    /// <summary>
    /// The quest whose «talk to Ganymede» step shows on the Puch's map before «Start a Fight»:
    /// the Puch waits for it, so a quick click cannot open the fight ahead of that step.
    /// </summary>
    internal const int GanymedeQuest = 2545;
    internal const int PuchStep = 3168;
    internal const int GobballStep = 3172;

    /// <summary>
    /// The steps under which each fight may start. The Puch fight starts under «Start a Fight»
    /// (3163); the client then ticks «Choose Your Starting Position», «Move Around in Combat»,
    /// «Use a Spell» and «End of Turn» (3164-3167) inside that fight, and «Win the Fight» (3168)
    /// closes on the win. The Gobball fight starts under «Defeat the Monsters» (3171, «Start a
    /// fight with the monsters») and «Finish the Fight» (3172) closes on the win. A fight left
    /// halfway leaves the quest on one of the later steps, so they let the player attack again.
    /// </summary>
    private static readonly int[] PuchSteps = [3163, 3164, 3165, 3166, 3167, PuchStep];
    private static readonly int[] GobballSteps = [3171, GobballStep];

    /// <summary>
    /// «Discover the Professions Hall», the step in hand once Ganymede has asked which path is chosen:
    /// «You can spend more time fighting gobballs if you like». From it on both can be fought again.
    /// </summary>
    internal const int TrainingStep = 3186;

    /// <summary>
    /// The instructions each fight holds that only the client confirms (idw): start the fight,
    /// place, move, cast, end the turn.
    /// </summary>
    private static readonly (int Step, int Objective)[] PuchInstructions =
    [
        (3163, 19163), (3164, 19164), (3165, 19165),
        (3166, 19166), (3167, 19167),
    ];
    private static readonly (int Step, int Objective)[] GobballInstructions = [(3171, 19171)];

    /// <summary>
    /// The instruction the quest still waits for once its fight is won, or zero. The client can
    /// miss one -- the Puch falls on the first spell, before anybody moves or ends a turn -- and
    /// the win then closed nothing and left the quest behind a step that only a fight can do.
    /// Having won is proof enough of having fought. It never credits the win itself, the talk
    /// with Ganymede or the equipment.
    /// </summary>
    internal static int MissedInstruction(long map, IEnumerable<int> beaten, QuestLog? log,
        QuestCatalogue? book, System.Func<int, bool> clientMayClaim)
    {
        if (log?.Run(PuchQuest) is not { Finished: false } run) return 0;
        var instructions = map == PuchMap && beaten.Contains(PuchMonster) ? PuchInstructions
            : map == GobballMap && beaten.Contains(GobballMonster) ? GobballInstructions : [];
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
        int[] steps;
        if (map == PuchMap && monsters.Contains(PuchMonster)) steps = PuchSteps;
        else if (map == GobballMap && monsters.Contains(GobballMonster)) steps = GobballSteps;
        else return true;

        // Finished tutorials can freely refight their monsters. In progress, only the
        // fight's own steps are allowed: attacking before the quest reaches them can strand
        // the client in a fight whose objectives, spellbar and contextual hint have not been
        // activated.
        var quest = log?.Run(PuchQuest);
        if (quest?.Finished == true) return true;
        if (steps == PuchSteps && log?.Run(GanymedeQuest) is { Finished: false }) return false;
        return quest is { Finished: false } && (steps.Contains(quest.StepId) || quest.StepId >= TrainingStep);
    }
}
