using System;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The Calendar window (key X): the week's festivities and krosmic events, asked for every time
    /// the window opens or turns a week.
    /// </summary>
    /// <remarks>
    /// <para>
    /// READ OFF THE CLIENT (3.6.10.11); no capture holds the exchange. The calendar service eux sends
    /// the week as it opens (eux::bcvo; the frame euv sends the same on its week buttons):
    /// </para>
    /// <code>
    ///   C->S  mdm { 1 from, 2 to }       "yyyy-MM-ddTHH:mm:ssZ": the week from Monday 00:00 to Sunday 23:59:59
    ///   S->C  mdq { 1 result, 2 mdr[], 3 mdn[] }
    ///           mdr { 1 id, 2 world event, 3 optional end, 4 start }   a krosmic event
    ///           mdn { 1 start, 2 end, 3 calendar event }                a festivity
    /// </code>
    /// <para>
    /// The frame euw takes mdq (bcui): it keeps the mdn under eux+120 and the mdr under eux+128 and
    /// redraws (bcvp). There each mdn's dates go through DateTime.Parse and its f3 to
    /// CalendarEventsDataRoot.GetCalendarEventById, drawn on the festivities' row; each mdr's f2 goes
    /// to WorldEventsDataRoot.GetWorldEventById, its f4 is the start and its f3 the end -- or, when
    /// empty, the start plus the world event's own duration --, drawn on the krosmic events' row.
    /// mdq's f1 (enum mdo, 0 to 4) is not read there; it goes as 0. The ends are sent the way the
    /// client writes its own: the last second of the span.
    /// </para>
    /// <para>
    /// The answer goes on root 3 with the request's id, as the real server answers every request.
    /// </para>
    /// </remarks>
    public static class CalendarHandler
    {
        /// <summary>The client's date format (the string eux::bcvo formats the week with).</summary>
        public const string DateFormat = "yyyy-MM-ddTHH:mm:ssZ";

        public static async Task AskAsync(NetworkStream stream, byte[] payload)
        {
            byte[]? mdm = ConnectionProtocol.ReadPayload(payload, Op.Mdm);
            if (mdm == null) return;
            var (from, to) = ReadWeek(mdm, DateTime.Now);
            byte[] mdq = Build(from, to);
            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                ConnectionProtocol.Answer(Op.Mdq, mdq, ConnectionProtocol.RequestId(payload)));
        }

        /// <summary>
        /// The week asked for, on the server's clock. The client formats its own wall clock with a
        /// literal «Z» (the format has no zone specifier), so the figures are taken as they are
        /// written. A request that cannot be read stands for this week, Monday to Sunday.
        /// </summary>
        public static (DateTime From, DateTime To) ReadWeek(byte[] mdm, DateTime now)
        {
            var fields = ProtoMessage.Parse(mdm).Fields;
            string Text(int number) => fields.FirstOrDefault(f => f.FieldNumber == number && f.WireType == 2) is { } f
                ? System.Text.Encoding.UTF8.GetString(f.BytesValue) : "";
            if (TryRead(Text(1), out var from) && TryRead(Text(2), out var to) && to >= from) return (from, to);
            var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
            return (monday, monday.AddDays(7).AddSeconds(-1));
        }

        private static bool TryRead(string text, out DateTime when)
        {
            bool read = DateTime.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when);
            when = DateTime.SpecifyKind(when, DateTimeKind.Unspecified);
            return read;
        }

        /// <summary>mdq: the krosmic events and festivities that touch [from, to], on the server's clock.</summary>
        public static byte[] Build(DateTime from, DateTime to)
        {
            var mdq = Pb.New();
            var local = TimeZoneInfo.Local;
            var since = new DateTimeOffset(from, local.GetUtcOffset(from));
            var until = new DateTimeOffset(to, local.GetUtcOffset(to));
            foreach (var krosmic in GameCalendar.KrosmicEventsBetween(since, until))
                mdq.Msg(2, Pb.New()
                    .Str(1, $"{krosmic.WorldEvent}-{krosmic.Start.UtcDateTime:yyyyMMddHHmm}")
                    .Var(2, krosmic.WorldEvent)
                    .Str(3, Format(krosmic.End.AddSeconds(-1)))
                    .Str(4, Format(krosmic.Start)));
            foreach (var festivity in GameCalendar.FestivitiesBetween(from, to))
                mdq.Msg(3, Pb.New()
                    .Str(1, Format(new DateTimeOffset(festivity.Start, local.GetUtcOffset(festivity.Start))))
                    .Str(2, Format(new DateTimeOffset(festivity.End, local.GetUtcOffset(festivity.End)).AddSeconds(-1)))
                    .Var(3, festivity.CalendarEvent));
            return mdq.Build();
        }

        /// <summary>A moment as the client parses it: UTC, «Z» and all, which DateTime.Parse brings back to its clock.</summary>
        public static string Format(DateTimeOffset when) => when.UtcDateTime.ToString(DateFormat, CultureInfo.InvariantCulture);
    }
}
