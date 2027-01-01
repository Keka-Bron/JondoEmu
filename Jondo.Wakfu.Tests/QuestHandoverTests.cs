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

    /// <summary>What is asked for in a talk to be seen, worn or spoken of, and stays with who has it: the client's words do not say that it is given.</summary>
    private static readonly int[] _onlyShown =
    [
        21599,                                                    // the Luminescent Amulet, to Mishell and to Jenry
        21598,                                                    // the Rikiki Wand, to Mishell
        20429,                                                    // the page from the stomach of a Crocodyl: "do you recognize it?"
        20996,                                                    // the Imperfect Kel'Dwa, to Otomai: the client does not tell whether he keeps it, so it stays
        21779,                                                    // the eye of any Badgerox, which Kali does not want
    ];

    /// <summary>The things that a reply of the client wants in the bags, and how many: the fewest, when it asks for one more of what is worn.</summary>
    internal static IReadOnlyDictionary<int, int> AskedBy(string criterion) =>
        System.Text.RegularExpressions.Regex.Matches(criterion, @"GetItemQuantity\((\d+)\)\s*(>=|>)\s*(\d+)")
            .Select(each => (Item: int.Parse(each.Groups[1].Value), Many: int.Parse(each.Groups[3].Value) + (each.Groups[2].Value == ">" ? 1 : 0)))
            .Where(each => each.Many > 0 && !_onlyShown.Contains(each.Item)).GroupBy(each => each.Item).ToDictionary(same => same.Key, same => same.Min(each => each.Many));

    /// <summary>
    /// Every reply of the client that asks for things and ends a goal takes them, as many as it asks for: 36 goals left them in the bags, and one of them repeats.
    /// Whoever writes the next one and forgets hears of it here.
    /// </summary>
    [Fact]
    public void Whatever_is_handed_over_is_taken()
    {
        if (StoryBook.Shipped is not { } story)
            return;
        QuestContent content = story.Quests.Content;
        List<string> free = [];
        int paid = 0;
        foreach (var reply in story.Dialogs.Values.SelectMany(dialog => dialog.Replies).DistinctBy(reply => reply.Id))
        {
            if (content.Ends.GetValueOrDefault(reply.Id) is not (not 0 and var goal) || AskedBy(reply.Criterion) is not { Count: > 0 } asked)
                continue;
            IReadOnlyDictionary<int, int>[] takes = [content.Goals.GetValueOrDefault(goal)?.Items ?? new Dictionary<int, int>(), .. story.People.Deeds.GetValueOrDefault(reply.Id)?.All.Select(deed => deed.Takes) ?? []];
            // What an answer takes before this one, or the next one after it, is not taken again.
            bool Elsewhere(int item) => story.People.Deeds.Where(deed => deed.Key != reply.Id && deed.Value.All.Any(each => each.Takes.ContainsKey(item) && each.Goals.Contains(goal))).Any()
                || content.Goals.Any(each => each.Key != goal && each.Value.Items.ContainsKey(item) && story.Quests.OfGoal.GetValueOrDefault(each.Key)?.Id == story.Quests.OfGoal.GetValueOrDefault(goal)?.Id);
            string[] left = [.. asked.Where(each => !takes.Any(taken => taken.GetValueOrDefault(each.Key) == each.Value) && !Elsewhere(each.Key)).Select(each => $"{each.Value} of {each.Key}")];
            if (left.Length > 0)
                free.Add($"reply {reply.Id} ends goal {goal} of quest {story.Quests.OfGoal.GetValueOrDefault(goal)?.Id} and leaves {string.Join(", ", left)}");
            else
                paid++;
        }

        Assert.True(free.Count == 0, string.Join("\n", free));
        Assert.True(paid > 100, $"only {paid}");
    }

    /// <summary>The same for what is asked for halfway through a talk, in the quests that can be ended: some answer, or some goal, takes it.</summary>
    [Fact]
    public void No_quest_ends_with_what_it_wanted_still_in_the_bags()
    {
        if (StoryBook.Shipped is not { } story)
            return;
        QuestContent content = story.Quests.Content;
        var taken = content.Goals.Values.SelectMany(goal => goal.Items.Keys).Concat(story.People.Deeds.Values.SelectMany(deed => deed.All).SelectMany(deed => deed.Takes.Keys)).ToHashSet();
        bool CanEnd(int quest) => story.Quests.Quests.GetValueOrDefault(quest)?.Goals.All(goal => content.Goals.ContainsKey(goal.Id) || content.Ends.Values.Contains(goal.Id)
            || story.People.Deeds.Values.Any(deed => deed.All.Any(each => each.Goals.Contains(goal.Id)))) == true;
        const int larvalSet = 3885;                               // it is to be worn
        string[] free = [.. from reply in story.Dialogs.Values.SelectMany(dialog => dialog.Replies).DistinctBy(reply => reply.Id)
                            let running = System.Text.RegularExpressions.Regex.Match(reply.Criterion, @"(?<!not )IsAchievementRunning\((\d+)\)")
                            where running.Success && int.Parse(running.Groups[1].Value) is not larvalSet and var quest && CanEnd(quest)
                            from asked in AskedBy(reply.Criterion)
                            where !taken.Contains(asked.Key)
                            select $"reply {reply.Id} of quest {running.Groups[1].Value} asks for {asked.Value} of {asked.Key}, which nothing takes"];
        Assert.True(free.Length == 0, string.Join("\n", free));
    }

    private static HashSet<int> Named(string criterion, string question, bool so) =>
        [.. System.Text.RegularExpressions.Regex.Matches(criterion, $@"(not\s+|!\s*)?{question}\((\d+)\)").Where(each => each.Groups[1].Success != so).Select(each => int.Parse(each.Groups[2].Value))];

    /// <summary>What a reply leads to may not be said before a goal that comes after its own: Patwick's went on to the priestess of two goals later.</summary>
    [Fact]
    public void No_reply_leads_to_the_words_of_a_later_goal()
    {
        if (StoryBook.Shipped is not { } story)
            return;
        const string done = "IsAchievementObjectiveComplete";
        HashSet<int> Before(int goal, HashSet<int> seen)
        {
            foreach (int each in Named(story.Quests.Goals.GetValueOrDefault(goal)?.Before ?? "", done, so: true))
                if (seen.Add(each))
                    Before(each, seen);
            return seen;
        }

        string[] wrong = [.. from reply in story.Dialogs.Values.SelectMany(dialog => dialog.Replies).DistinctBy(reply => reply.Id)
                             where story.Dialogs.ContainsKey(story.People.Replies.GetValueOrDefault(reply.Id))
                             let page = story.Dialogs[story.People.Replies[reply.Id]]
                             let open = Named(reply.Criterion, done, so: false).Append(story.Quests.Content.Ends.GetValueOrDefault(reply.Id)).ToHashSet()
                             from goal in Named(page.When, done, so: true)
                             where Before(goal, []).Overlaps(open)
                             select $"reply {reply.Id} leads to {page.Id}, which waits for goal {goal}"];
        Assert.True(wrong.Length == 0, string.Join("\n", wrong));
    }

    /// <summary>Where the client has somebody begin to speak of a quest, nobody of ours begins further on: of four talks of Wabbit Island only the last page was seen.</summary>
    [Fact]
    public void Nobody_begins_a_talk_of_a_quest_at_its_end()
    {
        if (StoryBook.Shipped is not { } story)
            return;
        HashSet<int> opened = [.. story.People.Npcs.SelectMany(story.OpeningsOf).Select(each => each.Dialog), .. story.Routes.Select(route => route.Leaf.Dialog)];
        HashSet<int> followed = [.. story.People.Replies.Values];
        List<string> wrong = [];
        foreach (var first in story.Dialogs.Values.Where(each => each.When.Contains("IsAchievementRunning", StringComparison.Ordinal) && !opened.Contains(each.Id) && !followed.Contains(each.Id)))
        {
            HashSet<int> seen = [first.Id];
            for (Queue<int> next = new([first.Id]); next.TryDequeue(out int page);)
                foreach (int after in story.Dialogs[page].Replies.Select(reply => story.People.Replies.GetValueOrDefault(reply.Id)).Where(story.Dialogs.ContainsKey).Where(seen.Add))
                    next.Enqueue(after);
            wrong.AddRange(seen.Where(opened.Contains).Select(page => $"somebody begins with {page}, and the client with {first.Id}"));
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>Kali says no to the eye of any Badgerox, wants the left one of their chief, and it is the last thing to give her.</summary>
    [Fact]
    public void Kali_takes_only_the_left_eye_and_only_at_the_end()
    {
        if (StoryBook.Shipped is not { } story)
            return;
        QuestContent content = story.Quests.Content;
        Assert.Equal([7423, 7426, 7427], new[] { 9949, 9953, 9950 }.Select(reply => content.Ends[reply]));
        Assert.False(content.Ends.ContainsKey(9960));
        Assert.Empty(content.Goals[7427].Talk);
        Assert.Equal(1, content.Goals[7427].Items[22492]);
    }
}
