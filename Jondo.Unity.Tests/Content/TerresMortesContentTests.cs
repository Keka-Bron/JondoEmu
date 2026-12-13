using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content;

/// <summary>Protect 1818's real hand-ins, paid resumptions and defeat/escape ordering.</summary>
public sealed class TerresMortesContentTests
{
    private static bool Available => File.Exists(Paths.ContentFile(QuestBindingContent.AuthoredFile))
        && File.Exists(Paths.ContentFile(NpcDialogueContent.AuthoredFile));

    private static QuestBinding Binding(int objective)
        => Assert.IsType<QuestBinding>(QuestBindingContent.Load(Paths.ContentFile(QuestBindingContent.AuthoredFile)).Of(objective));

    private static NpcDialogue Tree(int npc, long map)
        => Assert.IsType<NpcDialogue>(NpcDialogueContent.For(
            NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile)), npc, map));

    [Theory]
    [InlineData(11933, 18440, false)]
    [InlineData(11988, 18442, true)]
    [InlineData(11989, 18357, true)]
    [InlineData(11997, 18443, true)]
    public void Native_item_hand_ins_have_one_spending_owner(int objective, int item, bool spends)
    {
        if (!Available) return;
        var binding = Binding(objective);
        Assert.Equal(QuestBindingKind.Reply, binding.Kind);
        Assert.Equal((item, 1), Assert.Single(binding.Requires));
        Assert.Equal(spends, binding.SpendsRequired);
        int reply = Assert.Single(binding.Replies);
        var choice = Assert.Single(Tree(binding.NpcId, binding.MapId).Lines
            .SelectMany(line => line.Choices).Where(c => c.Reply == reply && c.Quest == 1818));
        // Eager Takes would consume before the native Show/Bring check; Completes
        // alongside the binding would introduce a second hand-in owner.
        Assert.Equal(0, choice.Takes);
        Assert.Empty(choice.TakesAll);
        Assert.Equal(0, choice.Completes);
        Assert.Empty(choice.CompletesAll);
    }

    [Fact]
    public void Mercedes_resumes_after_the_water_without_charging_another_one()
    {
        if (!Available) return;
        var tree = Tree(3653, 173935104);
        var before = tree.OpeningFor(20, q => q == 1818, _ => false, (_, _) => false,
            (_, o) => o == 11979, used: _ => false)!;
        var after = tree.OpeningFor(20, q => q == 1818, _ => false, (_, _) => false,
            (_, o) => o == 11979, used: e => e == -1818002)!;
        Assert.Equal(26203, before.Message);
        var pay = Assert.IsType<DialogueChoice>(before.Choice(31445));
        Assert.Equal(311, pay.Takes);
        Assert.Equal(1, pay.TakesCount);
        Assert.Equal(-1818002, pay.Marks);
        Assert.Equal(pay.Marks, pay.BeforeElement);
        Assert.Equal(26204, after.Message);
        Assert.DoesNotContain(after.Choices, c => c.Reply == 31445 || c.Takes != 0);
        Assert.Equal(31444, Assert.Single(after.Choices).Reply);
    }

    [Fact]
    public void Buck_draw_has_no_payout_and_the_paid_service_has_a_free_resume()
    {
        if (!Available) return;
        var tree = Tree(3589, 173938178);
        var fee = Assert.IsType<DialogueChoice>(tree.Line(26013)!.Choice(31195));
        Assert.Equal(1000, fee.BuysPrice);
        var draw = Assert.IsType<DialogueChoice>(tree.Line(26017)!.Choice(31196));
        Assert.Equal(50, draw.Chance);
        Assert.Equal(26015, draw.Next);
        Assert.Equal(26018, draw.OtherwiseNext);
        Assert.Equal(0, draw.GivesKamas);
        Assert.Equal(0, draw.Completes);
        Assert.Empty(draw.CompletesAll);
        Assert.Equal(0, draw.Marks);
        var win = Assert.IsType<DialogueChoice>(tree.Line(26015)!.Choice(31504));
        Assert.Equal(2000, win.GivesKamas);
        Assert.Equal(-1818001, win.BeforeElement);
        Assert.Equal(win.BeforeElement, win.Marks);
        var resumed = tree.OpeningFor(20, q => q == 1818, _ => false, (_, _) => false,
            (_, o) => o == 11993, used: e => e == -1818001)!;
        Assert.Equal(26258, resumed.Message);
        var service = Assert.Single(resumed.Choices);
        Assert.Equal(31503, service.Reply);
        Assert.Equal(0, service.BuysPrice);
        Assert.Equal(0, service.GivesKamas);
    }

    [Fact]
    public void Esteban_yields_the_staff_on_either_outcome_but_Gobon_does_not_accept_defeat()
    {
        if (!Available) return;
        var esteban = Binding(11996);
        Assert.True(esteban.ClosesOnWin);
        Assert.True(esteban.ClosesOnDefeat);
        Assert.True(esteban.NamesOneOf(id => id == 4724));
        Assert.False(esteban.NamesOneOf(id => id == 4721));
        Assert.Equal((18443, 1), Assert.Single(esteban.Gives));
        var gobon = Binding(12007);
        Assert.Equal(QuestBindingKind.Order, gobon.Kind); // native kill objective owns the win
        Assert.False(gobon.ClosesOnDefeat);
    }

    private sealed class Facts(params int[] done) : IQuestFacts
    {
        public int Level => 200;
        public long MapId => 173279233;
        public bool Active(int id) => id == 1818;
        public bool Finished(int id) => id is 1815 or 1817 or 1796;
        public bool ObjectiveDone(int id) => done.Contains(id);
    }

    [Theory]
    [InlineData(12003, false)]
    [InlineData(12004, true)]
    [InlineData(12005, true)]
    [InlineData(12008, false)]
    public void Secret_passage_stays_open_after_the_walk_tick_but_closes_after_escape(int latest, bool expected)
    {
        if (!Available) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("interactives/floor_passages.json")));
        var route = Assert.Single(doc.RootElement.GetProperty("passages").EnumerateArray()
            .Where(e => e.GetProperty("map").GetInt64() == 173279233 && e.GetProperty("cell").GetInt32() == 191));
        // WorldMoveHandler closes Walk before it evaluates the floor criterion.
        var facts = new Facts(Enumerable.Range(12003, latest - 12003 + 1).ToArray());
        Assert.Equal(expected, QuestCriterion.Judge(route.GetProperty("criterion").GetString()!, facts).Met);
        Assert.Equal(173934080, route.GetProperty("toMap").GetInt64());
        var walk = Binding(12005);
        Assert.Equal(QuestBindingKind.Walk, walk.Kind);
        Assert.Equal(191, Assert.Single(walk.Cells));
    }

    [Fact]
    public void Active_1818_Ray_dialogue_precedes_the_finished_1817_goodbye()
    {
        if (!Available) return;
        var tree = Tree(3596, 173278212);
        var line = tree.OpeningFor(20, q => q == 1818, q => q == 1817, (_, _) => false,
            (_, o) => o is 11933 or 11978 or 11984)!;
        Assert.Equal(26201, line.Message);
        Assert.Contains(line.Choices, c => c.Reply == 31483 && c.Quest == 1818);
    }
}
