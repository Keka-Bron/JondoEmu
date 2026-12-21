using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    // DPLN «Le monde à l'envers». Only six native questions announce the timer.
    // The dialogue rows decide which answers are right, including on retries.
    internal static class AnkabarQuiz
    {
        private static readonly int[] First = { 36414, 36455, 36479, 36506, 36530, 36572 };
        private static readonly int[] Others =
        {
            36417, 36423, 36428, 36434, 36458, 36461, 36462, 36464, 36482, 36485, 36486, 36488,
            36509, 36512, 36513, 36515, 36533, 36536, 36537, 36539, 36575, 36578, 36579, 36581
        };
        private static readonly ConditionalWeakTable<GameSession, Round> Active = new();

        internal sealed class Round(long start)
        {
            private readonly int[] questions = Others.OrderBy(_ => Random.Shared.Next()).Take(9)
                .Prepend(First[Random.Shared.Next(First.Length)]).ToArray();
            private int index;
            internal int Current => questions[index];
            internal int Answer(long question, bool correct, long now)
            {
                if (now - start >= 120_000) return 36422;
                if (!correct || Current != question) return 36418;
                return ++index == questions.Length ? 36912 : Current;
            }
        }

        internal static long Next(GameSession session, long message, long reply, long next)
        {
            if (message == 36413 && reply == 48258)
            {
                var round = new Round(Environment.TickCount64);
                Active.Remove(session);
                Active.Add(session, round);
                return round.Current;
            }
            if (next != 36912 && next != 36418) return next;
            if (!Active.TryGetValue(session, out var current)) return 36418;
            int result = current.Answer(message, next == 36912, Environment.TickCount64);
            if (result is 36912 or 36418 or 36422) Active.Remove(session);
            return result;
        }
    }
}
