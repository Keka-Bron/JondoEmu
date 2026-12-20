using System;
using System.IO;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// What a vendor charges and what he pays back. The measured catalogue left 5,191 items at the
    /// tournament server's one kama while a vendor buys back at a tenth of the template's price: a
    /// level 49 cape bought for 1 and sold back for 490, as often as one liked.
    /// </summary>
    [Collection("npc shops")]
    public sealed class NpcShopPriceTests
    {
        /// <summary>The Capa Sanguinea, level 49, 4900 kamas in its template.</summary>
        private const int Cape = 2383;

        /// <summary>The Blé: no price in its template, and no vendor's catalogue writes one.</summary>
        private const int Wheat = 289;

        /// <summary>An item no catalogue sells, 12000 kamas in its template.</summary>
        private const int Unsold = 15422;

        private readonly ITestOutputHelper _output;

        public NpcShopPriceTests(ITestOutputHelper output) => _output = output;

        [Fact]
        public void An_item_without_a_catalogue_price_costs_its_template_s_price()
        {
            if (NpcShops.TemplatePriceOf(Cape) == 0) return;   // no item data
            NpcShops.Forget();
            try
            {
                Assert.Equal(4900, NpcShops.PriceOf(Cape));
                Assert.Equal(490, NpcShops.BuyBackOf(Cape, 1));

                // Nothing anywhere: one kama, never free.
                Assert.Equal(0, NpcShops.TemplatePriceOf(Wheat));
                Assert.Equal(NpcShops.DefaultPrice, NpcShops.PriceOf(Wheat));
                Assert.Equal(0, NpcShops.BuyBackOf(Wheat, 10));
            }
            finally
            {
                NpcShops.Forget();
            }
        }

        [Fact]
        public void The_cape_vendor_sells_it_at_its_template_price()
        {
            NpcShops.Forget();
            NpcShops.Initialize();
            try
            {
                if (NpcShops.Count == 0 || NpcShops.TemplatePriceOf(Cape) == 0) return;   // no shop data
                int vendor = AllSellers().FirstOrDefault(npc => NpcShops.CatalogueOf(npc).Contains(Cape));
                Assert.NotEqual(0, vendor);
                Assert.Equal(4900, NpcShops.PriceOf(vendor, Cape));
                Assert.True(NpcShops.BuyBackOf(Cape, 1) < NpcShops.PriceOf(vendor, Cape));
            }
            finally
            {
                NpcShops.Forget();
            }
        }

        /// <summary>
        /// A hand-written price below a tenth of the template: the vendor would pay more for it than
        /// he asks. What he pays back stops at what he charges.
        /// </summary>
        [Fact]
        public void The_buy_back_never_pays_more_than_the_cheapest_vendor_charges()
        {
            if (NpcShops.TemplatePriceOf(Unsold) != 12000) return;   // no item data
            string path = Path.Combine(Path.GetTempPath(), $"shops-{Guid.NewGuid():N}.json");
            File.WriteAllText(path, $$"""
                { "shops": [ { "npc": 900101, "items": [ { "gid": {{Unsold}}, "price": 5 } ] } ] }
                """);
            NpcShops.Forget();
            try
            {
                Assert.Null(NpcShops.CheapestKamaPriceOf(Unsold));
                Assert.Equal(1200, NpcShops.BuyBackOf(Unsold, 1));

                NpcShops.ApplyAuthored(path);
                Assert.Equal(5, NpcShops.PriceOf(900101, Unsold));
                Assert.Equal(5, NpcShops.CheapestKamaPriceOf(Unsold));
                Assert.Equal(5, NpcShops.UnitBuyBackOf(Unsold));
                Assert.Equal(15, NpcShops.BuyBackOf(Unsold, 3));
            }
            finally
            {
                NpcShops.Forget();
                File.Delete(path);
            }
        }

        /// <summary>
        /// Every item of every shop that takes kamas: buying it and selling it back to any vendor
        /// never leaves the player richer. And an item no catalogue prices costs its template's price.
        /// </summary>
        [Fact]
        public void No_shop_item_can_be_bought_and_sold_back_at_a_profit()
        {
            NpcShops.Forget();
            NpcShops.Initialize();
            try
            {
                if (NpcShops.Count == 0) return;   // no shop data
                TokenShops.Initialize();
                int checkedItems = 0, atDefault = 0;
                var loops = new System.Collections.Generic.List<string>();
                var unpriced = new System.Collections.Generic.List<string>();
                foreach (int npc in AllSellers())
                {
                    if (TokenShops.Of(npc) != null) continue;
                    foreach (int gid in NpcShops.CatalogueOf(npc))
                    {
                        long price = NpcShops.PriceOf(npc, gid), back = NpcShops.UnitBuyBackOf(gid);
                        checkedItems++;
                        if (back > price) loops.Add($"{npc}/{gid}: bought {price}, sold back {back}");
                        if (price == NpcShops.DefaultPrice && NpcShops.CataloguePriceOf(npc, gid) == null) atDefault++;
                        long template = NpcShops.TemplatePriceOf(gid);
                        if (NpcShops.CataloguePriceOf(npc, gid) == null && template > 0 && price != template)
                            unpriced.Add($"{npc}/{gid}: {price} with template {template}");
                    }
                }
                _output.WriteLine($"{checkedItems} shop items in kamas, {atDefault} at {NpcShops.DefaultPrice} kama " +
                                  "for want of any price.");
                Assert.True(checkedItems > 0);
                Assert.Empty(loops);
                Assert.Empty(unpriced);
            }
            finally
            {
                NpcShops.Forget();
            }
        }

        /// <summary>Every seller with a catalogue, spawned or not.</summary>
        private static int[] AllSellers()
            => Enumerable.Range(1, 20000).Where(NpcShops.Sells).ToArray();
    }
}
