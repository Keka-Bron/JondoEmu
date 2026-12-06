using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The Gobball Headgear and its two neighbours, set by their place in a run of hats whose icons
    /// follow one another (16041-16043) in datos/equipment_skins.json.
    /// </summary>
    public class EquipmentSkinsTests
    {
        [Theory]
        [InlineData(2411, 239)] // Gobball Headgear, icon 16041
        [InlineData(2438, 240)] // Royal Gobball Headgear, icon 16042
        [InlineData(2447, 241)] // Jelleadgear, icon 16043
        public void The_hats_between_icons_16040_and_16044_show(int item, int skin)
        {
            Assert.Equal(skin, EquipmentSkins.SkinOf(item));
        }

        [Fact]
        public void The_Experimental_Wool_Shield_wears_the_Gobball_Shield()
        {
            Assert.Equal(EquipmentSkins.SkinOf(18666), EquipmentSkins.SkinOf(17628));
            Assert.Equal(67, EquipmentSkins.SkinOf(17628));
        }
    }
}
