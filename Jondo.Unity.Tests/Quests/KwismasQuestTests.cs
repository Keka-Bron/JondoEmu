using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class KwismasQuestTests
{
    private static readonly Lazy<QuestBindingBook> Book = new(() =>
        QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json")));

    private static readonly Lazy<ContentStore<NpcDialogueKey, NpcDialogue>> Dialogues = new(() =>
        NpcDialogueContent.Load(Paths.ContentFile("npcs/dialogues.json")));

    private static NpcDialogue Workshop(int npc) =>
        NpcDialogueContent.For(Dialogues.Value, npc, 85986816)!;

    [Fact]
    public void Presents_count_towards_a_delivery_without_closing_it_on_the_first_click()
    {
        var row = Book.Value.Of(5316)!;
        Assert.Equal(848, row.QuestId);
        Assert.True(row.OnlyGives && row.GivesEach && row.DepleteOnGather);
        Assert.Equal((12872, 30), Assert.Single(row.Gives));
        Assert.True(row.Elements.Count >= 30);
        Assert.Equal(row.Elements.Count, row.Elements.Select(e => e.ElementId).Distinct().Count());
        var star = Assert.Single(Workshop(1522).Line(10450)!.Choices);
        Assert.Equal((875, 5317, 12895, 7), (star.Quest, star.Completes, star.Takes, star.TakesCount));
    }

    [Fact]
    public void The_stars_start_with_Leo_and_never_by_landing()
    {
        Assert.Null(Book.Value.Of(-878));
        var leo = NpcDialogueContent.For(Dialogues.Value, 1545, 66062340)!;
        Assert.Contains(leo.Line(10711)!.Choices, c => c.Reply == 11827 && c.BeforeQuest == 878);
        var starts = leo.Lines.SelectMany(l => l.Choices.Select(c => (l.Message, Choice: c)))
            .Where(x => x.Choice.StartsQuest == 878).ToList();
        Assert.Equal((10713, 11823L), Assert.Single(starts.Select(x => (x.Message, (long)x.Choice.Reply))));
    }

    [Fact]
    public void The_chestnuts_start_only_with_the_promise_to_fetch_them()
    {
        var starts = Workshop(1522).Lines.SelectMany(l => l.Choices)
            .Where(c => c.StartsQuest == 848 || c.AlsoStartsQuests.Contains(848)).ToList();
        Assert.NotEmpty(starts);
        Assert.All(starts, c => Assert.Equal(11452L, (long)c.Reply));
        // Asking about the star starts the star's own quest, not the chestnuts'.
        Assert.All(Workshop(1522).Lines.SelectMany(l => l.Choices).Where(c => c.Reply == 11455 && c.StartsQuest != 0),
            c => Assert.Equal(875, c.StartsQuest));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, false)]
    [InlineData(60, true)]
    [InlineData(421, false)]
    public void Giving_the_race_up_is_not_the_answer_to_its_starting_signal(int seconds, bool offered)
    {
        var rules = NpcDialogueContent.For(Dialogues.Value, 1527, 66062850)!.Line(10691)!;
        var giveUp = Assert.Single(rules.Choices, c => c.Reply == 14857);
        Assert.Equal(offered, Criterion.Met(giveUp.Criterion, c =>
            (c.Operator == '<' ? seconds < c.Value : seconds > c.Value) ? Answer.True : Answer.False));
    }

    [Theory]
    [InlineData(12, 23, 22, false)]
    [InlineData(12, 23, 23, true)]
    [InlineData(12, 24, 22, true)]
    [InlineData(12, 24, 23, false)]
    [InlineData(1, 24, 12, false)]
    public void Milivar_bonus_uses_the_Paris_calendar_for_both_delivery_branches(
        int month, int day, int hour, bool bonus)
    {
        var clock = Almanax.Clock;
        try
        {
            Almanax.Clock = () => new DateTime(2026, month, day, hour, 15, 0, DateTimeKind.Utc);
            var session = GameSession.SinSocket();
            using var scope = SessionContext.Push(session);
            var facts = new PlayerCriteria.Facts(session.State, null, null, 0, _ => 0);
            foreach (long reply in new long[] { 11450, 11835 })
            {
                var delivery = Assert.Single(Workshop(1522).Line(10442)!.Choices, c =>
                {
                    if (c.Reply != reply) return false;
                    // Resolve the quest and point count for each branch, keeping the real date reader.
                    return Criterion.Met(c.Criterion, condition => condition.ToString() switch
                    {
                        "Qa=875" or "PO<12895,7" => reply == 11450 ? Answer.True : Answer.False,
                        "Qa!875" => reply == 11450 ? Answer.False : Answer.True,
                        "PO>12895,6" => Answer.False,
                        _ => PlayerCriteria.Resolve(condition, facts)
                    });
                });
                Assert.Equal(5316, delivery.Completes);
                Assert.Equal(bonus, delivery.Gives == 29637 || delivery.AlsoGives.Contains(29637));
                Assert.Equal(reply == 11450, delivery.Gives == 12895);
            }
        }
        finally { Almanax.Clock = clock; }
    }

    [Fact]
    public void The_bag_is_not_the_toy_and_Nicolas_requires_the_plan_too()
    {
        var bag = Book.Value.Of(5363)!;
        Assert.Equal(new[] { 5362 }, bag.AfterObjectives);
        Assert.Equal((66061824L, 465010), Assert.Single(bag.Elements));
        Assert.Equal((12937, 1), Assert.Single(bag.Gives));
        var handIn = Assert.Single(Workshop(1415).Line(8698)!.Choices, c => c.Completes == 5365);
        Assert.Equal(new[] { 12873, 12939 }, handIn.TakesAll);
    }

    [Fact]
    public void Three_distinct_cranks_share_the_spanner_and_allow_any_order()
    {
        var machines = Enumerable.Range(5400, 3).Select(id => Book.Value.Of(id)!).ToArray();
        Assert.All(machines, m =>
        {
            Assert.True(m.AnyOrder);
            Assert.Equal(new[] { 5399 }, m.AfterObjectives);
            Assert.Equal((12938, 1), Assert.Single(m.Requires));
            Assert.False(m.SpendsRequired);
        });
        Assert.Equal(3, machines.Select(m => Assert.Single(m.Elements)).Distinct().Count());
        var pick = Assert.Single(Workshop(1531).Line(10496)!.Choices, c => c.Completes == 5404);
        Assert.Equal(new[] { 5400, 5401, 5402 }, pick.AfterObjectives);
        Assert.Equal((12938, 12935), (pick.Takes, pick.Gives));
    }

    [Fact]
    public void The_journal_requires_five_individual_readings_before_the_paid_tip()
    {
        for (int i = 0; i < 5; i++)
        {
            var page = Book.Value.Of(5423 + i)!;
            Assert.Equal(QuestBindingKind.Read, page.Kind);
            Assert.Equal(12950 + i, page.ItemId);
            Assert.True(page.AnyOrder);
        }
        var docker = NpcDialogueContent.For(Dialogues.Value, 1540, 66062340)!;
        var tip = Assert.Single(docker.Line(10634)!.Choices, c => c.Completes == 5428);
        Assert.Equal(500L, tip.BuysPrice);
        Assert.Equal(Enumerable.Range(5423, 5), tip.AfterObjectives);
    }

    [Fact]
    public void Pandala_requires_four_separate_barrels_and_one_vial()
    {
        var barrels = Enumerable.Range(5443, 4).Select(id => Book.Value.Of(id)!).ToArray();
        Assert.Equal(4, barrels.Select(b => Assert.Single(b.Elements).MapId).Distinct().Count());
        Assert.All(barrels, b =>
        {
            Assert.True(b.AnyOrder);
            Assert.Equal((12958, 1), Assert.Single(b.Requires));
            Assert.False(b.SpendsRequired);
        });
        Assert.Equal(Enumerable.Range(5443, 4), Book.Value.Of(5447)!.AfterObjectives);
    }

    [Theory]
    [InlineData(465286, 85983746, "Qf=867|(Qa=867&Qo>5432&PO=12955)")]
    [InlineData(465287, 85985794, "Qf=870|(Qa=870&Qo>5447&PO=12973)")]
    [InlineData(465306, 85983744, "Qf=858")]
    [InlineData(465292, 85985792, "Qf=861|(Qa=861&Qo>5404&PO=12935)")]
    [InlineData(465288, 85984770, "Qf=864|(Qa=864&Qo>5416&PO=12948)")]
    public void Existing_doors_require_their_own_access_quest(int element, int map, string criterion)
    {
        using var content = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("interactives/teleports.json")));
        var door = Assert.Single(content.RootElement.GetProperty("passages").EnumerateArray(),
            row => row.TryGetProperty("element", out var id) && id.GetInt32() == element);
        Assert.Equal(map, door.GetProperty("toMap").GetInt32());
        Assert.Equal(criterion, door.GetProperty("criterion").GetString());
    }
}
