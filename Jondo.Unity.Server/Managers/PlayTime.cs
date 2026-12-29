using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The time each session spends in the world, and the maps it goes through, written to
    /// <see cref="CharacterStatistics"/> every minute and on leaving: a crash loses a minute at most.
    /// </summary>
    internal static class PlayTime
    {
        private static readonly TimeSpan Period = TimeSpan.FromMinutes(1);

        private sealed class Visit
        {
            public required long Character { get; init; }
            public long Since;
            public long Map;
            public int Maps;
        }

        private static readonly ConcurrentDictionary<Guid, Visit> _visits = new();
        private static Timer? _clock;
        private static readonly object _clockLock = new object();

        /// <summary>For tests: the milliseconds the time is counted with.</summary>
        internal static Func<long> Now = () => Environment.TickCount64;

        public static void Entered(Guid session, long character)
        {
            if (_visits.TryGetValue(session, out var already))
            {
                if (already.Character == character) return;
                Left(session);
            }
            _visits[session] = new Visit { Character = character, Since = Now() };
            lock (_clockLock) _clock ??= new Timer(_ => WriteAll(), null, Period, Period);
        }

        /// <summary>The map a session is on. The one it came in on is no journey, nor is the same one again.</summary>
        public static void OnMap(Guid session, long map)
        {
            if (!_visits.TryGetValue(session, out var visit)) return;
            lock (visit)
            {
                if (visit.Map != 0 && visit.Map != map) visit.Maps++;
                visit.Map = map;
            }
        }

        public static void Left(Guid session)
        {
            if (_visits.TryRemove(session, out var visit)) Write(visit);
        }

        /// <summary>Writes one session's time up to now, so that it is read whole.</summary>
        public static void WriteNow(Guid session)
        {
            if (_visits.TryGetValue(session, out var visit)) Write(visit);
        }

        public static void WriteAll()
        {
            foreach (var visit in _visits.Values) Write(visit);
        }

        private static void Write(Visit visit)
        {
            long seconds;
            int maps;
            lock (visit)
            {
                seconds = (Now() - visit.Since) / 1000;
                visit.Since += seconds * 1000;   // the fraction stays for the next time
                maps = visit.Maps;
                visit.Maps = 0;
            }
            CharacterStatistics.Write(visit.Character, new[]
            {
                new CharacterStatistics.Change(CharacterStatistics.SecondsPlayed, 0, seconds),
                new CharacterStatistics.Change(CharacterStatistics.MapsEntered, 0, maps),
            });
        }
    }
}
