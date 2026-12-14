using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TutorialCombatGateTests
{
    [Fact]
    public void An_early_double_click_cannot_start_the_puch_before_the_quest_has_reached_combat()
    {
        var log = new QuestLog(new QuestCatalogue(), () => 1, () => TutorialCombatGate.PuchMap);
        Assert.False(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));
        var run = Assert.IsType<QuestRun>(log.Start(TutorialCombatGate.PuchQuest));

        // «Start a Fight» (3163) is the step that asks for the Puch fight; the next four are
        // ticked inside it, and «Win the Fight» (3168) closes on the win.
        Assert.Equal(3163, run.StepId);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));
        for (int i = 0; run.StepId != TutorialCombatGate.PuchStep && i < 15; i++)
        {
            log.FinishStep(TutorialCombatGate.PuchQuest);
            Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));
        }
        Assert.Equal(TutorialCombatGate.PuchStep, run.StepId);
        Assert.False(run.Finished);
    }

    [Fact]
    public void The_next_tutorial_fight_waits_for_its_own_objective_not_just_the_first_win()
    {
        var log = new QuestLog(new QuestCatalogue(), () => 1, () => TutorialCombatGate.GobballMap);
        var run = Assert.IsType<QuestRun>(log.Start(TutorialCombatGate.PuchQuest));
        for (int i = 0; run.StepId != TutorialCombatGate.PuchStep && i < 15; i++)
            log.FinishStep(TutorialCombatGate.PuchQuest);
        Assert.False(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [8017,2781], log));
        // «Start a Quest» and «Equip Items» come first; «Defeat the Monsters» (3171) asks for
        // the fight and «Finish the Fight» (3172) closes on the win.
        for (int i = 0; run.StepId != 3171 && i < 15; i++)
        {
            log.FinishStep(TutorialCombatGate.PuchQuest);
            if (run.StepId != 3171)
                Assert.False(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [8017,2781], log));
        }
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [8017,2781], log));
        log.FinishStep(TutorialCombatGate.PuchQuest);
        Assert.Equal(TutorialCombatGate.GobballStep, run.StepId);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [8017,2781], log));
    }

    [Fact]
    public void The_puch_waits_for_the_talk_with_Ganymede_shown_before_it()
    {
        var log = new QuestLog(new QuestCatalogue(), () => 1, () => TutorialCombatGate.PuchMap);
        var ganymede = Assert.IsType<QuestRun>(log.Start(TutorialCombatGate.GanymedeQuest));
        Assert.IsType<QuestRun>(log.Start(TutorialCombatGate.PuchQuest));
        Assert.False(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));

        for (int i = 0; !ganymede.Finished && i < 10; i++)
            log.FinishStep(TutorialCombatGate.GanymedeQuest);
        Assert.True(ganymede.Finished);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));
    }

    [Fact]
    public void All_ordinary_world_fights_are_unaffected()
    {
        Assert.True(TutorialCombatGate.CanAttack(190001111, [2785], null));
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [12345], null));
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [12345], null));
    }
}
