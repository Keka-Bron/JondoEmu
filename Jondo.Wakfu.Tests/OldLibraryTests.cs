using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

public sealed class OldLibraryTests
{
    [Theory]
    [InlineData(26303, true)]
    [InlineData(26304, false)]
    [InlineData(26305, false)]
    [InlineData(26306, false)]
    public void Only_the_codex_and_its_victory_give_credit(int element, bool codex)
    {
        var story = NpcContent.Load(new WakfuSettings().ContentFolder);
        var touch = Assert.Single(story.Touches, t => t.World == 1033 && t.Element == element);
        Assert.Equal("IsAchievementRunning(2761) or IsAchievementRunning(2762)", touch.When);
        var deed = touch.Deed;
        Assert.Equal(3901, deed.Fight);
        Assert.Equal(125, deed.Health);
        Assert.Null(deed.Lost);
        if (codex)
        {
            Assert.Equal([5567], deed.Goals);
            Assert.Equal([3902, 3901], deed.With);
            Assert.Equal([5568], deed.Won!.Goals);
        }
        else
        {
            Assert.Empty(deed.Goals);
            Assert.Equal([3902], deed.With);
            Assert.Null(deed.Won);
        }
    }

    [Theory]
    [InlineData(26236, false)]
    [InlineData(26237, false)]
    [InlineData(26238, true)]
    public void Only_Khans_grave_leads_to_the_team(int element, bool khan)
    {
        var story = NpcContent.Load(new WakfuSettings().ContentFolder);
        var touch = Assert.Single(story.Touches, t => t.World == 1034 && t.Element == element);
        Assert.Contains("IsAchievementObjectiveComplete(5569)", touch.When);
        if (khan)
        {
            Assert.Contains("IsAchievementRunning(2764)", touch.When);
            Assert.Equal([5570], touch.Deed.Goals);
            Assert.Equal(3961, touch.Deed.Fight);
            Assert.Equal([3960, 3966], touch.Deed.With);
            Assert.Equal([5571], touch.Deed.Won!.Goals);
        }
        else
        {
            Assert.Empty(touch.Deed.Goals);
            Assert.Equal(3903, touch.Deed.Fight);
            Assert.Null(touch.Deed.Won);
        }
    }
}
