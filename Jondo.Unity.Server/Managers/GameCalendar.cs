using System;
using System.Collections.Generic;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What the Calendar window (key X) shows besides the Almanax, which the client draws from its
    /// own data: the festivities and the krosmic events that fall in a span.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The festivities are the yearly events this server runs (<see cref="SeasonalEvents"/>), each
    /// named by its row of the client's CalendarEventsDataRoot (<see cref="SeasonalEvents.CalendarEventOf"/>):
    /// their days as the calendar has them, or the whole span while the operator holds one open on
    /// the Events page, and none while he holds it shut.
    /// </para>
    /// <para>
    /// The krosmic events are the client's world events this server keeps (<see cref="WorldEvents"/>):
    /// Osavora's season of each week, from Monday 8:00 to Monday 8:00 in Paris, and Gargandyas's
    /// weekend, the 3660 minutes before the season turns.
    /// </para>
    /// </remarks>
    public static class GameCalendar
    {
        /// <summary>A festivity: the client's calendar event, and its days, [start, end) on the server's clock.</summary>
        public readonly record struct Festivity(int CalendarEvent, DateTime Start, DateTime End);

        /// <summary>A krosmic event: the client's world event, and its span, [start, end).</summary>
        public readonly record struct KrosmicEvent(int WorldEvent, DateTimeOffset Start, DateTimeOffset End);

        /// <summary>The longest span answered, so a forged request cannot make the server count for ever.</summary>
        public static readonly TimeSpan LongestSpan = TimeSpan.FromDays(400);

        /// <summary>The festivities whose days touch [from, to].</summary>
        public static List<Festivity> FestivitiesBetween(DateTime from, DateTime to)
        {
            var found = new List<Festivity>();
            if (to < from) return found;
            if (to - from > LongestSpan) to = from + LongestSpan;
            foreach (int criterion in SeasonalEvents.Events)
            {
                int calendarEvent = SeasonalEvents.CalendarEventOf(criterion);
                if (calendarEvent == 0) continue;
                var mode = SeasonalEvents.ForcedOn.ContainsKey(criterion) ? EventMode.On : EventSettings.Current.ModeOf(criterion);
                if (mode == EventMode.Off) continue;
                if (mode == EventMode.On)
                {
                    found.Add(new Festivity(calendarEvent, from, to));
                    continue;
                }
                // A window starting the year before may run into this one (Kwismas does).
                for (int year = from.Year - 1; year <= to.Year; year++)
                {
                    var (start, end) = SeasonalEvents.WindowOf(criterion, year);
                    if (start <= to && end > from) found.Add(new Festivity(calendarEvent, start, end));
                }
            }
            found.Sort((a, b) => a.Start.CompareTo(b.Start));
            return found;
        }

        /// <summary>The krosmic events whose span touches [from, to].</summary>
        public static List<KrosmicEvent> KrosmicEventsBetween(DateTimeOffset from, DateTimeOffset to)
        {
            var found = new List<KrosmicEvent>();
            if (to < from) return found;
            if (to - from > LongestSpan) to = from + LongestSpan;
            for (var start = OsavoraSeasons.SeasonStart(from); start <= to; )
            {
                var end = OsavoraSeasons.NextChange(start);
                found.Add(new KrosmicEvent(WorldEvents.SeasonEvent(OsavoraSeasons.At(start)), start, end));
                var weekend = end - Gargandias.Duration;
                if (weekend <= to && end > from) found.Add(new KrosmicEvent(Gargandias.WorldEvent, weekend, end));
                start = end;
            }
            return found;
        }
    }
}
