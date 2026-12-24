using System.Linq;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>Items that hold on to their wearer (items/bound.json) and replies with a price in energy.</summary>
    public sealed class BoundItemsTests
    {
        [Fact]
        public void The_file_names_the_items_and_ignores_the_rest()
        {
            using var doc = JsonDocument.Parse("{\"bound\":[{\"item\":23563},{\"item\":0},{\"why\":\"x\"},7]}");
            Assert.Equal(new[] { 23563 }, BoundItems.Parse(doc.RootElement).ToArray());
        }

        [Fact]
        public void Olonais_ring_is_bound_and_goes_on_a_finger()
        {
            BoundItems.Forget();
            Assert.True(BoundItems.Holds(23563));
            Assert.True(Equipment.MayGoIn(23563, 2));
            Assert.True(Equipment.MayGoIn(23563, 4));
            Assert.False(Equipment.MayGoIn(23563, 0));
        }

        [Fact]
        public void A_reply_can_cost_energy()
        {
            byte[] json = System.Text.Encoding.UTF8.GetBytes(
                "{\"dialogues\":[{\"npc\":1,\"lines\":[{\"message\":2,\"choices\":[{\"reply\":3,\"spendsEnergy\":9999}]}]}]}");
            var choice = NpcDialogueContent.LoadStrict(json, "test").Rows.Single().Value.Value.Line(2)!.Choice(3)!;
            Assert.Equal(9999, choice.SpendsEnergy);
            Assert.False(choice.ExtensionFields.ContainsKey("spendsEnergy"));
            Assert.Equal((9999, 1), CrocuzkoSacrifice.Charge(10000, choice.SpendsEnergy));
        }
    }
}
