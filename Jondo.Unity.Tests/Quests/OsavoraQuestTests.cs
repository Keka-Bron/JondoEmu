using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public class OsavoraQuestTests
{
    [Fact]
    public void The_chef_collects_the_full_list_before_the_five_questions()
    {
        var store = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile));
        var chef = NpcDialogueContent.For(store, 7716, 234753031)!;
        var delivery = Assert.Single(chef.Line(58480)!.Choices, c => c.Reply == 81269);
        Assert.Equal(Enumerable.Range(19491, 15), delivery.CompletesAll);
        var start = Assert.Single(chef.Line(58480)!.Choices, c => c.Reply == 81221);
        long message = start.Next;
        foreach (int first in new[] { 81222, 81215, 81212, 81209, 81225 })
        {
            var choices = chef.Line(message)!.Choices;
            Assert.Equal(Enumerable.Range(first, 3).Select(i => (long)i), choices.Select(c => c.Reply));
            Assert.All(choices, c => Assert.Equal(message - 1, c.Next));
            message--;
        }
        var tasting = chef.Line(Assert.Single(chef.Line(message)!.Choices).Next)!;
        var result = Assert.Single(tasting.Choices);
        Assert.Equal(59396, result.Next);
        Assert.Equal(59397, result.OtherwiseNext);
        for (int errors = 1; errors <= 5; errors++)
            Assert.Equal(start.Next, Assert.Single(chef.Line(59403 - errors)!.Choices).Next);
        var success = Assert.Single(chef.Line(result.Next)!.Choices);
        Assert.Equal(19506, Assert.Single(chef.Line(success.Next)!.Choices).Completes);
    }

    [Fact]
    public void Each_prey_uses_the_matching_tool_form_and_one_solo_opponent()
    {
        var store = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile));
        int[] forms = { 8104, 8125, 8128 };
        int[] prey = { 8112, 8110, 8111, 8115, 8113, 8114, 8109, 8107, 8108 };
        for (int pair = 0; pair < prey.Length; pair++)
        {
            int family = pair / 3, tool = pair % 3;
            var encounter = Fight(7705, 80196 + pair);
            Assert.True(encounter.Solo);
            Assert.Equal(forms[tool] + family, encounter.Incarnates);
            Assert.Equal(prey[pair], Assert.Single(encounter.Monsters).Monster);
            var priestess = NpcDialogueContent.For(store, 7704, encounter.MapId)!;
            var handIn = Assert.Single(priestess.Line(58158)!.Choices,
                choice => choice.Reply == (pair == 0 ? 79545 : 80367 + pair));
            Assert.Equal(new[] { 19379 + family, 19416 + tool }, handIn.CompletesAll);
            // A defeat removes the follower. Both paths still return the two hunt tokens.
            var youth = NpcDialogueContent.For(store, 7705, encounter.MapId)!;
            var endings = youth.Line(58626)!.Choices.Where(c => c.TakesAll.Contains(31592 + family)
                && c.TakesAll.Contains(31595 + tool)).ToList();
            Assert.Equal(2, endings.Count);
            Assert.Single(endings, c => c.TakesAll.Contains(31587));
            Assert.Single(endings, c => c.TakesAll.Count == 2);
        }
    }

    [Fact]
    public void Arctalante_interrupts_the_apple_conversation_and_starts_the_hunt()
    {
        const long clearing = 236453888;
        var store = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile));
        var sleeper = NpcDialogueContent.For(store, 7700, clearing)!;
        var guard = NpcDialogueContent.For(store, 7699, clearing)!;
        var apple = Assert.Single(sleeper.Lines.SelectMany(l => l.Choices), r => r.Reply == 79978);
        Assert.Equal(7699, apple.ThenNpc);
        Assert.Equal(58484, apple.ThenLine);
        Assert.Contains(guard.Lines, l => l.Message == apple.ThenLine);
        foreach (var reply in new[] { 79986, 79991 })
        {
            Assert.Contains(guard.Lines.SelectMany(l => l.Choices), c => c.Reply == reply);
            var fight = Fight(7699, reply);
            Assert.Equal(clearing, fight.MapId);
            Assert.Equal(new[] { 8152, 8152, 8152 }, fight.Monsters.Select(m => m.Monster));
        }
    }

    [Fact]
    public void The_goblin_has_one_source_for_the_core_and_the_bowl_clears_legacy_duplicates()
    {
        var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
        Assert.Equal(8147, Assert.Single(Fight(7737, 79690).Monsters).Monster);
        // Client loot row 1396 supplies this item.
        Assert.DoesNotContain(QuestFightDrops.All, d => d.Item == 31648 && d.From(8147));
        var bowl = book.Of(19391)!;
        Assert.Equal(19370, Assert.Single(bowl.AfterObjectives));
        Assert.Equal(31648, Assert.Single(bowl.Takes));
    }

    private static NpcFights.Fight Fight(int npc, int reply)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Paths.ContentDir, "fights", "npc_fights.json")));
        var row = doc.RootElement.GetProperty("fights").EnumerateArray().Single(r =>
            r.TryGetProperty("npc", out var n) && n.GetInt32() == npc &&
            r.TryGetProperty("reply", out var a) && a.GetInt32() == reply);
        return NpcFights.Parse(row);
    }

    [Fact]
    public void The_upper_lift_reaches_the_checkpoint_and_returns_to_the_lower_lift()
    {
        var book = TeleportContent.Load(Path.Combine(Paths.ContentDir, "interactives", "teleports.json"));
        Assert.True(book.TryGet(new PassageKey(235668233, 539016), out var up));
        Assert.True(book.TryGet(new PassageKey(235668239, 539018), out var down));
        Assert.Equal(down.Value.SourceMapId, up.Value.DestinationMapId);
        Assert.Equal(up.Value.SourceMapId, down.Value.DestinationMapId);
    }

    [Fact]
    public void Identifying_the_sect_precedes_stopping_it()
    {
        var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
        Assert.Equal(19318, Assert.Single(book.Of(19313)!.AfterObjectives));
        Assert.Equal(19324, Assert.Single(book.Of(19325)!.AfterObjectives));
    }

    [Fact]
    public void The_commander_leads_forty_attackers_in_five_waves()
    {
        var attack = Fight(7770, 80567);
        Assert.Equal(234751491L, attack.MapId);
        Assert.Equal("Qa=2534&Qo<19446", attack.Criterion);
        Assert.False(attack.Solo);
        Assert.Equal(new[] { 8188, 8188, 8189, 8190, 8190, 8191, 8191, 8192 },
            attack.Monsters.Select(m => m.Monster).OrderBy(i => i).ToArray());
        Assert.Equal(4, attack.Waves.Count);
        Assert.All(attack.Waves, wave =>
        {
            Assert.Equal(4, wave.Turns);
            Assert.Equal(new[] { 8188, 8188, 8189, 8189, 8190, 8190, 8191, 8191 },
                wave.Monsters.Select(m => m.Monster).OrderBy(i => i).ToArray());
        });

        var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
        var victory = book.Of(19446)!;
        Assert.Equal(attack.MapId, victory.MapId);
        Assert.True(victory.ClosesOnWin);
        Assert.False(victory.NamesOneOf(id => id != 8192));
        Assert.False(victory.NamesOneOf(id => id == 8192));
        Assert.True(victory.NamesOneOf(id => attack.Monsters.Any(m => m.Monster == id)));
    }

    [Fact]
    public void One_button_selects_only_the_transition_for_the_current_size()
    {
        var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
        var rows = book.At(234623750, 539092).Where(r => r.ObjectiveId == 19426).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.Empty(rows.Where(r => r.AppliesToClick(_ => false)));
        for (int size = 31813; size < 31817; size++)
        {
            var change = Assert.Single(rows, r => r.AppliesToClick(c => c == "PO=" + size));
            Assert.Equal((size, 1), Assert.Single(change.Requires));
            Assert.Equal((size + 1, 1), Assert.Single(change.Gives));
            Assert.True(change.SpendsRequired);
            Assert.True(change.OnlyGives);
        }
        Assert.True(book.Of(19297)!.AppliesToClick(_ => false));
    }

    [Fact]
    public void The_nectar_investigation_uses_four_independent_sets_of_positions()
    {
        var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
        var locations = new[] { (7828, 81326, 8201), (7826, 81292, 8202), (7823, 81320, 8200), (7821, 81308, 8209) };
        for (int i = 0; i < locations.Length; i++)
        {
            var (npc, reply, monster) = locations[i];
            var fight = Fight(npc, reply);
            var objective = book.Of(19482 + i)!;
            Assert.Equal(2527, objective.QuestId);
            Assert.True(objective.AnyOrder);
            Assert.Equal(19481, Assert.Single(objective.AfterObjectives));
            Assert.Equal(Enumerable.Range(32017 - 4 * i, 4), objective.Takes);
            Assert.Equal(objective.MapId, fight.MapId);
            Assert.Equal(monster, Assert.Single(fight.Monsters).Monster);
            Assert.Equal(32022 + i, Assert.Single(fight.WinItems));
            Assert.True(objective.NamesOneOf(id => id == monster));
        }
    }

    [Fact]
    public void The_portal_waves_are_separate_from_the_three_later_groups()
    {
        var portal = Fight(7772, 80424);
        Assert.Equal(234751496L, portal.MapId);
        Assert.Equal(new[] { 8179, 8178, 8178, 8178 }, portal.Monsters.Select(m => m.Monster).ToArray());
        Assert.Equal(new[] { 2, 3 }, portal.Waves.Select(w => w.Turns).ToArray());
        Assert.Equal(new[] { 3, 2 }, portal.Waves.Select(w => w.Monsters.Count).ToArray());
        var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
        Assert.Equal(portal.MapId, book.Of(19421)!.MapId);
        var hunt = book.Of(19424)!;
        Assert.Equal(3, hunt.Times);
        Assert.False(hunt.CountPerMonster);
        Assert.Contains(19423, hunt.AfterObjectives);
        Assert.True(hunt.AnyOrder);
        Assert.True(book.Of(19425)!.AnyOrder);
        Assert.Contains(19425, book.Of(19426)!.AfterObjectives);
    }
}
