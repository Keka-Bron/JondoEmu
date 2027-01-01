using System.Text.Json;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

/// <summary>A journal is written by the thread of its player and by that of whoever ends a fight.</summary>
public sealed partial class HeroTests
{
    /// <summary>Two goals, the last of a quest, ended at the same time: it ends once, and is paid once.</summary>
    [Fact]
    public async Task A_quest_whose_last_two_goals_are_ended_at_once_is_rewarded_once()
    {
        if (MapTests.Client is null)
            return;
        // By itself: a hero has these quests too, and once its own bags are full, what it is given goes to those of its player.
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        WakfuConnection owner = Of(Player);
        QuestHandler handler = _server.Parts.Quests;
        QuestBook book = handler.Book!;
        Belongings own = owner.Belongings!;
        QuestReward? ItemOf(Quest quest) => quest.Rewards.FirstOrDefault(each => each is { Kind: QuestReward.Item, Values.Count: > 1 });
        bool IsFree(QuestGoal goal) => goal.Before.Length == 0 && goal.Wanted == 0 && book.Content.Goals.GetValueOrDefault(goal.Id) is null or { Items.Count: 0, RequiresGoal: 0, AllQuests.Count: 0, Times: 1 };
        Quest[] some = [.. book.Quests.Values.Where(quest => quest.Goals.Count >= 2 && quest.Goals.All(IsFree) && ItemOf(quest) is not null).OrderBy(quest => quest.Id).Take(60)];
        Assert.True(some.Length > 20, $"only {some.Length}");
        List<string> wrong = [];
        int ended = 0;
        foreach (Quest quest in some)
        {
            (int item, int many) = (ItemOf(quest)!.Values[0], quest.Rewards.Where(each => each is { Kind: QuestReward.Item, Values.Count: > 1 } && each.Values[0] == ItemOf(quest)!.Values[0]).Sum(each => each.Values[1]));
            foreach (OwnedItem old in own.Bags.ToList().SelectMany(bag => own.In(bag.Uid)).ToList())
                own.Remove(old.Uid);
            own.Take(item, own.Count(item));
            owner.Quests!.Forget(quest);
            owner.Quests.Started[quest.Id] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            int[] goals = [.. quest.Goals.Select(goal => goal.Id)];
            await handler.DoneAsync(owner, goals[2..]);
            using var ready = new Barrier(2);
            await Task.WhenAll(goals[..2].Select(goal => Task.Run(async () =>
            {
                ready.SignalAndWait();
                await handler.DoneAsync(owner, [goal]);
            })));
            if (!owner.Quests.Finished.ContainsKey(quest.Id))
                continue;                                                                                // it has conditions of its own
            ended++;
            if (own.Count(item) != many)
                wrong.Add($"quest {quest.Id} gave {own.Count(item)} of {item}, and not {many}");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(ended > 20, $"only {ended} ended");
    }

    /// <summary>Nothing that is counted is lost, and what is kept is what there is, whoever writes it down last.</summary>
    [Fact]
    public async Task Journals_bear_that_several_threads_write_them_at_once()
    {
        const int times = 300, threads = 4;
        var log = new QuestLog();
        IWakfuQuests store = _store.Storage.Quests;
        int first = 0;
        await Task.WhenAll(Enumerable.Range(0, threads).Select(thread => Task.Run(() =>
        {
            for (int time = 0; time < times; time++)
            {
                log.Progress.Change(1, had => had + 1);
                log.Variables.Change(time % 2 == 0 ? "Steps" : "steps", had => had + 1);
                if (log.Goals.Add(time))
                    Interlocked.Increment(ref first);
                log.Started[thread * times + time] = time;
                _ = log.Started.Keys.Count(quest => !log.Finished.ContainsKey(quest));
                log.Follow(thread * times + time);
                if (time % 10 == 0)
                    store.Save(_first, log);
            }

            store.Save(_first, log);
        })));
        QuestLog kept = store.Of(_first);
        foreach (QuestLog each in new[] { log, kept })
        {
            Assert.Equal((threads * times, threads * times), (each.Progress[1], (int)each.Variables["STEPS"]));
            Assert.Equal((times, threads * times, QuestLog.MostFollowed), (each.Goals.Count, each.Started.Count, each.Followed.Count));
        }

        Assert.Equal(times, first);
    }

    /// <summary>The journals that there are already are read, and written in the same form: some things there are changed by the database itself (see Neutrality).</summary>
    [Fact]
    public void Journals_are_kept_in_the_same_form_as_ever()
    {
        const string before = """{"Started":{"5":10},"GuildAtStart":{},"Finished":{"5":20},"Goals":[7,8],"Progress":{"9":3},"Variables":{"Steps":4},"DiscipleVictories":[6189],"Followed":[1,2]}""";
        QuestLog log = JsonSerializer.Deserialize<QuestLog>(before)!;
        Assert.Equal((10, 20, 3, 4), (log.Started[5], log.Finished[5], log.Progress[9], log.Variables["steps"]));
        Assert.True(log.Goals.Contains(7) && log.Goals.Contains(8) && log.DiscipleVictories.Contains(6189));
        Assert.Equal([1, 2], log.Followed);
        Assert.Equal(before, JsonSerializer.Serialize(log));
    }
}
