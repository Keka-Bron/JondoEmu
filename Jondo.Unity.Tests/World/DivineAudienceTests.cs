using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public class DivineAudienceTests
{
    [Theory]
    [InlineData(1077, 156, 2356, 129236992, 17780, 21309, 2365, 132382720, 17783, 15353, 15355, 1073, 1074, 1075, 1076)]
    [InlineData(1107, 157, 2450, 134220800, 18933, 22597, 2448, 137103360, 18936, 15579, 15580, 1103, 1104, 1105, 1106)]
    [InlineData(1147, 162, 2663, 144703488, 19595, 23445, 2657, 143396353, 19583, 15963, 15965, 1143, 1144, 1145, 1146)]
    [InlineData(1427, 203, 3098, 161351684, 22709, 27309, 3110, 162532097, 23128, 17665, 17667, 1423, 1424, 1425, 1426)]
    [InlineData(8860, 485, 7641, 234750978, 59150, 80974, 7815, 235537669, 59152, 31992, 31994, 8857, 8859, 8856, 8858, 8855)]
    public void An_audience_requires_all_achievements_and_allows_just_one_gift(
        int id, int title, int herald, int front, int hello, int request, int god, int room,
        int greeting, int blessing, int food, params int[] prerequisites)
    {
        if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.AchievementsJson)) return;
        QuestEngine.Load();
        var catalogue = new AchievementCatalogue();
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_400_320_000 + id;
        state.CharacterLevel = 200;
        state.MapId = front;
        var facts = new Achievements.CharacterFacts();
        state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, facts.Scalar);
        var messenger = NpcDialogues.For(herald, front)!;
        var invite = messenger.Line(hello)!.Choice(request)!;
        var audience = NpcDialogues.For(god, room)!;
        var bow = audience.Line(greeting)!.Choices.Single(c => c.Next != 0 && c.Quest == 0);

        static bool Shown(DialogueChoice c) => NpcHandler.SeLeOfrece(c);
        foreach (int missing in prerequisites)
        {
            state.Achievements = new AchievementLog(catalogue, facts);
            foreach (int other in prerequisites.Where(n => n != missing))
                state.Achievements.Restore(other, claimed: true);
            Assert.False(Shown(invite));
        }
        var log = state.Achievements = new AchievementLog(catalogue, facts) { Owner = state.CharacterId };
        foreach (int previous in prerequisites) log.Restore(previous, claimed: true);
        Assert.True(Shown(invite));
        Assert.False(log.Holds(id));
        Assert.False(Shown(bow));

        var response = messenger.Line(invite.Next)!.Choices.Where(Shown).ToArray();
        Assert.Contains(response, c => c.TeleportsTo == 0 && c.Marks == 0);
        var accept = Assert.Single(response, c => c.TeleportsTo == room);
        Assert.NotEqual(0, accept.Marks);
        state.ElementsUsed.Add(accept.Marks);
        state.MapId = room;
        Assert.False(log.Holds(id));
        Assert.True(Shown(bow));

        var options = audience.Line(bow.Next)!.Choices.Where(Shown).ToArray();
        Assert.Equal(3, options.Length);
        Assert.All(options, answer =>
        {
            Assert.Equal(0, answer.GivesKamas);
            Assert.Equal(0, answer.Gives);
            Assert.Equal(0, answer.Marks);
        });
        var rewards = options.Select(c => Assert.Single(audience.Line(c.Next)!.Choices, Shown)).ToArray();
        Assert.Equal(blessing, rewards[0].Gives);
        Assert.Equal(100000, rewards[1].GivesKamas);
        Assert.Equal(food, rewards[2].Gives);
        Assert.Equal(100000, rewards.Sum(c => c.GivesKamas));
        Assert.Equal(2, rewards.Count(c => c.Gives > 0));
        Assert.All(rewards, gift => Assert.Equal(99000000 + id, gift.Marks));
        Assert.Contains(catalogue.Of(id)!.Rewards, r => r.Titles.Contains(title));
        Assert.Contains(id, catalogue.WaitingOn("Ue", rewards[0].Marks));

        state.ElementsUsed.Add(rewards[0].Marks);
        Assert.True(log.Check(id).Earned);
        Assert.False(log.Check(id).Earned);
        Assert.All(rewards, c => Assert.False(Shown(c)));
        Assert.False(Shown(bow));
        if (id == 1427)
        {
            foreach (var gift in rewards)
                Assert.Equal(2020, Assert.Single(audience.Line(gift.Next)!.Choices, Shown).ThenNpc);
            var norn = NpcDialogues.For(2020, room)!;
            var farewell = Assert.Single(norn.Line(23153)!.Choices, Shown);
            Assert.Equal(141, farewell.TeachesEmote);
            Assert.Equal(front, farewell.TeleportsTo);
            Assert.Contains(accept.Marks, farewell.Unmarks);
            state.ElementsUsed.Add(farewell.Marks);
            Assert.False(Shown(farewell));
        }
        else
            Assert.All(rewards, gift =>
            {
                Assert.Contains(accept.Marks, gift.Unmarks);
                Assert.Equal(front, gift.TeleportsTo);
            });
        state.ElementsUsed.Remove(accept.Marks);
        state.MapId = front;
        Assert.False(Shown(invite));
    }
}
