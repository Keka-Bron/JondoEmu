using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class BrakmarWellTests
{
    [Theory]
    [InlineData(1919, 2559, 13309)]
    [InlineData(1920, 2560, 13335)]
    [InlineData(1921, 2561, 13361)]
    public async Task Each_well_can_be_first_but_still_requires_its_own_guardian(int quest, int step, int first)
    {
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        const long character = 8_900_191_601;
        await using var player = await ClientPipe.OpenAsync(character, character, 184813573);
        using var scope = SessionContext.Push(player.Session);
        foreach (var (start, end) in new[] { (2, 9), (10, 16), (17, 23) })
        {
            for (int current = start; current <= end; current++)
            {
                var log = new QuestLog(QuestEngine.Book!, () => 200, () => player.Session.MapId);
                player.Session.State.Quests = log;
                var done = new[] { first, first + 1 }.Concat(Enumerable.Range(first + start, current - start));
                log.Restore(quest, step, string.Join(",", done), finished: false);
                Assert.False(QuestEngine.NotYetRevealed(first + current), $"Blocked objective {first + current}");
                if (current < end) Assert.True(QuestEngine.NotYetRevealed(first + current + 1));
                Assert.True(QuestEngine.NotYetRevealed(first + 24));
            }
        }
    }
}
