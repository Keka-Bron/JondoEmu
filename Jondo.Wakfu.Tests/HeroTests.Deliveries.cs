using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

/// <summary>What is handed over to somebody in a talk, for the one who leads and for its hero.</summary>
public sealed partial class HeroTests
{
    private static IEnumerable<int> Deliveries =>
    [
        4203, 1714, 1715, 1716, 1717, 1718, 1719, 1720, 1721, 5595, 7427, 7620, 8254, 9297, 9649, 10078, 10114, 10115, 10116, 10117, 10118, 10759, 10779, 10850, 11062, 11074, 11075, 11076,
        11181, 11182, 11183, 11268, 11273, 11297, 11309, 11843,
    ];

    /// <summary>With one thing less nothing is taken and nothing is done; with all of it, just that, once; and each pays for its own.</summary>
    [Fact]
    public async Task Each_hands_over_its_own_all_of_it_once_or_nothing()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection owner = Of(Player);
        QuestHandler handler = _server.Parts.Quests;
        QuestBook book = handler.Book!;
        Belongings own = owner.Belongings!;
        Assert.Single(handler.HeroesOf(owner));
        var replies = Dialog.All(folder).Values.SelectMany(dialog => dialog.Replies).DistinctBy(reply => reply.Id).ToDictionary(reply => reply.Id);
        var people = Server.World.NpcContent.Load(new WakfuSettings().ContentFolder);
        List<string> wrong = [];
        foreach (int goal in Deliveries)
        {
            Quest quest = book.OfGoal[goal];
            DialogReply reply = replies[book.Content.Ends.First(each => each.Value == goal).Key];
            // A reply may end another goal as well, which takes the rest of what it asks for.
            int[] also = [.. people.Deeds.GetValueOrDefault(reply.Id)?.Goals ?? []];
            IReadOnlyDictionary<int, int> asked = QuestHandoverTests.AskedBy(reply.Criterion),
                takes = also.Prepend(goal).SelectMany(each => book.Content.Goals[each].Items).ToDictionary();
            async Task SayAsync()
            {
                if (also.Length > 0 && handler.QuestionsOf(owner)?.Holds(reply.Criterion) != true && !handler.LogOf(_first).Goals.Contains(goal))
                    return;                                                                              // it is not offered
                await handler.RepliedAsync(owner, reply.Id, reply.Criterion);
                await handler.DoneAsync(owner, also);
            }

            void Check(bool right, string what)
            {
                if (!right)
                    wrong.Add($"goal {goal} of quest {quest.Id}: {what}");
            }

            Check(asked.Count > 0 && asked.OrderBy(each => each.Key).SequenceEqual(takes.OrderBy(each => each.Key)), "it does not take what the client asks for");
            // All is done but what the answer wants still to do, and something else is left, so that the quest does not end here.
            bool IsBefore(int other) => System.Text.RegularExpressions.Regex.IsMatch(quest.Goals.Single(each => each.Id == goal).Before + reply.Criterion, $@"(?<!not )IsAchievementObjectiveComplete\({other}\)");
            bool IsAfter(int other) => System.Text.RegularExpressions.Regex.IsMatch(reply.Criterion, $@"not\s+IsAchievementObjectiveComplete\({other}\)");
            int left = quest.Goals.Select(each => each.Id).LastOrDefault(each => each != goal && !IsBefore(each));
            foreach (long who in new[] { _first, _hero })
            {
                QuestLog log = who == _first ? owner.Quests! : owner.HeroQuests.GetOrAdd(who, handler.LogOf);
                log.Finished.Remove(quest.Id);
                log.Started[quest.Id] = 1;
                log.Goals.ExceptWith(quest.Goals.Select(each => each.Id));
                log.Goals.UnionWith(quest.Goals.Select(each => each.Id).Where(each => each != goal && each != left && !IsAfter(each) && !also.Contains(each)));
                _store.Storage.Quests.Save(who, log);
            }

            foreach (Belongings bags in new[] { own, Has(_hero) })
                foreach (OwnedItem old in bags.Bags.ToList().SelectMany(bag => bags.In(bag.Uid)).ToList())
                    bags.Remove(old.Uid);
            bool Done(long who) => also.Prepend(goal).All(handler.LogOf(who).Goals.Contains);
            foreach (var (item, many) in takes)
                own.Add(item, many, out _);
            (int last, int _) = takes.Last();
            own.Take(last, 1);
            await SayAsync();
            Check(!Done(_first) && takes.All(each => own.Count(each.Key) == each.Value - (each.Key == last ? 1 : 0)), "with one less it was done, or something was taken");

            own.Add(last, 4, out _);                                                                     // now there are three to spare
            await SayAsync();
            Check(Done(_first) && takes.All(each => own.Count(each.Key) == (each.Key == last ? 3 : 0)), $"it was not done, or something else was taken: {string.Join(", ", takes.Select(each => own.Count(each.Key)))} left");
            Check(!Done(_hero), "the hero, who has none of it, got it for nothing");

            if (reply.Criterion.Contains("not IsHero()", StringComparison.Ordinal))
                continue;
            foreach (var (item, many) in takes)
                Has(_hero).Add(item, many, out _);
            own.Add(last, takes[last], out _);
            await SayAsync();
            Check(Done(_hero), "the hero had it all and it was not done");
            Check(takes.Keys.All(item => Has(_hero).Count(item) == 0), "the hero did not pay for its own");
            Check(own.Count(last) == 3 + takes[last], "it was taken again from who had done it");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
    /// <summary>The hundred Souper-Glou of the season may be of any kind, and a hero gives its own: talking to Aguabrial was enough, for everybody has the quest.</summary>
    [Fact]
    public async Task Each_brings_a_hundred_of_one_kind_to_Aguabrial()
    {
        if (MapTests.Client is null)
            return;
        const int page = 7222, basic = 15378, souper = 20606, coarse = 20605, goal = 11607, quest = 5650, aguabrial = 5258;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection owner = Of(Player);
        QuestHandler handler = _server.Parts.Quests;
        Belongings own = owner.Belongings!;
        await handler.TalkedAsync(owner, aguabrial);
        Assert.DoesNotContain(goal, owner.Quests!.Goals);

        own.Add(souper, 99, out _);
        own.Add(coarse, 1, out _);
        Has(_hero).Add(souper, 99, out _);
        await SayAsync();
        Assert.Equal((false, false, 99, 99), State());                                  // a hundred, but not of one kind
        own.Add(souper, 2, out _);
        await SayAsync();
        Assert.Equal((true, false, 1, 99), State());                                    // the hero, with one less, has not done it

        owner.Quests.Forget(handler.Book!.Quests[quest]);
        own.Add(souper, 99, out _);
        Has(_hero).Add(souper, 1, out _);
        await SayAsync();
        Assert.Equal((true, true, 0, 0), State());
        Assert.Equal(1, own.Count(coarse));

        (bool, bool, int, int) State() => (handler.LogOf(_first).Goals.Contains(goal), handler.LogOf(_hero).Goals.Contains(goal), own.Count(souper), Has(_hero).Count(souper));

        async Task SayAsync()
        {
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(page).Int(basic).ToArray());
            await SettleAsync(client);
        }
    }
}
