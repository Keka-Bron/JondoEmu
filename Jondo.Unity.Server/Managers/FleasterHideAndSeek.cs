using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

internal static class FleasterHideAndSeek
{
    private const long StartMap = 196871168;
    private const int Charli = 4858;
    private const int Decoy = 4859;
    private const int Quest = 2065;
    private const int RetryToken = 20895;

    private sealed record Attempt(DateOnly Day, int Number, DateTimeOffset? RetryAt);
    private static readonly ConcurrentDictionary<long, Attempt> Attempts = new();
    private static long[] _hideouts = [];

    internal static void RefreshHideouts()
    {
        _hideouts = Npcs.AllSpawns.Where(spawn => spawn.NpcId == Decoy && spawn.MapId != StartMap)
            .Select(spawn => spawn.MapId).Distinct().OrderBy(map => map).ToArray();
    }

    private static Attempt GetAttempt(long character, DateTimeOffset now)
    {
        DateOnly day = DateOnly.FromDateTime(now.UtcDateTime);
        if (Attempts.TryGetValue(character, out var attempt) && attempt.Day == day)
            return attempt;
        return new Attempt(day, 0, null);
    }

    // The two active states distinguish a refused retry from an available one.
    internal static int RetryStatus(long character)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset? retryAt = GetAttempt(character, now).RetryAt;
        if (!retryAt.HasValue) return 0;
        return retryAt.Value > now ? 1 : 2;
    }

    internal static bool Visible(Npcs.Spawn spawn, long character)
    {
        if (spawn.NpcId is not (Charli or Decoy) || spawn.MapId == StartMap) return true;
        var hideouts = _hideouts;
        if (character <= 0 || hideouts.Length == 0 || RetryStatus(character) != 0) return false;
        var attempt = GetAttempt(character, DateTimeOffset.UtcNow);
        int index = (int)(((ulong)character + (ulong)attempt.Day.DayNumber + (ulong)attempt.Number)
            % (ulong)hideouts.Length);
        return (spawn.MapId == hideouts[index]) == (spawn.NpcId == Charli);
    }

    internal static async Task OnReplyAsync(
        GameSession session, int npc, long map, long reply)
    {
        if (Quests.Log?.Active(Quest) != true) return;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        long character = session.CharacterId;
        if (npc == Decoy && reply == 43210 && map != StartMap)
        {
            var attempt = GetAttempt(character, now);
            if (!attempt.RetryAt.HasValue)
                Attempts[character] = attempt with { RetryAt = now.AddMinutes(10) };
        }
        else if (npc == Charli && map == StartMap && reply == 43219 && RetryStatus(character) == 2)
        {
            var attempt = GetAttempt(character, now);
            if (Equipment.HowMany(session, RetryToken) > 0)
                await QuestFollowers.TakeAsync(session.Stream, RetryToken, 1);
            Attempts[character] = attempt with { RetryAt = null, Number = attempt.Number + 1 };
        }
    }
}
