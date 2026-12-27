using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("npc shops")]
public class DragonChampionShopTests
{
    [Fact]
    public void The_champion_charges_draconic_coins_for_both_skins_and_both_scrolls()
    {
        NpcShops.Initialize();
        TokenShops.Initialize();
        const int champion = 7913;
        var shop = Assert.IsType<TokenShops.Shop>(TokenShops.Of(champion));
        Assert.Equal(32501, shop.TokenGid);
        int[] confirmed = [33665, 33614, 33670, 33671];
        var catalogue = NpcShops.CatalogueOf(champion);
        foreach (int item in confirmed)
        {
            Assert.Contains(item, catalogue);
            Assert.Equal(30, shop.Prices[item]);
            Assert.Equal(30, TokenShops.PriceOf(shop, item));
        }
        Assert.All(catalogue, item => Assert.True(shop.Prices.ContainsKey(item)));
    }
}
