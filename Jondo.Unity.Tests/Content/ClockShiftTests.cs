using System;
using System.IO;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The test harness's clock shift (QuestCriterion.ClockShift, the "clock" test route): the
    /// server's default clock moved to a Paris time and left ticking, so the hour criterion «SH»,
    /// the date «Sd»/«SG» and the almanax day «Ad» read the moved time, and a reset puts every one
    /// of them back on the real clock.
    /// </summary>
    [Collection(Jondo.Unity.Tests.Quests.AlmanaxTests.AlmanaxClock)]
    public sealed class ClockShiftTests : IDisposable
    {
        public void Dispose() => QuestCriterion.ClockShift = TimeSpan.Zero;

        private static Answer EvalPlayer(string criterion)
            => Criterion.Evaluate(criterion, c => PlayerCriteria.Resolve(c, new PlayerCriteria.Facts(null, null, null, 0, _ => 0)));

        private static DateTime ParisNow() => QuestCriterion.OnParisClock(Almanax.Clock());

        [Fact]
        public void SH_follows_the_shifted_clock_and_reset_returns_to_the_real_hour()
        {
            var today = QuestCriterion.OnParisClock(DateTime.UtcNow).Date;

            QuestCriterion.ShiftClockTo(today.AddHours(19).AddMinutes(5));
            Assert.Equal(19, QuestCriterion.ServerHour(Almanax.Clock()));
            Assert.Equal(Answer.True, EvalPlayer("SH=19"));
            Assert.Equal(Answer.True, EvalPlayer("SH>18&SH<20"));
            Assert.Equal(Answer.False, EvalPlayer("SH>7&SH<19"));

            QuestCriterion.ShiftClockTo(today.AddHours(3));
            Assert.Equal(Answer.True, EvalPlayer("SH>19|SH<8"));
            Assert.Equal(Answer.False, EvalPlayer("SH>7&SH<20"));

            QuestCriterion.ClockShift = TimeSpan.Zero;
            Assert.True((Almanax.Clock() - DateTime.Now).Duration() < TimeSpan.FromSeconds(5));
            var real = QuestCriterion.OnParisClock(DateTime.UtcNow);
            Assert.True((ParisNow() - real).Duration() < TimeSpan.FromSeconds(5));
        }

        [Fact]
        public void The_quest_log_ages_with_the_shifted_clock()
        {
            Assert.True((QuestLog.Clock() - DateTime.Now).Duration() < TimeSpan.FromSeconds(5));
            QuestCriterion.ClockShift = TimeSpan.FromHours(25);
            Assert.True((QuestLog.Clock() - DateTime.Now.AddHours(25)).Duration() < TimeSpan.FromSeconds(5));
        }

        [Fact]
        public void The_age_of_an_item_is_read_on_the_shifted_clock()
        {
            Assert.True((QuestCriterion.Now - DateTimeOffset.UtcNow).Duration() < TimeSpan.FromSeconds(5));
            QuestCriterion.ClockShift = TimeSpan.FromHours(2);
            Assert.True((QuestCriterion.Now - DateTimeOffset.UtcNow.AddHours(2)).Duration() < TimeSpan.FromSeconds(5));
        }

        [Fact]
        public void The_shifted_clock_keeps_ticking_and_crosses_a_change_of_offset()
        {
            // September is summer time in Paris, December is not: the shift is an instant, the
            // clock still reads the Paris time asked for.
            QuestCriterion.ShiftClockTo(new DateTime(2026, 9, 26, 12, 0, 0));
            var first = ParisNow();
            Assert.True((first - new DateTime(2026, 9, 26, 12, 0, 0)).Duration() < TimeSpan.FromSeconds(5));
            System.Threading.Thread.Sleep(20);
            Assert.True(ParisNow() > first);
        }

        [Fact]
        public void Sd_and_SG_and_Ad_follow_the_shifted_date()
        {
            QuestCriterion.ShiftClockTo(new DateTime(2026, 12, 16, 19, 5, 0));
            var facts = new Achievements.CharacterFacts();
            Assert.Equal(16, facts.Scalar("Sd"));
            Assert.Equal(12, facts.Scalar("SG"));

            if (!File.Exists(Paths.AlmanaxJson) || !File.Exists(Paths.QuestsJson)) return;
            try
            {
                Almanax.Load();
                // 26 September, the offering of quest 965 «PL>19&Ad=11».
                QuestCriterion.ShiftClockTo(new DateTime(2026, 9, 26, 12, 0, 0));
                Assert.Equal(11, Almanax.Scalar(Almanax.DayOperator));
                QuestCriterion.ShiftClockTo(new DateTime(2026, 9, 25, 12, 0, 0));
                Assert.NotEqual(11, Almanax.Scalar(Almanax.DayOperator));
            }
            finally { Almanax.Reset(); }
        }

        [Fact]
        public void A_Paris_hour_that_does_not_exist_is_refused()
        {
            // 29 March 2026, 02:30: Paris goes from 02:00 straight to 03:00.
            Assert.Throws<ArgumentException>(() => QuestCriterion.ShiftClockTo(new DateTime(2026, 3, 29, 2, 30, 0)));
            Assert.Equal(TimeSpan.Zero, QuestCriterion.ClockShift);
        }
    }
}
