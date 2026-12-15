using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using WorldQuestObjective = Jondo.Unity.World.Quests.QuestObjective;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class SoulStoneRulesTests
{
    [Fact]
    public void Full_stone_effect_uses_the_native_monster_and_grade_fields()
    {
        var stone = new SoulCapture.Stone(SoulCapture.GuardianStone,
            [new SoulCapture.Soul(101, 3, 220, false, true)]);
        var stored = Assert.Single(stone.Effects);
        var messages = new ItemEffectMessages((_, value, diceNum, diceSide) =>
            (EffectFields.AsDice, value, diceNum, diceSide));

        Assert.Equal(new ObjectEffect(SoulCapture.SoulEffect,
                new ObjectEffectCaseValueDice(new(0, 3, 101))),
            messages.Effect(stored));
        Assert.Equal(101, SoulCapture.MonsterOf(stored));
        Assert.Equal(3, SoulCapture.GradeOf(stored));
    }

    [Fact]
    public void Eternal_Harvest_reset_policy_only_marks_steps_with_uncapturable_souls()
    {
        var step = new QuestStep
        {
            Objectives =
            [
                new WorldQuestObjective { TypeId = QuestCatalogue.BringSouls, Parameters = [6693, 101, 1] },
                new WorldQuestObjective { TypeId = QuestCatalogue.BringSouls, Parameters = [6693, 201, 1] },
            ],
        };

        Assert.True(Quests.HasClassicSoulObjective(step, id => id == 201, _ => false));
        Assert.False(Quests.HasClassicSoulObjective(step, id => id is 101 or 201, _ => false));
        Assert.False(Quests.HasClassicSoulObjective(step, _ => false, id => id is 101 or 201));
    }
}
