using System.IO;
using System.Linq;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The mark over an NPC's head must cover a free-text objective one of its replies closes
    /// (Quests.InProgressWith asks <see cref="NpcDialogue.HasReplyFor"/>): the investigator of
    /// «Tel est pris qui croyait prendre» closes 14115 with «Explicarle el plan».
    /// </summary>
    public class ReplyClosesFreeTextObjectiveTests
    {
        [Fact]
        public void A_tree_reply_that_completes_an_objective_is_found_for_that_objective_only()
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, @"{ ""dialogues"": [ { ""npc"": 4466, ""map"": 0, ""opening"": 31496,
                    ""lines"": [ { ""message"": 31496, ""choices"": [
                        { ""reply"": 38055, ""next"": 31497, ""quest"": 1977, ""beforeObjective"": 14117,
                          ""completes"": 14115, ""params"": [[30, 14115]] } ] } ] } ] }");
                var tree = NpcDialogueContent.Load(path).Rows.Single().Value.Value;
                Assert.True(tree.HasReplyFor(14115));
                Assert.False(tree.HasReplyFor(14117));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
