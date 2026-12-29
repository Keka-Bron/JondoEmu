using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

public sealed class QuestHandoverTests
{
    [Fact]
    public void The_cook_requires_ten_pieces_from_each_character_on_the_hand_in_reply()
    {
        if (StoryBook.Shipped is not { } story) return;
        var goals = story.Quests.Content.Goals;
        Assert.Equal(720, goals[3083].World);
        Assert.Equal(3083, goals[3084].RequiresGoal);
        Assert.Empty(goals[3084].Talk);
        Assert.Contains(3084, story.People.Deeds[5618].Goals);
        Assert.Empty(goals[3085].Use);
        Assert.Equal(new[] { 2812, 2816, 2817, 2818 }, goals[3085].Kill);
        Assert.Equal(10, goals[3085].Times);
        var delivery = goals[3086];
        Assert.Empty(delivery.Talk);
        Assert.Equal(3085, delivery.RequiresGoal);
        Assert.True(delivery.IndividualHandIn);
        Assert.Equal(10, delivery.Items[17829]);
        int cap = story.Quests.Content.DropLimits[17829];
        Assert.Equal(delivery.Items[17829], cap);
        Assert.Equal(3, QuestHandler.RemainingDrop(cap, 6, 3));
        Assert.Equal(1, QuestHandler.RemainingDrop(cap, 9, 3));
        Assert.Equal(0, QuestHandler.RemainingDrop(cap, 12, 3));
        Assert.Contains(3086, story.People.Deeds[5619].Goals);
        Assert.Equal(2327, story.People.Replies[5619]);
        Assert.True(story.People.Deeds[5629].OnlyMissing);
        Assert.Equal(1, story.People.Deeds[5629].Gives[17831]);
    }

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

    [Fact]
    public void Milo_finishes_the_excavation_briefing_only_after_the_last_reply()
    {
        if (StoryBook.Shipped is not { } story) return;
        var book = story.Quests;
        Assert.Empty(book.Content.Goals[6090].Talk);
        Assert.Equal(3740, story.People.Replies[9407]);
        Assert.Equal(3741, story.People.Replies[9408]);
        Assert.False(book.Content.Ends.ContainsKey(9407));
        Assert.False(book.Content.Ends.ContainsKey(9408));
        Assert.Equal(6090, book.Content.Ends[9409]);
    }

    [Fact]
    public void Jenry_exchanges_the_third_relic_for_each_hero_and_credits_the_chapter()
    {
        if (StoryBook.Shipped is not { } story) return;
        var book = story.Quests;
        Assert.Equal(6088, book.Content.Ends[9019]);
        var exchange = book.Content.Goals[6088];
        Assert.True(exchange.IndividualHandIn);
        Assert.Equal(1, exchange.Items[20238]);
        Assert.Equal(2929, book.Content.Goals[11379].Quest);
        Assert.Contains(2930, book.After[2929]);
    }

    [Fact]
    public void Sidimote_negotiation_requires_an_agreement_after_entering_the_office()
    {
        if (StoryBook.Shipped is not { } story) return;
        var book = story.Quests;
        Assert.Contains(2927, book.After[2771]);
        Assert.False(book.Unlocked(2927, new QuestLog()));
        Assert.True(book.Unlocked(2927, new QuestLog { Finished = { [2771] = 1 } }));
        foreach (int reply in new[] { 8840, 8842, 8846, 9008, 9013, 9096 })
            Assert.False(book.Content.Ends.ContainsKey(reply));
        Assert.Equal(6048, book.Content.Ends[8909]);
        Assert.Equal(3524, story.People.Replies[8840]);
        Assert.Equal(3528, story.People.Replies[8842]);
        Assert.Equal(3605, story.People.Replies[9096]);
        Assert.Equal(0, story.People.Replies[9095]);
        Assert.Equal(6068, book.Content.Ends[8998]);
    }

    [Theory]
    [InlineData(8985, 6059, 9436, 1)]
    [InlineData(8986, 6060, 20665, 1)]
    [InlineData(8987, 6062, 11843, 1)]
    [InlineData(8993, 6061, 12284, 10)]
    [InlineData(8994, 6063, 2340, 100)]
    public void Sidimote_supplies_are_taken_from_each_participant(int reply, int goal, int item, int amount)
    {
        if (StoryBook.Shipped is not { } story) return;
        var content = story.Quests.Content;
        Assert.Equal(goal, content.Ends[reply]);
        Assert.Equal(3568, story.People.Replies[reply]);
        Assert.False(story.People.Deeds.ContainsKey(reply));
        Assert.True(content.Goals[goal].IndividualHandIn);
        Assert.Equal(amount, content.Goals[goal].Items[item]);
        Assert.Single(content.Goals[goal].Items);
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
