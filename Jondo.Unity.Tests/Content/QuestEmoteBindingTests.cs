using System.IO;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public class QuestEmoteBindingTests
    {
        [Fact]
        public void Statue_objective_asks_for_the_ivory_and_ebony_attitudes_with_both_dofus_worn()
        {
            var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
            var row = Assert.IsType<QuestBinding>(book.Of(14627));
            Assert.Equal(QuestBindingKind.Emote, row.Kind);
            Assert.Equal(new[] { 181, 182 }, row.Emotes);
            Assert.Equal(new[] { 7114, 7115 }, row.Wears);
            Assert.Equal(207621128L, row.MapId);
        }
    }
}
