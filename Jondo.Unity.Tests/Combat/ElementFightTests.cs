using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    public class ElementFightTests
    {
        [Fact]
        public void An_element_reported_as_zero_starts_no_reply_fight_of_its_map()
        {
            // Vantarde Smis (3763) is fought by a reply to his NPC on this map; those rows carry no
            // element, and an element id of 0 used to match them and start the fight on its own.
            const long map = 137367552;
            Assert.Null(NpcFights.ForElement(map, 0, _ => false));
        }
    }
}
