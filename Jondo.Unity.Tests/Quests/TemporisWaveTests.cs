using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisWaveTests
{
    private sealed class Facts : IQuestFacts
    {
        public int Level { get; set; } = 200;
        public long MapId => 0;
        public bool Active(int id) => false;
        public bool Finished(int id) => false;
        public bool ObjectiveDone(int id) => false;
        public int Wave;
        public HashSet<long> Wins = [];
        public long? Count(string op, long key, string flag) => op switch
        {
            "Sc" => Wave >= key - 4010 ? 1 : 0,
            "Tw" => Wins.Contains(key) ? 1 : 0,
            _ => null
        };
    }

    [Fact]
    public void All_three_waves_require_fresh_victories_and_pay_the_catalogue_reward_once()
    {
        var classic = new AchievementCatalogue();
        var book = new AchievementCatalogue(resolveCriterion: TemporisWaves.Resolve);
        var facts = new Facts();
        var log = new AchievementLog(book, facts);
        var routes = TemporisWaves.Routes;
        var ids = routes.SelectMany(r => r.Achievements).Distinct().ToList();
        Assert.Equal(348, ids.Count);
        Assert.Equal(366, routes.SelectMany(r => r.Objectives).Distinct().Count());
        foreach (var route in routes)
        foreach (int obj in route.Objectives)
        {
            Assert.Equal("BI=1", classic.ObjectiveOf(obj)!.Criterion);
            Assert.Equal($"Tw={obj}", book.ObjectiveOf(obj)!.Criterion);
        }
        for (int wave = 1; wave <= 3; wave++)
        {
            facts.Wave = wave;
            Assert.Empty(log.CheckAll(ids));
            foreach (var route in routes)
            {
                var defeated = route.Bosses.ToDictionary(id => id, _ => 1);
                var win = Assert.Single(TemporisWaves.Credits(wave, route.Bosses, defeated, log.Has));
                Assert.Equal(route.Objectives[wave - 1], win.Objective);
                Assert.True(facts.Wins.Add(win.Objective));
                log.CheckAll([win.Achievement]);
            }
            Assert.Equal(116 * wave, ids.Count(log.Has));
            foreach (var route in routes)
                Assert.Empty(TemporisWaves.Credits(wave, route.Bosses, route.Bosses.ToDictionary(id => id, _ => 1), log.Has));
        }
        foreach (int id in ids)
        {
            var reward = Assert.Single(log.Payout(id, facts.Level).Items);
            Assert.Equal(20763, reward.Item);
            Assert.True(reward.Count > 0);
            Assert.True(log.MarkClaimed(id));
            Assert.False(log.MarkClaimed(id));
        }
    }

    [Fact]
    public void Locked_wins_do_not_bank_and_joining_late_still_requires_three_fights()
    {
        var first = new Dictionary<int, int> { [147] = 1 };
        Assert.Empty(TemporisWaves.Credits(0, [147], first, _ => false));
        Assert.Empty(TemporisWaves.Credits(3, [854], first, _ => false));
        Assert.Empty(TemporisWaves.Credits(3, [6212, 6204], new Dictionary<int,int> { [6204] = 1 }, _ => false));
        Assert.Equal(2312, Assert.Single(TemporisWaves.Credits(3, [147], first, _ => false)).Achievement);
        Assert.Equal(2679, Assert.Single(TemporisWaves.Credits(3, [147], first, id => id == 2312)).Achievement);
        Assert.Equal(2790, Assert.Single(TemporisWaves.Credits(3, [147], first, id => id is 2312 or 2679)).Achievement);
    }

    [Fact]
    public void Opening_survives_restart_and_weeks_are_elapsed_time()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var start = DateTimeOffset.UtcNow;
        try
        {
            Assert.Equal(start, TemporisWaves.Opening(file, start));
            Assert.Equal(start, TemporisWaves.Opening(file, start.AddDays(4)));
            for (int i = 0; i < 3; i++)
            {
                var edge = start.AddDays(7 * i);
                Assert.Equal(i, TemporisWaves.Wave(start, edge.AddTicks(-1)));
                Assert.Equal(i + 1, TemporisWaves.Wave(start, edge));
            }
        }
        finally { File.Delete(file); }
    }
}
