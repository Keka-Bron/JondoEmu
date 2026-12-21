using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class VulkaniaFinaleTests
{
    [Theory]
    [InlineData(1, 13246, 13248, 13250)]
    [InlineData(2, 13247, 13250, 13255)]
    [InlineData(3, 13247, 13249, 13250)]
    public void Exactly_one_distinct_triple_totals_215_on_each_sheet(int sheet, int first, int second, int third)
    {
        int[] cards = [13246, 13247, 13248, 13249, 13250, 13251, 13255];
        for (int mask = 0; mask < 1 << cards.Length; mask++)
        {
            var held = cards.Where((_, i) => (mask & (1 << i)) != 0).ToHashSet();
            Assert.Equal(held.SetEquals([first, second, third]),
                VulkaniaWager.Wins(sheet, i => held.Contains(i) ? 1 : 0));
        }
        Assert.False(VulkaniaWager.Wins(sheet, i => i == first ? 2 : i == second || i == third ? 1 : 0));
    }

    [Fact]
    public void A_sheet_expires_at_seven_on_Tuesday_even_if_the_draw_later_repeats()
    {
        var tuesday = new DateTime(2026, 7, 14, 7, 0, 0);
        var monday = tuesday.AddDays(-1);
        var run = new QuestRun(758, 1554)
        {
            AttemptStartedAt = new DateTimeOffset(monday).ToUnixTimeSeconds(),
            Seed = VulkaniaWager.Sheet(monday)
        };
        Assert.True(VulkaniaWager.Current(run, tuesday.AddSeconds(-1)));
        Assert.False(VulkaniaWager.Current(run, tuesday));
        Assert.False(VulkaniaWager.Current(run, monday.AddDays(21)));
        Assert.Equal(3, Enumerable.Range(0, 3).Select(i => VulkaniaWager.Sheet(monday.AddDays(i * 7))).Distinct().Count());
    }

    [Theory]
    [InlineData(1453, 5665, 5675, 5677, 5679, 5684)]
    [InlineData(1451, 5666, 5676, 5678, 5680, 5685)]
    public void The_employer_selects_five_hand_ins_and_keeps_all_fifteen_shared_objectives(int npc, params int[] expected)
    {
        var run = new QuestRun(936, 1552) { Seed = npc };
        var handIns = new[] {5665,5666,5675,5676,5677,5678,5679,5680,5684,5685};
        Assert.Equal(expected, handIns.Where(run.IncludesObjective));
        Assert.Equal(20, Enumerable.Range(5663, 25).Count(run.IncludesObjective));
    }

    [Theory]
    [InlineData(1451, 5666)]
    [InlineData(1453, 5665)]
    public void The_harbour_victory_waits_for_only_the_selected_employer(int employer, int required)
    {
        var run = new QuestRun(936, 1552) { Seed = employer };
        var step = new QuestStep
        {
            QuestId = 936, Id = 1552,
            Objectives = [new() { Id = 5665 }, new() { Id = 5666 }, new() { Id = 5667 },
                new() { Id = 5668, TypeId = QuestCatalogue.BeatInOneFight }]
        };
        var fight = step.Objectives[^1];
        Assert.True(QuestWatcher.BehindOtherWork(step, fight, run));
        run.Done.Add(required);
        Assert.True(QuestWatcher.BehindOtherWork(step, fight, run));
        run.Done.Add(5667);
        Assert.False(QuestWatcher.BehindOtherWork(step, fight, run));
    }

    [Theory]
    [InlineData(74975751, 3145)]
    [InlineData(74975749, 3150)]
    [InlineData(74975747, 3155)]
    [InlineData(74975745, 3160)]
    public void Each_door_requires_two_complete_five_species_rooms_before_Malikila(long first, int monster)
    {
        MapManager.Initialize();
        DungeonManager.Initialize();
        DungeonExitRooms.Load();
        long second = first + 1024;
        var dungeon = DungeonManager.OfRoom(first);
        Assert.NotNull(dungeon);
        Assert.Equal(new long[] { first, second }, dungeon.Rooms);
        foreach (long room in dungeon.Rooms)
            Assert.Equal(Enumerable.Range(monster, 5), dungeon.AloneRooms[room]);
        Assert.Equal(second, DungeonHandler.AfterAWinIn(8_900_920_500, first).Map);
        Assert.Equal(74977795L, DungeonHandler.AfterAWinIn(8_900_920_500, second).Map);
    }
}
