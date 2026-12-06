using System;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// Sh, the server's hour, which only spawns carry: the agent of «Disfunción espaciotemporal»
    /// (2685) stands on one map of the Jour présent for six hours, then on the next.
    /// </summary>
    [Collection(Jondo.Unity.Tests.Quests.AlmanaxTests.AlmanaxClock)]
    public class HourCriterionTests
    {
        private sealed class Facts : IQuestFacts
        {
            public int Level => 200;
            public long MapId => 0;
            public bool Finished(int questId) => false;
            public bool Active(int questId) => questId == 1589;
            public bool ObjectiveDone(int objectiveId) => false;
            public bool ObjectivePending(int objectiveId) => false;
        }

        private static void At(int hour, Action check)
        {
            var clock = Almanax.Clock;
            try
            {
                Almanax.Clock = () => new DateTime(2026, 12, 2, hour, 30, 0);
                check();
            }
            finally
            {
                Almanax.Clock = clock;
            }
        }

        private static bool Shown(string criterion) => QuestCriterion.Judge(criterion, new Facts()).Met;

        private static bool Met(string criterion)
            => Criterion.Met(criterion, c => PlayerCriteria.Resolve(c, new PlayerCriteria.Facts(null, null, null, 0, _ => 0)));

        [Fact]
        public void Each_six_hours_shows_one_spawn_and_hides_the_others()
        {
            string[] spawns = { "Qa=1589&Sh<6", "Qa=1589&Sh>5&Sh<12", "Qa=1589&Sh>11&Sh<18", "Qa=1589&Sh>17" };
            for (int hour = 0; hour < 24; hour++)
            {
                int expected = hour / 6;
                At(hour, () =>
                {
                    for (int i = 0; i < spawns.Length; i++) Assert.Equal(i == expected, Shown(spawns[i]));
                    Assert.True(QuestCriterion.Judge("Sh=" + hour, new Facts()).FullyJudged);
                });
            }
        }

        [Fact]
        public void The_native_spawn_is_hidden_while_the_quest_is_under_way()
        {
            At(9, () => Assert.False(Shown("Qa!1589")));
        }

        [Fact]
        public void Both_criterion_readers_read_the_same_hour()
        {
            At(13, () =>
            {
                Assert.True(Met("Sh=13"));
                Assert.True(Met("Sh>12&Sh<14"));
                Assert.False(Met("Sh<13"));
                Assert.True(Shown("Sh=13"));
            });
        }

        [Fact]
        public void A_flower_is_swapped_for_the_one_of_its_hours()
        {
            HourItems.Use(HourItems.Parse(
                "{\"cycles\":[{\"items\":[15921,15922,15923,15924],\"from\":[0,6,12,18]}]}"));
            try
            {
                var day = new DateTime(2026, 12, 2);
                Assert.Equal(15921, HourItems.CurrentFor(15923, day.AddHours(5)));
                Assert.Equal(15922, HourItems.CurrentFor(15921, day.AddHours(6)));
                Assert.Equal(15923, HourItems.CurrentFor(15923, day.AddHours(17)));
                Assert.Equal(15924, HourItems.CurrentFor(15922, day.AddHours(23)));
                Assert.Null(HourItems.CurrentFor(15832, day));
            }
            finally
            {
                HourItems.Forget();
            }
        }

        [Fact]
        public void The_shipped_cycles_hold_the_four_flowers()
        {
            var cycles = HourItems.Parse(System.IO.File.ReadAllText(
                Jondo.Unity.Launcher.Paths.ContentFile(HourItems.File)));
            Assert.Equal(new[] { 15921, 15922, 15923, 15924 }, cycles[15921].Items);
            Assert.Equal(new[] { 0, 6, 12, 18 }, cycles[15924].From);
        }
    }
}
