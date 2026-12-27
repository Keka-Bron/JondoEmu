using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public class AerafalAuspicesTests
{
    [Fact]
    public void The_one_off_season_needs_an_explicit_deadline_and_ends_on_the_instant()
    {
        var before = EventSettings.Current;
        var end = DateTimeOffset.UtcNow.AddDays(1);
        try
        {
            EventSettings.UseForTests(new EventSettings());
            Assert.False(AerafalAuspices.Active(end.AddHours(-1)));
            Assert.False(SeasonalEvents.IsOn(705, DateTime.Now));
            Assert.True(SeasonalEvents.IsKnown(705));
            EventSettings.UseForTests(new EventSettings { AerafalUntil = end });
            Assert.Equal(end, EventSettings.Current.Copy().AerafalUntil);
            Assert.True(SeasonalEvents.IsOn(705, DateTime.Now));
            Assert.True(AerafalAuspices.Active(end.AddMilliseconds(-1)));
            Assert.False(AerafalAuspices.Active(end));
            Assert.False(AerafalAuspices.Active(end.AddDays(365)));
        }
        finally { EventSettings.UseForTests(before); }
    }

    [Fact]
    public void Each_readers_pages_advance_in_story_order_and_survive_the_last_handshake()
    {
        HashSet<int> marks = [];
        Assert.Equal(719, AerafalAuspices.Page(marks));
        foreach (int doc in new[] { 720,721,722,723,724,725,726,727,728,729,730,731,733,734,735,736,737,732 })
        {
            marks.Add(AerafalAuspices.Note(doc));
            Assert.Equal(doc, AerafalAuspices.Page(marks));
        }
        marks.Add(99017896);
        Assert.Equal(732, AerafalAuspices.Page(marks));
        marks.Add(AerafalAuspices.LastAudience);
        Assert.Equal(738, AerafalAuspices.Page(marks));
        Assert.Equal(719, AerafalAuspices.Page(new HashSet<int>()));
    }

    [Theory]
    [InlineData(217055240, 0, 719, 720, 1889)]
    [InlineData(95683075, 0, 720, 721, 2247)]
    [InlineData(68420098, 540627, 722, 723, 0)]
    [InlineData(88085773, 0, 723, 724, 379)]
    [InlineData(156500737, 540632, 724, 725, 0)]
    [InlineData(211291138, 0, 726, 727, 0)]
    [InlineData(167379461, 540623, 727, 728, 0)]
    [InlineData(173409283, 540624, 728, 729, 0)]
    [InlineData(73533443, 540625, 729, 730, 0)]
    [InlineData(54160681, 540626, 730, 731, 0)]
    [InlineData(183763976, 0, 734, 735, 0)]
    [InlineData(88083217, 0, 736, 737, 0)]
    [InlineData(88083206, 0, 737, 732, 0)]
    public void Only_the_right_step_and_inventory_advance_the_notebook(long map, int element, int from, int to, int item)
    {
        HashSet<int> bag = new();
        Assert.Equal(0, AerafalAuspices.Next(map, element, from, bag.Contains, false));
        bag.Add(AerafalAuspices.Notebook);
        if (item != 0)
        {
            Assert.Equal(0, AerafalAuspices.Next(map, element, from, bag.Contains, false));
            bag.Add(item);
        }
        Assert.Equal(0, AerafalAuspices.Next(map, element + 1, from, bag.Contains, false));
        Assert.Equal(0, AerafalAuspices.Next(map, element, to, bag.Contains, false));
        Assert.Equal(to, AerafalAuspices.Next(map, element, from, bag.Contains, false));
        Assert.Equal(from == 719 ? 0 : to, AerafalAuspices.Next(map, element, from, bag.Contains, true));
    }

    [Theory]
    [InlineData(156500737, 724, 725, 99017884)]
    [InlineData(167379461, 727, 728, 99018018)]
    [InlineData(173409283, 728, 729, 99018018)]
    [InlineData(73533443, 729, 730, 99018018)]
    [InlineData(54160681, 730, 731, 99018018)]
    public void The_visible_boots_and_birds_follow_the_current_page(long map, int page, int next, int solved)
    {
        if (!File.Exists(Paths.QuestsJson)) return;
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_400_121;
        state.MapId = map;
        var before = EventSettings.Current;
        try
        {
            EventSettings.UseForTests(new EventSettings { AerafalUntil = DateTimeOffset.UtcNow.AddMinutes(2) });
            Assert.Empty(MapStagings.OnArrival(map));
            state.ElementsUsed.Add(AerafalAuspices.Note(page));
            Assert.Empty(MapStagings.OnArrival(map));
            Equipment.Add(session, 9_400_401, AerafalAuspices.Notebook, 1, Equipment.Bag, null);
            Assert.Equal(1, Assert.Single(MapStagings.OnArrival(map)));
            state.ElementsUsed.Add(AerafalAuspices.Note(next));
            Assert.Empty(MapStagings.OnArrival(map));
            state.ElementsUsed.Remove(AerafalAuspices.Note(next));
            state.ElementsUsed.Add(solved);
            Assert.Empty(MapStagings.OnArrival(map));
            state.ElementsUsed.Remove(solved);
            EventSettings.UseForTests(new EventSettings());
            Assert.Empty(MapStagings.OnArrival(map));
        }
        finally { EventSettings.UseForTests(before); }
    }

    [Fact]
    public void The_clearing_always_has_an_exit_even_after_the_season()
    {
        var path = Paths.ContentFile(Jondo.Unity.World.Content.FloorPassages.AuthoredFile);
        if (!File.Exists(path)) return;
        var routes = Jondo.Unity.World.Content.FloorPassages.Load(path)
            .Where(x => x.SourceMapId == 224923910).ToArray();
        Assert.Equal(Enumerable.Range(535, 7).Concat(Enumerable.Range(549, 6)),
            routes.Select(r => r.SourceCell).OrderBy(c => c));
        Assert.All(routes, route =>
        {
            Assert.Equal(224790532, route.DestinationMapId);
            Assert.Equal(226, route.DestinationCell);
            Assert.True(string.IsNullOrEmpty(route.Criterion));
        });
    }

    [Fact]
    public void The_guild_clue_depends_on_class_and_has_no_unknown_default()
    {
        Assert.Equal(' ', AerafalAuspices.Letter(0));
        Assert.Equal(' ', AerafalAuspices.Letter(20));
        Assert.Equal('4', AerafalAuspices.Letter(9));
        Assert.Equal('G', AerafalAuspices.Letter(19));
        Assert.DoesNotContain(' ', Enumerable.Range(1, 19).Select(AerafalAuspices.Letter));
    }

    [Fact]
    public void The_four_achievements_need_all_their_conversations_and_the_oracle_cannot_be_skipped()
    {
        if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.AchievementsJson)) return;
        QuestEngine.Load();
        var catalogue = new AchievementCatalogue();
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_400_120;
        state.CharacterLevel = 200;
        state.MapId = 240125952;
        var facts = new Achievements.CharacterFacts();
        state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, facts.Scalar);
        var log = state.Achievements = new AchievementLog(catalogue, facts) { Owner = state.CharacterId };
        var before = EventSettings.Current;
        try
        {
            EventSettings.UseForTests(new EventSettings { AerafalUntil = DateTimeOffset.UtcNow.AddHours(1) });
            var dragon = NpcDialogues.For(7893, state.MapId)!;
            var farewell = dragon.Line(60050)!.Choice(82397)!;
            Assert.False(NpcHandler.SeLeOfrece(farewell));
            foreach (var (id, marks) in new Dictionary<int, int[]> {
                [8925] = [99017935], [8913] = [99017884,99018018], [8914] = [99017890,99018019],
                [8915] = [99017896,99018168] })
            {
                foreach (int mark in marks)
                {
                    Assert.Contains(id, catalogue.WaitingOn("Ue", mark));
                    Assert.False(log.Holds(id));
                    if (mark == AerafalAuspices.LastAudience)
                    {
                        Assert.False(NpcHandler.SeLeOfrece(farewell));
                        Assert.Equal(mark, farewell.Marks);
                    }
                    state.ElementsUsed.Add(mark);
                }
                Assert.True(log.Check(id).Earned);
                Assert.False(log.Check(id).Earned);
            }
            EventSettings.UseForTests(new EventSettings());
            Assert.False(log.Check(8915).Earned);
            Assert.False(NpcHandler.SeLeOfrece(farewell));
            Assert.True(NpcHandler.SeLeOfrece(dragon.Line(60046)!.Choice(82393)!));
        }
        finally { EventSettings.UseForTests(before); }
    }
}
