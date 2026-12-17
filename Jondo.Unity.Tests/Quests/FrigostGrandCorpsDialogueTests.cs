using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class FrigostGrandCorpsDialogueTests
{
    [Theory]
    [InlineData(false, false, 7714)]
    [InlineData(true, false, 19030)]
    [InlineData(true, true, 7714)]
    public void Albert_opens_the_duel_only_after_receiving_the_herb(
        bool delivered, bool deliveredToNinae, long expected)
    {
        var store = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile), _ => { });
        var dialogue = NpcDialogueContent.For(store, 1251, 54534177)!;
        var line = dialogue.OpeningFor(
            9, quest => quest == 1569, _ => false, (_, _) => false,
            (quest, objective) => quest == 1569 &&
                (objective == 9078 && delivered || objective == 9079 && deliveredToNinae));
        Assert.Equal(expected, line!.Message);
    }
}
