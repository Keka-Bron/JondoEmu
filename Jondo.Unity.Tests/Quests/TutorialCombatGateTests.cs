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
        // «You can spend more time fighting gobballs if you like», says Ganymede once his lessons are heard.
        while (run.StepId != 3186) log.FinishStep(TutorialCombatGate.PuchQuest);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [8017,2781], log));
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));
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
    public void A_won_puch_fight_closes_only_the_instructions_the_client_missed()
    {
        var book = new QuestCatalogue();
        var log = new QuestLog(book, () => 1, () => TutorialCombatGate.PuchMap);
        Assert.NotNull(log.Start(TutorialCombatGate.PuchQuest));
        int Missed(long map, params int[] beaten) => TutorialCombatGate.MissedInstruction(
            map, beaten, log, book, id => QuestClaims.ClientMayClaim(book.Objective(id), null));

        Assert.Equal(0, Missed(TutorialCombatGate.GobballMap, TutorialCombatGate.PuchMonster));
        Assert.Equal(0, Missed(TutorialCombatGate.PuchMap, 12345));
        for (int id = 19163; id <= 19167; id++)
        {
            Assert.Equal(id, Missed(TutorialCombatGate.PuchMap, TutorialCombatGate.PuchMonster));
            Assert.True(log.Tick(TutorialCombatGate.PuchQuest, id).StepFinished);
        }
        Assert.Equal(0, Missed(TutorialCombatGate.PuchMap, TutorialCombatGate.PuchMonster));
        Assert.Equal(TutorialCombatGate.PuchStep, log.Run(TutorialCombatGate.PuchQuest)!.StepId);
        Assert.False(log.ObjectiveDone(19168)); // The win is credited by the fight, never here.
    }

    [Fact]
    public void A_won_gobball_fight_never_skips_the_talk_or_the_equipment()
    {
        var book = new QuestCatalogue();
        var log = new QuestLog(book, () => 1, () => TutorialCombatGate.GobballMap);
        var run = Assert.IsType<QuestRun>(log.Start(TutorialCombatGate.PuchQuest));
        int Missed() => TutorialCombatGate.MissedInstruction(TutorialCombatGate.GobballMap,
            [TutorialCombatGate.GobballMonster, 2781], log, book,
            id => QuestClaims.ClientMayClaim(book.Objective(id), null));
        for (int i = 0; run.StepId != 3171 && i < 15; i++)
        {
            Assert.Equal(0, Missed());
            log.FinishStep(run.QuestId);
        }
        Assert.Equal(19171, Missed());
        Assert.True(log.Tick(run.QuestId, 19171).StepFinished);
        Assert.Equal(TutorialCombatGate.GobballStep, run.StepId);
        Assert.Equal(0, Missed());
        Assert.False(log.ObjectiveDone(19172));
    }

    [Fact]
    public void All_ordinary_world_fights_are_unaffected()
    {
        Assert.True(TutorialCombatGate.CanAttack(190001111, [2785], null));
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [12345], null));
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [12345], null));
    }
}
