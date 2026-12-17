using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// A hand-written catalogue with "extends" goes after the seller's measured one, and what the
    /// running client's items lack is sold by nobody: the Dofus de la Fuente of client 3.8.
    /// </summary>
    [Collection("npc shops")]
    public class ShopExtensionTests
    {
        [Fact]
        public void An_extending_catalogue_goes_after_the_measured_one()
        {
            string path = Path.Combine(Path.GetTempPath(), $"shops-{System.Guid.NewGuid():N}.json");
            File.WriteAllText(path, """
                { "shops": [
                    { "npc": 900001, "items": [ { "gid": 11 }, { "gid": 12 } ] },
                    { "npc": 900001, "extends": true, "items": [ { "gid": 12 }, { "gid": 13, "criterion": "PL>9" } ] },
                    { "npc": 900002, "items": [ { "gid": 21 } ] },
                    { "npc": 900002, "items": [ { "gid": 22 } ] }
                ] }
                """);
            try
            {
                NpcShops.Forget();
                NpcShops.ApplyAuthored(path);
                Assert.Equal(new[] { 11, 12, 13 }, NpcShops.CatalogueOf(900001));
                Assert.Equal(new[] { 22 }, NpcShops.CatalogueOf(900002));

                NpcShops.KeepKnown(new HashSet<int> { 11, 13, 22 });
                Assert.Equal(new[] { 11, 13 }, NpcShops.CatalogueOf(900001));
                Assert.Equal(new[] { 22 }, NpcShops.CatalogueOf(900002));
            }
            finally
            {
                NpcShops.Forget();
                File.Delete(path);
            }
        }

        [Fact]
        public void The_Dofus_seller_also_sells_the_Dofus_of_the_Source()
        {
            NpcShops.Forget();
            NpcShops.ApplyAuthored(Paths.ContentFile(NpcShops.AuthoredFile));
            Assert.Contains(34577, NpcShops.CatalogueOf(5549));

            // A 3.6 server knows no such item.
            NpcShops.KeepKnown(new HashSet<int> { 694, 737 });
            Assert.DoesNotContain(34577, NpcShops.CatalogueOf(5549));
            NpcShops.Forget();
        }
    }
}
