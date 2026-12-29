using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

public sealed class QuestHandoverTests
{
    [Fact]
    public void Amakna_exchanges_personal_items_before_the_Bonta_invitation()
    {
        if (StoryBook.Shipped is not { } story) return;
        var book = story.Quests;
        foreach (var (goal, item) in new[] { (5347, 19660), (5349, 19665) })
        {
            var exchange = book.Content.Goals[goal];
            Assert.True(exchange.IndividualHandIn);
            Assert.Equal(1, exchange.Items[item]);
        }
        Assert.Equal(2714, book.Content.Goals[11377].Quest);
        Assert.Contains(2715, book.After[2714]);
        Assert.Equal(0, book.Content.Goals[5351].Reach);
        Assert.Equal(5351, book.Content.Ends[8254]);
    }

    [Fact]
    public void Jenry_identifies_each_Bonta_relic_before_Sidimote()
    {
        if (StoryBook.Shipped is not { } story) return;
        var book = story.Quests;
        Assert.Equal(5579, book.Content.Ends[8551]);
        var exchange = book.Content.Goals[5579];
        Assert.True(exchange.IndividualHandIn);
        Assert.Equal(1, exchange.Items[20023]);
        Assert.Equal(2770, book.Content.Goals[11378].Quest);
        Assert.Contains(2771, book.After[2770]);
    }

    [Theory]
    [InlineData(true, 354, true, true, true)]
    [InlineData(true, 354, false, true, false)]
    [InlineData(true, 354, false, false, true)]
    [InlineData(true, 516, false, true, true)]
    [InlineData(false, 354, false, true, true)]
    public void Party_payment_only_covers_shared_goals(bool hero, int category, bool individual, bool paid, bool required)
    {
        var goal = new GoalContent { IndividualHandIn = individual };
        Assert.Equal(required, QuestHandler.RequiresHandIn(hero, category, goal, paid));
    }
}
