using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The Bouftou hat and its two neighbours, set by their place in a run of hats: see the last
    /// note of datos/equipment_skins.json.
    /// </summary>
    public class EquipmentSkinsTests
    {
        [Theory]
        [InlineData(2411, 239)] // Sombrero de jalato, icon 16041
        [InlineData(2438, 240)] // Jalasombrero Real, icon 16042
        [InlineData(2447, 241)] // Gelosombrero, icon 16043
        public void The_hats_between_icons_16040_and_16044_show(int item, int skin)
        {
            Assert.Equal(skin, EquipmentSkins.SkinOf(item));
        }

        [Fact]
        public void The_shield_with_the_Bouftou_shield_icon_wears_the_Bouftou_shield()
        {
            Assert.Equal(EquipmentSkins.SkinOf(18666), EquipmentSkins.SkinOf(17628));
            Assert.Equal(67, EquipmentSkins.SkinOf(17628));
        }
    }
}
