using System;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// SH, Ankama's server-clock hour criterion (0-23 on Europe/Paris time), as used in shipped
    /// quest start conditions (quest 679: night 20h-8h «SH>19|SH<8», day 8h-20h «SH>7&amp;SH<20»)
    /// and world-graph passages («SH=1|SH=13»).
    /// </summary>
    [Collection(Jondo.Unity.Tests.Quests.AlmanaxTests.AlmanaxClock)]
    public class ServerHourCriterionTests
    {
        private sealed class Facts : IQuestFacts
        {
            public int Level => 200;
            public long MapId { get; init; }
            public bool Finished(int questId) => false;
            public bool Active(int questId) => false;
            public bool ObjectiveDone(int objectiveId) => false;
            public bool ObjectivePending(int objectiveId) => false;
        }

        private static void At(DateTime moment, Action check)
        {
            var clock = Almanax.Clock;
            try
            {
                Almanax.Clock = () => moment;
                check();
            }
            finally
            {
                Almanax.Clock = clock;
            }
        }

        private static Answer EvalPlayer(string criterion)
            => Criterion.Evaluate(criterion, c => PlayerCriteria.Resolve(c, new PlayerCriteria.Facts(null, null, null, 0, _ => 0)));

        [Fact]
        public void QuestCriterion_understands_SH_and_enforces_quest_679_night_and_day_windows()
        {
            Assert.True(QuestCriterion.Understands("SH"));

            const string criterion = "PL>159&((Pm=54171466&(SH>19|SH<8))|(Pm=54171978&SH>7&SH<20))";
            var nightMap = new Facts { MapId = 54171466 };
            var dayMap = new Facts { MapId = 54171978 };

            for (int hour = 0; hour < 24; hour++)
            {
                bool isNight = hour >= 20 || hour < 8;
                At(new DateTime(2026, 12, 2, hour, 30, 0), () =>
                {
                    var nightVerdict = QuestCriterion.Judge(criterion, nightMap);
                    var dayVerdict = QuestCriterion.Judge(criterion, dayMap);

                    Assert.True(nightVerdict.FullyJudged);
                    Assert.True(dayVerdict.FullyJudged);
                    Assert.Equal(isNight, nightVerdict.Met);
                    Assert.Equal(!isNight, dayVerdict.Met);
                });
            }
        }

        [Fact]
        public void PlayerCriteria_enforces_SH_night_day_and_exact_hours_without_session()
        {
            for (int hour = 0; hour < 24; hour++)
            {
                bool isNight = hour >= 20 || hour < 8;
                At(new DateTime(2026, 12, 2, hour, 0, 0), () =>
                {
                    Assert.Equal(isNight ? Answer.True : Answer.False, EvalPlayer("SH>19|SH<8"));
                    Assert.Equal(!isNight ? Answer.True : Answer.False, EvalPlayer("SH>7&SH<20"));
                    Assert.Equal((hour == 1 || hour == 13) ? Answer.True : Answer.False, EvalPlayer("SH=1|SH=13"));
                    Assert.Equal(hour != 13 ? Answer.True : Answer.False, EvalPlayer("SH!13"));
                });
            }

            At(new DateTime(2026, 12, 2, 20, 0, 0), () =>
            {
                Assert.Equal(Answer.Unknown, EvalPlayer("SH=abc"));
                Assert.Equal(Answer.Unknown, EvalPlayer("SH=1,2"));
                Assert.Equal(Answer.Unknown, EvalPlayer("SH~20"));
            });
        }

        [Fact]
        public void SH_uses_Paris_server_time_across_winter_CET_and_summer_CEST()
        {
            // Winter (CET, UTC+1): 18:30 UTC = 19:30 Paris (day), 19:00 UTC = 20:00 Paris (night),
            // 06:59 UTC = 07:59 Paris (night), 07:00 UTC = 08:00 Paris (day).
            AssertParisHour(new DateTime(2026, 12, 2, 18, 30, 0, DateTimeKind.Utc), expectedHour: 19, expectedNight: false);
            AssertParisHour(new DateTime(2026, 12, 2, 19, 0, 0, DateTimeKind.Utc), expectedHour: 20, expectedNight: true);
            AssertParisHour(new DateTime(2026, 12, 2, 6, 59, 0, DateTimeKind.Utc), expectedHour: 7, expectedNight: true);
            AssertParisHour(new DateTime(2026, 12, 2, 7, 0, 0, DateTimeKind.Utc), expectedHour: 8, expectedNight: false);

            // Summer (CEST, UTC+2): 17:59 UTC = 19:59 Paris (day), 18:00 UTC = 20:00 Paris (night),
            // 05:59 UTC = 07:59 Paris (night), 06:00 UTC = 08:00 Paris (day).
            AssertParisHour(new DateTime(2026, 7, 15, 17, 59, 0, DateTimeKind.Utc), expectedHour: 19, expectedNight: false);
            AssertParisHour(new DateTime(2026, 7, 15, 18, 0, 0, DateTimeKind.Utc), expectedHour: 20, expectedNight: true);
            AssertParisHour(new DateTime(2026, 7, 15, 5, 59, 0, DateTimeKind.Utc), expectedHour: 7, expectedNight: true);
            AssertParisHour(new DateTime(2026, 7, 15, 6, 0, 0, DateTimeKind.Utc), expectedHour: 8, expectedNight: false);
        }

        private static void AssertParisHour(DateTime utcInstant, int expectedHour, bool expectedNight)
        {
            At(utcInstant, () =>
            {
                var verdict = QuestCriterion.Judge("SH>19|SH<8", new Facts());
                Assert.True(verdict.FullyJudged);
                Assert.Equal(expectedNight, verdict.Met);
                Assert.True(QuestCriterion.Judge("SH=" + expectedHour, new Facts()).Met);

                Assert.Equal(expectedNight ? Answer.True : Answer.False, EvalPlayer("SH>19|SH<8"));
                Assert.Equal(Answer.True, EvalPlayer("SH=" + expectedHour));

                Assert.Equal((long)expectedHour, new Achievements.CharacterFacts().Scalar("SH"));
            });
        }
    }
}
