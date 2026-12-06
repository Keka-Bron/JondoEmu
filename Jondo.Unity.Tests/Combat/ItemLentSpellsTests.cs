using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A worn item lends its spell for the fight (content/items/lent_spells.json): the
    /// Atrapapesadillas of «Quatre contre un» gives «Atrapapesadillas», the spell that ends the four
    /// Horlemar.
    /// </summary>
    public sealed class ItemLentSpellsTests
    {
        [Fact]
        public void Rows_without_an_item_or_a_spell_are_left_out()
        {
            var rows = ItemLentSpells.Parse("{\"lent\":[{\"item\":1,\"spell\":2},{\"item\":3},{\"spell\":4,\"grade\":2}]}");
            Assert.Equal(new[] { (1, 2, 1) }, rows);
        }

        [Fact]
        public void The_nightmare_catcher_lends_its_spell()
        {
            string path = Paths.ContentFile(ItemLentSpells.File);
            if (!File.Exists(path)) return;
            var rows = ItemLentSpells.Parse(File.ReadAllText(path));
            Assert.Contains(rows, r => r.Item == 21878 && r.Spell == 14995 && r.Grade == 1);
        }
    }
}
