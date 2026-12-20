using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Calendar window (key X): its week, mdm { 1 from, 2 to }, answered with the festivities
    /// and krosmic events that touch it, mdq { 2 mdr[], 3 mdn[] }. mdm went unanswered, and the
    /// window showed the Almanax alone.
    /// </summary>
    [Collection("MapManager")]
    public sealed class CalendarTests
    {
        public CalendarTests() => EventSettings.UseForTests(new EventSettings());

        /// <summary>The week the bug report's client sent, as it sent it.</summary>
        private static byte[] Week(string from, string to) => Pb.New().Str(1, from).Str(2, to).Build();

        [Fact]
        public void The_week_is_read_as_the_client_writes_it()
        {
            var (from, to) = CalendarHandler.ReadWeek(Week("2026-12-14T00:00:00Z", "2026-12-20T23:59:59Z"), DateTime.Now);
            Assert.Equal(new DateTime(2026, 12, 14), from);
            Assert.Equal(new DateTime(2026, 12, 20, 23, 59, 59), to);

            // Unreadable: this week, Monday to Sunday.
            var (monday, sunday) = CalendarHandler.ReadWeek(Week("soon", ""), new DateTime(2026, 12, 17, 15, 0, 0));
            Assert.Equal(new DateTime(2026, 12, 14), monday);
            Assert.Equal(new DateTime(2026, 12, 20, 23, 59, 59), sunday);
        }

        [Fact]
        public void A_week_shows_the_festivities_running_in_it()
        {
            // Kwismas runs from 15 December into January: festivity 1, «Kwismas».
            var december = GameCalendar.FestivitiesBetween(new DateTime(2026, 12, 14), new DateTime(2026, 12, 20, 23, 59, 59));
            Assert.Equal(new[] { new GameCalendar.Festivity(1, new DateTime(2026, 12, 15), new DateTime(2027, 2, 1)) }, december);

            // Last year's Kwismas still runs at the end of January.
            var january = GameCalendar.FestivitiesBetween(new DateTime(2026, 1, 26), new DateTime(2026, 2, 1, 23, 59, 59));
            Assert.Equal(new[] { 1 }, january.Select(f => f.CalendarEvent));
            Assert.Equal(new DateTime(2025, 12, 15), january[0].Start);

            // Saint Ballotwine (17): the week of 14 February, Tuesday 10 to Tuesday 17 in 2026.
            var february = GameCalendar.FestivitiesBetween(new DateTime(2026, 2, 9), new DateTime(2026, 2, 15, 23, 59, 59));
            Assert.Equal(new[] { new GameCalendar.Festivity(17, new DateTime(2026, 2, 10), new DateTime(2026, 2, 17)) }, february);

            Assert.Empty(GameCalendar.FestivitiesBetween(new DateTime(2026, 6, 1), new DateTime(2026, 6, 7, 23, 59, 59)));
        }

        [Fact]
        public void What_the_operator_holds_is_what_the_calendar_shows()
        {
            try
            {
                EventSettings.UseForTests(new EventSettings { Halouine = EventMode.On, Kwismas = EventMode.Off });
                var from = new DateTime(2026, 12, 14);
                var to = new DateTime(2026, 12, 20, 23, 59, 59);
                // Al Howin (19), held open, runs the whole week; Kwismas, held shut, is gone.
                Assert.Equal(new[] { new GameCalendar.Festivity(19, from, to) }, GameCalendar.FestivitiesBetween(from, to));
            }
            finally { EventSettings.UseForTests(new EventSettings()); }
        }

        [Fact]
        public void A_week_shows_the_seasons_and_the_weekends_of_Osavora()
        {
            // The first Naissance's week (Monday 21 July 2025, 8:00 in Paris = 6:00 UTC): the week
            // before's Repos until Monday morning, its weekend with Gargandyas, then the Naissance and
            // the next weekend, Friday 19:00 to Monday 8:00 in Paris.
            var from = new DateTimeOffset(2025, 7, 21, 0, 0, 0, TimeSpan.Zero);
            var events = GameCalendar.KrosmicEventsBetween(from, from.AddDays(7).AddSeconds(-1));
            var turn = new DateTimeOffset(2025, 7, 21, 6, 0, 0, TimeSpan.Zero);
            Assert.Equal(new[]
            {
                new GameCalendar.KrosmicEvent(WorldEvents.Repos, turn.AddDays(-7), turn),
                new GameCalendar.KrosmicEvent(Gargandias.WorldEvent, turn - Gargandias.Duration, turn),
                new GameCalendar.KrosmicEvent(WorldEvents.Naissance, turn, turn.AddDays(7)),
                new GameCalendar.KrosmicEvent(Gargandias.WorldEvent, turn.AddDays(7) - Gargandias.Duration, turn.AddDays(7)),
            }, events);
            Assert.Equal(new DateTimeOffset(2025, 7, 25, 17, 0, 0, TimeSpan.Zero), events[3].Start);
        }

        /// <summary>
        /// The whole exchange: mdq on root 3 under the request's id, each krosmic event with its
        /// world event, start and end, each festivity with its calendar event, in the client's
        /// format, which DateTime.Parse brings back to the days the server meant.
        /// </summary>
        [Fact]
        public async Task The_week_is_answered_with_an_mdq_under_its_request_id()
        {
            await using var pipe = await ClientPipe.OpenAsync(8_870_200_001, 8_870_200_101, 8_870_555_201, "Calendario");
            byte[] request = Pb.New().Msg(2, Pb.New()
                .Msg(1, Pb.New().Str(1, ConnectionProtocol.UriPrefix + Op.Mdm).Bytes(2, Week("2026-12-14T00:00:00Z", "2026-12-20T23:59:59Z")))
                .Var(2, 41)).Build();
            await CalendarHandler.AskAsync(pipe.ToClient, request);

            byte[] frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            var root = ProtoMessage.Parse(frame).Fields.Single();
            Assert.Equal(3, root.FieldNumber);
            Assert.Equal(41, ProtoMessage.Parse(root.BytesValue).Fields.Single(f => f.FieldNumber == 2).VarIntValue);
            byte[] mdq = ConnectionProtocol.ReadPayload(frame, Op.Mdq)!;
            Assert.Equal(CalendarHandler.Build(new DateTime(2026, 12, 14), new DateTime(2026, 12, 20, 23, 59, 59)), mdq);

            var message = ProtoMessage.Parse(mdq);
            Assert.DoesNotContain(message.Fields, f => f.FieldNumber == 1);   // result 0

            var festivity = ProtoMessage.Parse(message.Fields.Single(f => f.FieldNumber == 3).BytesValue);
            Assert.Equal(1, Var(festivity, 3));
            Assert.Equal(new DateTime(2026, 12, 15), Parsed(festivity, 1));
            Assert.Equal(new DateTime(2027, 1, 31, 23, 59, 59), Parsed(festivity, 2));

            var krosmic = message.Fields.Where(f => f.FieldNumber == 2).Select(f => ProtoMessage.Parse(f.BytesValue)).ToList();
            // The week before's Naissance and its weekend, then the Chasse and its weekend.
            Assert.Equal(new long[] { WorldEvents.Naissance, Gargandias.WorldEvent, WorldEvents.Chasse, Gargandias.WorldEvent },
                krosmic.Select(k => Var(k, 2)));
            foreach (var k in krosmic)
            {
                Assert.False(string.IsNullOrEmpty(Text(k, 1)));
                Assert.True(Parsed(k, 4) < Parsed(k, 3));
            }
            // The Chasse from Monday 14 December, 8:00 in Paris (7:00 UTC).
            Assert.Equal(new DateTimeOffset(2026, 12, 14, 7, 0, 0, TimeSpan.Zero),
                DateTimeOffset.Parse(Text(krosmic[2], 4), CultureInfo.InvariantCulture));
        }

        private static long Var(ProtoMessage message, int field) => message.Fields.Single(f => f.FieldNumber == field).VarIntValue;

        private static string Text(ProtoMessage message, int field)
            => System.Text.Encoding.UTF8.GetString(message.Fields.Single(f => f.FieldNumber == field).BytesValue);

        /// <summary>As the client reads it: DateTime.Parse, to its own clock.</summary>
        private static DateTime Parsed(ProtoMessage message, int field) => DateTime.Parse(Text(message, field), CultureInfo.InvariantCulture);
    }
}
