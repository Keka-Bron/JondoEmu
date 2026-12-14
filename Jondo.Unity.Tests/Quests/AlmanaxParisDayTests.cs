using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Almanax;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// The calendar, daily offering tally and temple all change at Paris midnight, including when
    /// a server runs in UTC. Unspecified dates retain the Paris-date meaning used by the harness.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class AlmanaxParisDayTests
    {
        private static DateTime Instant(string text)
            => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        [Theory]
        [InlineData("2026-12-31T22:59:59Z", 20261231L)]
        [InlineData("2026-12-31T23:00:00Z", 20270101L)]
        [InlineData("2026-07-20T21:59:59Z", 20260720L)]
        [InlineData("2026-07-20T22:00:00Z", 20260721L)]
        [InlineData("2028-02-28T23:00:00Z", 20280229L)]
        public void Daily_tallies_use_the_Paris_day_of_an_instant(string text, long expected)
        {
            var instant = Instant(text);
            Assert.Equal(expected, Almanax.DayKey(instant));
            Assert.Equal(expected, Almanax.DayKey(instant.ToLocalTime()));

            var clock = Almanax.Clock;
            try
            {
                Almanax.Clock = () => instant;
                var tallies = new Dictionary<(string Kind, long Key), long>
                {
                    [(Almanax.OfferingKind, 965)] = expected,
                };
                Assert.True(Almanax.OfferedToday(tallies, 965));
                tallies[(Almanax.OfferingKind, 965)] = expected - 1;
                Assert.False(Almanax.OfferedToday(tallies, 965));
            }
            finally { Almanax.Clock = clock; }
        }

        [Theory]
        [InlineData("2026-12-31T22:59:59Z", 109)]
        [InlineData("2026-12-31T23:00:00Z", 132)]
        [InlineData("2026-07-20T21:59:59Z", 338)]
        [InlineData("2026-07-20T22:00:00Z", 339)]
        [InlineData("2026-10-11T21:59:59Z", 26)]
        [InlineData("2026-10-11T22:00:00Z", 47)]
        [InlineData("2028-02-28T23:00:00Z", 192)]
        public void Calendar_and_entry_packet_use_Paris_midnight_including_moveable_feasts(string text, int entry)
        {
            if (!File.Exists(Paths.AlmanaxJson)) return;
            var instant = Instant(text);
            var calendar = new AlmanaxCalendar();
            Assert.Equal(entry, calendar.DayOf(instant)!.Id);
            Assert.Equal(entry, calendar.DayOf(instant.ToLocalTime())!.Id);

            var clock = Almanax.Clock;
            try
            {
                Almanax.Reset();
                Almanax.Clock = () => instant;
                Almanax.Load();
                Assert.Equal(entry, Almanax.Today()!.Id);
                Assert.Equal(new AlmanachCalendarDateEvent(entry),
                    Jondo.Unity.Server.Network.EntryEnvironmentMessages.Live.Calendar());
            }
            finally { Almanax.Clock = clock; Almanax.Reset(); }
        }

        [Theory]
        [InlineData("2026-03-19T22:59:59Z", AlmanaxTemple.Season.Winter, 101451269L)]
        [InlineData("2026-03-19T23:00:00Z", AlmanaxTemple.Season.Spring, 101452289L)]
        [InlineData("2026-06-20T21:59:59Z", AlmanaxTemple.Season.Spring, 101452293L)]
        [InlineData("2026-06-20T22:00:00Z", AlmanaxTemple.Season.Summer, 101453313L)]
        [InlineData("2026-07-20T21:59:59Z", AlmanaxTemple.Season.Summer, 101453313L)]
        [InlineData("2026-07-20T22:00:00Z", AlmanaxTemple.Season.Summer, 101453315L)]
        [InlineData("2026-09-21T21:59:59Z", AlmanaxTemple.Season.Summer, 101453317L)]
        [InlineData("2026-09-21T22:00:00Z", AlmanaxTemple.Season.Autumn, 101450241L)]
        [InlineData("2026-12-20T22:59:59Z", AlmanaxTemple.Season.Autumn, 101450245L)]
        [InlineData("2026-12-20T23:00:00Z", AlmanaxTemple.Season.Winter, 101451265L)]
        public void The_temple_room_and_door_change_on_the_Paris_date(string text, AlmanaxTemple.Season season, long room)
        {
            var instant = Instant(text);
            foreach (var date in new[] { instant, instant.ToLocalTime() })
            {
                Assert.Equal(season, AlmanaxTemple.SeasonOf(date));
                Assert.Equal(room, AlmanaxTemple.RoomOf(date));
                Assert.Equal((AlmanaxTemple.HallOf(season), AlmanaxTemple.HallArrival),
                    AlmanaxTemple.Destination(AlmanaxTemple.Sanctuary, AlmanaxTemple.SanctuaryDoorCell, date));
                Assert.Equal((room, AlmanaxTemple.RoomArrival),
                    AlmanaxTemple.Destination(AlmanaxTemple.HallOf(season), AlmanaxTemple.DoorCellOf(season), date));
            }
        }

        [Theory]
        [InlineData(2026, 7, 20, 20260720L, 338, AlmanaxTemple.Season.Summer, 101453313L)]
        [InlineData(2026, 12, 20, 20261220L, 98, AlmanaxTemple.Season.Autumn, 101450245L)]
        [InlineData(2026, 12, 31, 20261231L, 109, AlmanaxTemple.Season.Winter, 101451265L)]
        public void Unspecified_times_are_already_Paris_dates(int year, int month, int day, long key, int entry,
            AlmanaxTemple.Season season, long room)
        {
            var date = new DateTime(year, month, day, 23, 59, 59, DateTimeKind.Unspecified);
            Assert.Equal(key, Almanax.DayKey(date));
            Assert.Equal(season, AlmanaxTemple.SeasonOf(date));
            Assert.Equal(room, AlmanaxTemple.RoomOf(date));
            if (File.Exists(Paths.AlmanaxJson))
                Assert.Equal(entry, new AlmanaxCalendar().DayOf(date)!.Id);
        }

        [Fact]
        public void The_saint_cache_refreshes_at_Paris_midnight_on_the_same_UTC_date()
        {
            if (!File.Exists(Paths.AlmanaxJson) || !File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            var clock = Almanax.Clock;
            const long room = 101450241; // 25 and 26 September, the first autumn room.
            try
            {
                AlmanaxTemple.Reset();
                Almanax.Reset();
                Almanax.Clock = () => new DateTime(2026, 9, 25, 21, 59, 59, DateTimeKind.Utc);
                Almanax.Load();
                Npcs.Initialize();
                int before = Almanax.Today()!.Saint;
                Assert.Contains(Npcs.Of(room), npc => npc.NpcId == before);

                Almanax.Clock = () => new DateTime(2026, 9, 25, 22, 0, 0, DateTimeKind.Utc);
                int after = Almanax.Today()!.Saint;
                Assert.NotEqual(before, after);
                var npcs = Npcs.Of(room).ToArray();
                Assert.Contains(npcs, npc => npc.NpcId == after);
                Assert.DoesNotContain(npcs, npc => npc.NpcId == before);
            }
            finally
            {
                AlmanaxTemple.Reset();
                Almanax.Clock = clock;
                Almanax.Reset();
            }
        }
    }
}
