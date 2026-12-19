using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>Bo Peye's wager. The French client documents 375693, 375697 and
/// 375701 give the exact seven weights. One shared draw lasts until Tuesday 07:00.</summary>
internal static class VulkaniaWager
{
    internal const int Quest = 758, Bo = 1459;
    // Juju, Pikie, Cortek, Lozie, Nevark, Dina, Seb, in the order of the notes.
    private static readonly int[][] Weights = [
        [65, 61, 27, 38, 123, 659, 5],
        [63, 62, 27, 38, 146, 659, 7],
        [62, 59, 27, 33, 123, 659, 5]
    ];
    // INFERRED association of the annotated cards to names. Only identity matters.
    private static readonly int[] Cards = [13246, 13247, 13248, 13249, 13250, 13251, 13255];
    internal static int Sheet(DateTime now)
    {
        // INFERRED rotation: the client supplies the three sets but no live server seed.
        // Count whole weeks rather than ISO week numbers, which repeat across New Year.
        return 1 + (int)(QuestResets.Weekly(now).Ticks / TimeSpan.TicksPerDay / 7 % 3);
    }

    internal static bool Wins(int sheet, Func<int, int> carried)
    {
        if (sheet is < 1 or > 3) return false;
        int cards = 0, sum = 0;
        for (int i = 0; i < Cards.Length; ++i)
        {
            int amount = carried(Cards[i]);
            if (amount == 0) continue;
            if (amount != 1) return false;
            ++cards;
            sum += Weights[sheet - 1][i];
        }
        return cards == 3 && sum == 215;
    }

    internal static bool Current(QuestRun run, DateTime now) =>
        run.AttemptStartedAt >= new DateTimeOffset(QuestResets.Weekly(now)).ToUnixTimeSeconds()
        && run.Seed == Sheet(now);

    internal static bool Available(GameSession session, DialogueChoice choice)
    {
        if (choice.Quest != Quest) return true;
        var run = session.State.Quests?.Run(Quest);
        if (run == null || run.Finished) return false;
        if (choice.Reply is 13128 or 13127) return !Current(run, QuestLog.Clock());
        int Held(int item) => Equipment.HowMany(session, item);
        if (!Current(run, QuestLog.Clock()) || Held(13241 + run.Seed) == 0) return false;
        if (Cards.Contains(choice.Gives) && Held(choice.Gives) != 0) return false;
        if (choice.Reply is 13143 or 13145)
            return Wins(run.Seed, Held) == (choice.Reply == 13143);
        if (choice.Completes == 5697) return Wins(run.Seed, Held);
        return true;
    }

    internal static async Task ClearAsync(GameSession session, bool sheets)
    {
        foreach (int item in sheets ? Cards.Concat([13242,13243,13244]) : Cards)
        {
            int held = Equipment.HowMany(session, item);
            if (held > 0) await Equipment.TakeAsync(session, item, held);
        }
    }

    internal static async Task<bool> PrepareAsync(GameSession session, DateTime now)
    {
        await ClearAsync(session, true);
        return await Equipment.GiveAsync(session, 13241 + Sheet(now), 1);
    }
}
