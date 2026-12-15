using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

public sealed class EternalHarvestSoulResetTests
{
    [Fact]
    public void An_Eternal_Harvest_step_is_obsolete_only_when_it_requests_a_classic_monster_soul()
    {
        QuestObjective Soul(int monster) => new()
        {
            TypeId = QuestCatalogue.BringSouls,
            Parameters = new[] { 6693, monster, 1 },
        };

        var step = new QuestStep { Objectives = new[] { Soul(101), Soul(102) } };
        Assert.True(QuestEngine.HasClassicSoulObjective(step, _ => false, _ => false));
        Assert.False(QuestEngine.HasClassicSoulObjective(step, id => id is 101 or 102, _ => false));
        Assert.False(QuestEngine.HasClassicSoulObjective(step, _ => false, id => id is 101 or 102));
    }

    [Fact]
    public void A_mixed_step_still_resets_when_any_requested_soul_is_from_a_classic_monster()
    {
        var step = new QuestStep
        {
            Objectives = new[]
            {
                new QuestObjective { TypeId = QuestCatalogue.BringSouls, Parameters = new[] { 6693, 101, 1 } },
                new QuestObjective { TypeId = QuestCatalogue.BringSouls, Parameters = new[] { 6693, 201, 1 } },
            },
        };

        Assert.True(QuestEngine.HasClassicSoulObjective(step, id => id == 201, _ => false));
    }
}
