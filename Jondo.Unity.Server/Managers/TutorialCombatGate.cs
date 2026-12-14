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
        return quest is { Finished: false } && steps.Contains(quest.StepId);
    }
}
