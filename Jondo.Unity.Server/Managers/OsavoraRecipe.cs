using System.Runtime.CompilerServices;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

// Les gloutons des dimensions, 19506. Each question offers three ingredients.
// The target is stable across conversations and reconnects. Only a guess in
// progress is transient. A wrong recipe reports the number of wrong choices.
// https://www.dofuspourlesnoobs.com/les-gloutons-des-dimensions.html
internal sealed class OsavoraRecipe
{
    private static readonly ConditionalWeakTable<QuestRun, OsavoraRecipe> Attempts = new();
    private static readonly int[] FirstReply = { 81222, 81215, 81212, 81209, 81225 };
    private int index;
    private int errors;

    internal static long Next(QuestRun run, long question, long reply, long next, long otherwise = 0)
    {
        if (question < 59389 || question > 59397 || run.Finished ||
            run.QuestId != 2536 || !run.Done.Contains(19505) || run.Done.Contains(19506))
            return next;

        var guess = Attempts.GetOrCreateValue(run);
        if (question is >= 59390 and <= 59394)
        {
            int slot = 59394 - (int)question;
            if (slot == 0) guess.index = guess.errors = 0;
            long choice = reply - FirstReply[slot];
            if (slot != guess.index || choice is < 0 or > 2) return 59394;

            // Five base-three digits give the 243 possible recipes.
            int seed = run.Seed;
            for (int i = 0; i < slot; i++) seed /= 3;
            if (choice != seed % 3) guess.errors++;
            guess.index++;
        }
        if (question == 59397)
        {
            Attempts.Remove(run);
            return guess.index == 5 && guess.errors > 0 ? 59403 - guess.errors : 59394;
        }
        if (question != 59395) return next;
        if (guess.index == 5 && guess.errors != 0) return otherwise != 0 ? otherwise : 59394;
        Attempts.Remove(run);
        if (guess.index != 5) return 59394;
        return next;
    }
}
