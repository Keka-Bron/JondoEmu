using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public class GuildRaidReadingTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_fifth_distinct_page_read_completes_exploration_at_level_190(int last)
    {
        if (!File.Exists(Paths.AchievementsJson)) return;
        const int exploration = 9043;
        var catalogue = new AchievementCatalogue();
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_400_000 + last;
        state.CharacterLevel = 190;
        state.Achievements = new AchievementLog(catalogue, new Achievements.CharacterFacts()) { Owner = state.CharacterId };

        Assert.Equal(0, GuildRaidSanctuary.PageMark(34303));
        Assert.Equal(0, GuildRaidSanctuary.PageMark(34309)); // complete manuscript
        foreach (int i in Enumerable.Range(0, 5).OrderBy(i => i == last))
        {
            int item = 34304 + i;
            int mark = GuildRaidSanctuary.PageMark(item);
            Assert.Equal(99018214 + i, mark);
            Assert.Contains(exploration, catalogue.WaitingOn("Ue", mark));
            Assert.False(state.Achievements.Holds(exploration));
            Assert.True(state.ElementsUsed.Add(mark));
            Assert.False(state.ElementsUsed.Add(mark));
            if (i == last)
            {
                state.CharacterLevel = 189;
                Assert.False(state.Achievements.Holds(exploration));
                state.CharacterLevel = 190;
            }
        }
        Assert.True(state.Achievements.Check(exploration).Earned);
        Assert.False(state.Achievements.Check(exploration).Earned);
        Assert.True(state.Achievements.MarkClaimed(exploration));
        Assert.False(state.Achievements.MarkClaimed(exploration));
    }
}
