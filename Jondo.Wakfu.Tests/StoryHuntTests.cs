using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class StoryHuntTests
{
    private static MonsterGroup Group(long id) => new(id, new MonsterArea(1, 0, 0, 1, 1, []), []);

    [Fact]
    public async Task More_groups_do_not_extend_the_retry_budget()
    {
        List<MonsterGroup> groups = [Group(0)];
        int calls = 0;
        Task<IReadOnlyList<MonsterGroup>> Bring()
        {
            Assert.True(++calls <= 3);
            return Task.FromResult<IReadOnlyList<MonsterGroup>>([Group(calls)]);
        }

        List<long> seen = [];
        await foreach (MonsterGroup group in StoryPlayer.CandidatesAsync(groups, Bring, _ => true))
            seen.Add(group.Id);
        Assert.Equal([0L, 1, 2, 3], seen);
    }

    [Fact]
    public async Task Empty_and_unrelated_draws_do_not_hide_the_last_chance()
    {
        int calls = 0;
        Task<IReadOnlyList<MonsterGroup>> Bring() =>
            Task.FromResult<IReadOnlyList<MonsterGroup>>(++calls == 1 ? [] : [Group(calls)]);

        List<long> seen = [];
        await foreach (MonsterGroup group in StoryPlayer.CandidatesAsync([], Bring, group => group.Id == 3))
            seen.Add(group.Id);
        Assert.Equal([3L], seen);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task Winning_the_first_fight_needs_no_extra_spawn()
    {
        await foreach (MonsterGroup group in StoryPlayer.CandidatesAsync([Group(5)], () => throw new InvalidOperationException(), _ => true))
        {
            Assert.Equal(5, group.Id);
            return;
        }
        Assert.Fail("Expected the existing group.");
    }
}
