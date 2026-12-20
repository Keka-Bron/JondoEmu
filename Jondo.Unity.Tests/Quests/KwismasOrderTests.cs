using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class KwismasOrderTests
{
    private static readonly Lazy<QuestCatalogue> Catalogue = new(() => new QuestCatalogue());

    [Theory]
    [InlineData(20, 50, 6, 881)]
    [InlineData(51, 80, 6, 881)]
    [InlineData(81, 110, 6, 887)]
    [InlineData(111, 140, 7, 887)]
    [InlineData(141, 170, 4, 888)]
    [InlineData(171, 200, 5, 888)]
    public void Boards_use_the_native_level_brackets_and_exclude_the_current_order(
        int min, int max, int count, int fixedOrder)
    {
        var book = Catalogue.Value;
        var orders = KwismasOrders.Pool(book, min, false).ToArray();
        Assert.Equal(count, orders.Length);
        Assert.Equal(orders, KwismasOrders.Pool(book, max, false));
        Assert.Equal(fixedOrder, Assert.Single(KwismasOrders.Pool(book, min, true)));
        Assert.Equal(fixedOrder, Assert.Single(KwismasOrders.Pool(book, max, true)));
        Assert.Equal(orders.Skip(1), KwismasOrders.Pool(book, min, false, orders[0]));
        Assert.Empty(KwismasOrders.Pool(book, 19, true));
        Assert.Empty(KwismasOrders.Pool(book, 19, false));
    }

    [Theory]
    [InlineData(47, 881, 500)]
    [InlineData(106, 887, 506)]
    [InlineData(163, 888, 521)]
    public void Exchanging_a_fixed_order_changes_the_actual_boss(int level, int original, int duplicate)
        => Assert.DoesNotContain(duplicate, KwismasOrders.Pool(Catalogue.Value, level, false, original));

    [Fact]
    public void Orange_race_draws_one_persistent_checkpoint_from_each_pool()
    {
        Assert.True(Catalogue.Value.Of(857)!.OpensAgain(DateTime.Today, DateTime.Today));
        foreach (var (npc, locations) in new[] { (1527, 3), (1528, 4), (1529, 3) })
        {
            var drawn = new HashSet<long>();
            for (int seed = 1; seed <= 120; seed++)
            {
                var run = new QuestRun(857, 1502) { Seed = seed, AttemptStartedAt = 1234567 };
                var saved = new QuestRun(857, 1502);
                QuestLog.Unpack(QuestLog.Pack(run), saved);
                var map = KwismasRace.Pick(npc, 72, seed);
                drawn.Add(map);
                Assert.Equal(map, KwismasRace.Pick(npc, 72, saved.Seed));
                Assert.Equal(run.AttemptStartedAt, saved.AttemptStartedAt);
            }
            Assert.Equal(locations, drawn.Count);
        }
    }

    [Fact]
    public void A_repeat_retains_its_previous_completion_across_reconnects()
    {
        var log = new QuestLog(Catalogue.Value, () => 105, () => 88082199);
        var step = Catalogue.Value.Of(516)!.Steps[0].Id;
        var run = log.Restore(516, step, null, false);
        run.AttemptStartedAt = 1800000000;
        run.PreviousCompletion = 1799900000;
        var copy = log.Restore(516, step, QuestLog.Pack(run), false);
        Assert.Equal(run.PreviousCompletion, copy.PreviousCompletion);
        Assert.Equal(run.AttemptStartedAt, copy.AttemptStartedAt);
        Assert.False(copy.Finished);
        Assert.Equal(0, log.Restore(516, step, "||1|1800000000", false).PreviousCompletion);
    }

    [Fact]
    public void Reconciliation_requires_forty_different_cells_and_a_rolling_day()
    {
        var gate = PlateGates.On(67633152)!;
        Assert.Equal(40, gate.Plates.Distinct().Count());
        Assert.False(PlateGates.Reproduces(gate, gate.Plates.Skip(1)));
        Assert.True(PlateGates.Reproduces(gate, gate.Plates));
        Assert.Equal(TimeSpan.FromMinutes(30), gate.OpenFor);
        Assert.Equal(new[] { 230, 259, 288, 317, 346 }, "Nowel".Select(c => KwismasPrison.NamePlate(c.ToString())));
        Assert.Equal(-1, KwismasPrison.NamePlate("Badinitial"));
        Assert.Equal(new[] { 257, 257, 286, 286, 315, 315, 344, 344, 373, 373 },
            new[] { 0, 49, 50, 99, 100, 149, 150, 199, 200, 999 }.Select(KwismasPrison.WisdomPlate));
        var last = new DateTime(2026, 12, 24, 21, 14, 35);
        Assert.False(Catalogue.Value.Of(712)!.OpensAgain(last, last.AddHours(23)));
        Assert.True(Catalogue.Value.Of(712)!.OpensAgain(last, last.AddDays(1)));
    }

    [Theory]
    [InlineData(3223, 1, 3110, 3)]
    [InlineData(3223, 9, 3111, 3)]
    [InlineData(3224, 1, 3107, 2)]
    [InlineData(3224, 9, 3107, 2)]
    public void The_two_summoned_Was_play_their_own_turns(int id, int grade, int spell, int wait)
    {
        var wa = new Fighter { Id = -3, MonsterId = id, IsMonster = true, Invocador = -1 };
        var caster = new Fighter { Id = -1, MonsterId = id - 1, IsMonster = true, Level = 190 };
        var recipe = Summons.De(id, grade);
        Assert.NotNull(recipe);
        Summons.Characteristics(wa, recipe, caster);
        FightHandler.SpellsBornWaiting(wa);
        Assert.True(wa.JuegaTurno);
        Assert.True(wa.PlaysOnItsOwn);
        Assert.Equal(wait, wa.Recarga[spell]);
        Assert.DoesNotContain(3222, Summons.AutonomousSummons);
    }

    [Fact]
    public void Eight_different_mansots_precede_one_press_of_fifty_fish()
    {
        var book = QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json"));
        var maps = new HashSet<long>();
        foreach (int id in Enumerable.Range(5348, 8))
        {
            var pick = book.Of(id)!;
            Assert.True(pick.AnyOrder);
            Assert.Equal(5347, Assert.Single(pick.AfterObjectives));
            Assert.True(maps.Add(Assert.Single(pick.Elements).MapId));
            Assert.Equal((12933, 1), Assert.Single(pick.Gives));
        }
        var press = book.Of(5357)!;
        Assert.Equal(5356, Assert.Single(press.AfterObjectives));
        Assert.True(press.SpendsRequired);
        Assert.Equal((1750, 50), Assert.Single(press.Requires));
        Assert.Equal((12934, 1), Assert.Single(press.Gives));
        Assert.Contains(book.ClosedByQuest(880), row => row.ObjectiveId == 5344);
    }

    [Fact]
    public void Groocse_has_two_separate_stashes_and_only_two_of_five_harvests_trigger_fights()
    {
        var book = QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json"));
        var spots = new HashSet<int>();
        foreach (var (id, number, item, count) in new[] { (14764, 3, 20432, 1), (14772, 5, 20434, 5) })
        {
            var stash = book.Of(id)!;
            Assert.True(stash.AllElements);
            Assert.True(stash.SpendsRequired);
            Assert.Equal((item, count), Assert.Single(stash.Requires));
            Assert.Equal(number, stash.Elements.Count);
            foreach (var (map, element) in stash.Elements)
            {
                Assert.Equal(195298316L, map);
                Assert.True(spots.Add(element));
            }
        }
        var gather = book.Of(14770)!;
        Assert.True(gather.GivesEach);
        Assert.True(gather.AllElements);
        Assert.Equal((20434, 5), Assert.Single(gather.Gives));
        Assert.Equal(5, gather.Elements.Select(p => p.MapId).Distinct().Count());
        Assert.Equal(2, gather.ElementSpawns.Count);
        Assert.All(gather.ElementSpawns, pair =>
        {
            Assert.True(pair.Value.Attacks);
            Assert.Contains(pair.Key, gather.Elements);
        });
    }

    [Fact]
    public void Every_order_is_dungeon_only_has_a_return_and_closes_the_daily()
    {
        var book = Catalogue.Value;
        var dialogues = NpcDialogueContent.Load(Paths.ContentFile("npcs/dialogues.json"));
        var returns = NpcDialogueContent.For(dialogues, 1232, 88082199)!.Line(7607)!.Choices;
        var bindings = QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json"));
        int total = 0;
        var at = new DateTime(2026, 12, 21, 6, 59, 59);
        foreach (int id in Enumerable.Range(1, 900).Where(KwismasOrders.IsOrder))
        {
            var quest = book.Of(id)!;
            var step = Assert.Single(quest.Steps);
            Assert.True(step.Objectives[0].DungeonOnly);
            Assert.True(step.Objectives[0].MonsterId > 0);
            Assert.Single(returns, c => c.Quest == id && c.Completes == step.Objectives.Last().Id);
            Assert.Contains(bindings.ClosedByQuest(id), b => b.ObjectiveId == 5456);
            Assert.False(quest.OpensAgain(at, at));
            Assert.True(quest.OpensAgain(at, at.AddSeconds(1)));
            total++;
        }
        Assert.Equal(37, total);
    }

    [Theory]
    [InlineData(false, false, 10917)]
    [InlineData(true, false, 10918)]
    [InlineData(false, true, 10918)]
    [InlineData(true, true, 10919)]
    public void Equipment_at_victory_determines_the_crate(bool cape, bool hat, int expected)
        => Assert.Equal(expected, KwismasOrders.Crate(cape, hat));
}
