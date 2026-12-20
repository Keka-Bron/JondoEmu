using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

// DPLN Oranges pressées. Each runner gets one stable location per checkpoint.
// The quest seed and starting time are packed with the run, including on logout.
internal static class KwismasRace
{
    internal const int Quest = 857;
    internal const long Start = 66062850;
    private static readonly int[] RaceItems = { 12959, 12960, 12961, 12962, 13622, 13623 };

    internal static bool Visible(Npcs.Spawn npc, long character, QuestRun? run)
    {
        if (npc.NpcId is not (1527 or 1528 or 1529)) return true;
        if (run == null || run.Finished) return npc.NpcId == 1527 && npc.MapId == Start;
        return Pick(npc.NpcId, character, run.Seed) == npc.MapId;
    }

    internal static long Pick(int npc, long character, int seed)
    {
        long[] maps = npc switch
        {
            1528 => [66060293, 66191877, 66193412, 66193923],
            1529 => [66193668, 66192645, 66061061],
            1527 => [66063617, Start, 66062339],
            _ => []
        };
        return long.Parse(QuestPicks.Draw(maps.Select(QuestPicks.MapKey), 1, character,
            Quest, seed, npc.ToString()).Single());
    }

    internal static async Task StartAsync(GameSession session)
    {
        await ClearAsync(session);
        await QuestFollowers.GiveAsync(session.Stream, 12959, 1);
        await QuestFollowers.GiveAsync(session.Stream, 12962, 1);
    }

    internal static async Task ClearAsync(GameSession session)
    {
        foreach (int id in RaceItems)
            if (Equipment.HowMany(session, id) is int held && held > 0)
                await QuestFollowers.TakeAsync(session.Stream, id, held);
    }

    internal static async Task StopAsync(GameSession session)
    {
        if (Quests.Log?.Active(Quest) != true) return;
        await using var changed = CriterionActors.TrackQuestNpcs(session);
        await ClearAsync(session);
        await Quests.AbandonAttemptAsync(session, Quest);
    }
}
