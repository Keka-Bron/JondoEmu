using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class OsavoraRecipeTests
{
    private static QuestRun Start(int seed)
    {
        var run = new QuestRun(2536, 3217) { Seed = seed };
        run.Done.Add(19505);
        return run;
    }

    private static long Try(QuestRun run, int seed)
    {
        int slot = 0;
        foreach (int first in new[] { 81222, 81215, 81212, 81209, 81225 })
        {
            long message = 59394 - slot++;
            Assert.Equal(message - 1, OsavoraRecipe.Next(run, message, first + seed % 3, message - 1));
            seed /= 3;
        }
        OsavoraRecipe.Next(run, 59389, 81231, 59395);
        return OsavoraRecipe.Next(run, 59395, 81230, 59396, 59397);
    }

    [Fact]
    public void Every_recipe_has_one_solution_and_an_accurate_hint()
    {
        for (int seed = 0; seed < 243; seed++)
        {
            var run = Start(seed);
            for (int guess = 0; guess < 243; guess++)
            {
                long result = Try(run, guess);
                if (guess == seed)
                {
                    Assert.Equal(59396, result);
                    continue;
                }

                int wrong = 0;
                for (int place = 1; place < 243; place *= 3)
                    if (guess / place % 3 != seed / place % 3) wrong++;
                Assert.Equal(59397, result);
                Assert.Equal(59403 - wrong, OsavoraRecipe.Next(run, 59397, 81229, 59398));
            }
        }
    }

    [Fact]
    public void Guesses_are_private_and_restarting_does_not_change_the_recipe()
    {
        var first = Start(242);
        Assert.Equal(59397, Try(first, 0));
        Assert.Equal(59396, Try(Start(243), 0));
        Assert.Equal(59398, OsavoraRecipe.Next(first, 59397, 81229, 59398));
        Assert.Equal(59394, OsavoraRecipe.Next(Start(242), 59395, 81230, 59396, 59397));
        Assert.Equal(59396, Try(Start(242), 242));
    }
}
