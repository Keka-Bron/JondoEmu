using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public class DragonTransformationTests
{
    [Theory]
    [InlineData(32515, 847, 5107)]
    [InlineData(32516, 848, 5108)]
    [InlineData(32517, 849, 5111)]
    [InlineData(32518, 850, 5112)]
    [InlineData(32519, 851, 5109)]
    [InlineData(32520, 852, 5110)]
    public void The_dragon_matches_its_potion_and_the_map_model(int item, int alteration, int bones)
    {
        DatabaseManager.ItemEffectData gain = new() { EffectId = 2892, DiceNum = alteration };
        DatabaseManager.ItemEffectData dismount = new() { EffectId = 949, Value = 1 };
        Assert.True(BonusItemHandler.GivesAlterations([gain, dismount], item));
        Assert.True(BonusItemHandler.GivesAlterations([dismount, gain], item));
        Assert.False(BonusItemHandler.GivesAlterations([gain, dismount], item + 1));
        Assert.False(BonusItemHandler.GivesAlterations([gain, dismount, new() { EffectId = 192 }], item));
        Assert.False(BonusItemHandler.GivesAlterations([gain, dismount]));
        Assert.Equal($"{{{bones}}}", DragonTransformations.Look(alteration));
    }

    [Fact]
    public void The_seasonal_vitality_bonus_is_not_a_dragon_costume()
    {
        Assert.Null(DragonTransformations.Look(853));
        Assert.Null(DragonTransformations.Look(0));
    }
}
