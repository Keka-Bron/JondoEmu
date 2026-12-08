using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class CaniaManitouQuestContentTests
{
    [Theory]
    [InlineData(0, false, 7593)]
    [InlineData(2484, false, 7601)]
    [InlineData(0, true, 7599)]
    [InlineData(494, true, 7601)]
    public void Bob_prefers_the_active_Manitou_quest_over_the_finished_predecessor(int active, bool firstFinished, long expected)
    {
        var store = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile));
        var bob = NpcDialogueContent.For(store, 1230, 166855168)!;
        Assert.NotNull(bob);
        var opening = bob.OpeningFor(8, q => q == active, q => q == 2484 && firstFinished, (_, _) => false, (_, _) => false);
        Assert.Equal(expected, opening!.Message);
    }
}
