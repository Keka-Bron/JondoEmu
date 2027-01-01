using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Companions;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>A character is changed by its player, by the end of a fight and by the clock, each on a thread of its own: nothing that one of them does is undone by another.</summary>
public sealed partial class HeroTests
{
    /// <summary>A journey takes its time, and wrote the character back as it had been when it was asked for: what a fight had given it meanwhile was gone.</summary>
    [Fact]
    public async Task A_journey_keeps_what_its_character_learns_on_the_way()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection owner = Of(Player);
        WorldEntry world = _server.Parts.World;
        long before = owner.Character!.Experience;
        Func<WakfuConnection, Task> leaving = world.Leaving;
        world.Leaving = async who =>
        {
            await leaving(who);
            await _server.Parts.Quests.EarnAsync(who, 1_000);
        };
        Place there = owner.Character.Place with { X = owner.Character.Place.X + 1 };
        await world.TravelAsync(owner, there);
        world.Leaving = leaving;
        Assert.InRange(owner.Character.Experience, before + 1_000, long.MaxValue);
        Assert.Equal((owner.Character.Experience, there.X), (_store.Find(_first)!.Experience, owner.Character.Place.X));
    }

    /// <summary>It turns about while it is paid: both are kept, in the game and in the database.</summary>
    [Fact]
    public async Task What_a_character_learns_is_added_and_never_written_over()
    {
        if (MapTests.Client is null)
            return;
        const int times = 100;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection owner = Of(Player);
        long before = owner.Character!.Experience, hero = _store.Find(_hero)!.Experience;
        await Task.WhenAll(
            Task.Run(async () =>
            {
                for (int time = 0; time < times; time++)
                    await _server.Parts.Quests.EarnAsync(owner, 10);
            }),
            Task.Run(() =>
            {
                for (int time = 0; time < times; time++)
                    owner.Change(was => was with { Direction = time % 8 }, _store.Keep);
            }),
            Task.Run(() =>
            {
                for (int time = 0; time < times; time++)
                    _store.Keep(_store.Find(_hero)! with { Direction = time % 8 });
            }),
            Task.Run(() =>
            {
                for (int time = 0; time < times; time++)
                    _store.Earn(_hero, 7);
            })).WaitAsync(TimeSpan.FromSeconds(60));
        long learnt = owner.Character.Experience - before;
        Assert.InRange(learnt, 10 * times, long.MaxValue);
        Assert.Equal(0, learnt % times);
        Assert.Equal((before + learnt, hero + 7 * times), (_store.Find(_first)!.Experience, _store.Find(_hero)!.Experience));
    }

    [Fact]
    public async Task A_companion_learns_from_two_at_once_and_no_further_than_it_may()
    {
        const int times = 100;
        IWakfuCompanions store = _store.Storage.Companions;
        long uid = store.Add(Player, 2694, 50, "").Uid;
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            for (int time = 0; time < times; time++)
                store.Earn(uid, 3, long.MaxValue);
        })).Append(Task.Run(() => store.Name(uid, "Twig")))).WaitAsync(TimeSpan.FromSeconds(60));
        Companion now = store.Of(Player).Single(each => each.Uid == uid);
        Assert.Equal((50 + 2 * 3 * times, "Twig"), (now.Experience, now.Name));
        Assert.Equal((now.Experience, now.Experience + 5), store.Earn(uid, 1_000, now.Experience + 5));
        Assert.Equal((now.Experience + 5, now.Experience + 5), store.Earn(uid, 1_000, 10));                 // it knows more already, and keeps it
        Assert.Equal((0, 0), store.Earn(uid + 1, 5, long.MaxValue));
    }

    /// <summary>The end of a fight comes late for who has left the dungeon, or has taken another character.</summary>
    [Fact]
    public async Task Who_has_left_is_not_put_back()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection owner = Of(Player);
        owner.Run = null;
        var run = new DungeonRun(Dungeon.All(folder).Values.First());
        owner.ChangeRun(_ => run);
        Assert.Null(owner.Run);
        owner.Run = run;
        owner.ChangeRun(was => was with { Turns = was.Turns + 3 });
        owner.ChangeRun(_ => null);
        Assert.Equal(3, owner.Run.Turns);

        WakfuCharacter now = owner.Character!;
        int kept = 0;
        Assert.Null(owner.Change(was => was.Id == now.Id + 1 ? was with { Direction = 1 } : null, _ => kept++));
        Assert.Equal((now, 0), (owner.Character, kept));
    }

    [Fact]
    public async Task Builds_bear_that_two_threads_change_them_at_once()
    {
        const int each = 10;
        var builds = new CharacterBuilds(_store.Find(_first)!, _store.Storage.Builds, null);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(thread => Task.Run(() =>
        {
            for (int time = 0; time < each; time++)
            {
                builds.Save(new Build(1 + thread * each + time, $"{thread}"));
                Assert.All(builds.All, Assert.NotNull);
            }
        }))).WaitAsync(TimeSpan.FromSeconds(60));
        int[] all = [.. Enumerable.Range(0, 2 * each + 1)];
        Assert.Equal(all, builds.All.Select(build => build.Index));
        Assert.Equal(all.Skip(1), new CharacterBuilds(_store.Find(_first)!, _store.Storage.Builds, null).All.Select(build => build.Index).Skip(1));
    }
}
