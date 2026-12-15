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
        Assert.Equal(3163, run.StepId);
        Assert.False(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));

        for (int i = 0; run.StepId != TutorialCombatGate.PuchStep && i < 15; i++)
            log.FinishStep(TutorialCombatGate.PuchQuest);
        Assert.Equal(TutorialCombatGate.PuchStep, run.StepId);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, [2785], log));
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
        for (int i = 0; run.StepId != TutorialCombatGate.GobballStep && i < 15; i++)
            log.FinishStep(TutorialCombatGate.PuchQuest);
        Assert.Equal(TutorialCombatGate.GobballStep, run.StepId);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, [8017,2781], log));
    }

    [Fact]
    public void Entered_puch_map_repairs_only_five_client_owned_instructions_before_combat()
    {
        var book = new QuestCatalogue();
        var log = new QuestLog(book, () => 1, () => TutorialCombatGate.PuchMap);
        Assert.NotNull(log.Start(TutorialCombatGate.PuchQuest));
        var monsters = new[] { TutorialCombatGate.PuchMonster };
        int count = 0;
        while (true)
        {
            int id = TutorialCombatGate.PendingArrivalObjective(
                TutorialCombatGate.PuchMap, monsters, log, book,
                objective => Jondo.Unity.World.Quests.QuestClaims.ClientMayClaim(book.Objective(objective), null));
            if (id == 0) break;
            Assert.Equal(19163 + count, id);
            Assert.True(log.Tick(TutorialCombatGate.PuchQuest, id).StepFinished);
            count++;
            Assert.True(count <= 5);
        }
        Assert.Equal(5, count);
        Assert.Equal(TutorialCombatGate.PuchStep, log.Run(TutorialCombatGate.PuchQuest)!.StepId);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.PuchMap, monsters, log));
        Assert.False(log.ObjectiveDone(19168)); // The Puch is not defeated by recovery.
        Assert.Equal(0, TutorialCombatGate.PendingArrivalObjective(
            TutorialCombatGate.GobballMap, monsters, log, book, _ => true));
        Assert.Equal(0, TutorialCombatGate.PendingArrivalObjective(
            TutorialCombatGate.PuchMap, new[] { 12345 }, log, book, _ => true));
    }

    [Theory]
    [InlineData(3170, 19170)]
    [InlineData(3171, 19171)]
    public void Gobball_attack_repairs_missing_client_instructions_without_crediting_victory(int fromStep, int firstObjective)
    {
        var book = new QuestCatalogue();
        var log = new QuestLog(book, () => 1, () => TutorialCombatGate.GobballMap);
        var run = Assert.IsType<QuestRun>(log.Start(TutorialCombatGate.PuchQuest));
        var monsters = new[] { TutorialCombatGate.GobballMonster, 2781 };
        int Pending(long map, int[] members) => TutorialCombatGate.PendingArrivalObjective(
            map, members, log, book, id => QuestClaims.ClientMayClaim(book.Objective(id), null));
        while (run.StepId != TutorialCombatGate.PuchStep) log.FinishStep(run.QuestId);
        Assert.Equal(0, Pending(TutorialCombatGate.GobballMap, monsters)); // Puch victory cannot be skipped.
        log.FinishStep(run.QuestId);
        Assert.Equal(3169, run.StepId);
        Assert.Equal(0, Pending(TutorialCombatGate.GobballMap, monsters)); // NPC dialogue cannot be skipped.
        while (run.StepId != fromStep) log.FinishStep(run.QuestId);
        Assert.False(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, monsters, log));
        Assert.Equal(0, Pending(TutorialCombatGate.PuchMap, monsters));
        Assert.Equal(0, Pending(TutorialCombatGate.GobballMap, [12345]));
        Assert.Equal(0, TutorialCombatGate.PendingArrivalObjective(TutorialCombatGate.GobballMap, monsters, log, book, _ => false));
        for (int id = firstObjective; id <= 19171; id++)
        {
            Assert.Equal(id, Pending(TutorialCombatGate.GobballMap, monsters));
            Assert.True(log.Tick(run.QuestId, id).StepFinished);
        }
        Assert.Equal(TutorialCombatGate.GobballStep, run.StepId);
        Assert.True(TutorialCombatGate.CanAttack(TutorialCombatGate.GobballMap, monsters, log));
        Assert.Equal(0, Pending(TutorialCombatGate.GobballMap, monsters));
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
