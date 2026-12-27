using System;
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
public class OrderOathTests
{
    private static readonly int[] Levels = { 50, 90, 130, 170, 190 };
    private static readonly int[] Oaths = { 25750, 25751, 25752, 65178, 65180, 65181 };

    [Theory]
    [InlineData(0, 433, 109, 120, 421, 1916)]
    [InlineData(1, 434, 111, 121, 423, 1917)]
    [InlineData(2, 435, 110, 122, 425, 1918)]
    [InlineData(3, 436, 112, 123, 422, 1919)]
    [InlineData(4, 437, 114, 124, 424, 1920)]
    [InlineData(5, 438, 113, 125, 426, 1921)]
    public void Each_promotion_requires_the_right_oath_and_character_level(int order, params int[] apprenticeships)
    {
        if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.AchievementsJson)) return;
        QuestEngine.Load();
        var catalogue = new AchievementCatalogue();
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        bool bonta = order < 3;
        state.CharacterId = 9_400_310_000 + order;
        state.MapId = bonta ? 219152384 : 216530944;
        int npc = bonta ? 2933 : 6401;
        var tree = NpcDialogues.For(npc, state.MapId)!;
        var hello = tree.Line(bonta ? 21452 : 48039)!;
        var enemy = NpcDialogues.For(bonta ? 6401 : 2933, bonta ? 216530944 : 219152384)!
            .Line(bonta ? 48039 : 21452)!;

        var facts = new Achievements.CharacterFacts();
        state.Achievements = new AchievementLog(catalogue, facts) { Owner = state.CharacterId };
        state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, facts.Scalar);
        DialogueChoice[] Visible(DialogueLine line) => line.Choices
            .Where(c => Oaths.Contains((int)c.Reply) && NpcHandler.SeLeOfrece(c)).ToArray();
        Alignments.Set(state.CharacterId, bonta ? Alignments.Bonta : Alignments.Brakmar, 0);
        try
        {
            for (int step = 0; step < 5; step++)
            {
                state.CharacterLevel = 200;
                Assert.Empty(Visible(hello));
                int quest = apprenticeships[step];
                state.Quests.Restore(quest, QuestEngine.Book!.Of(quest)!.Steps.First().Id, null, finished: true);
                state.CharacterLevel = Levels[step] - 1;
                Assert.Empty(Visible(hello));
                state.CharacterLevel++;
                Assert.Empty(Visible(enemy));

                int id = 1392 + step;
                Assert.False(state.Achievements.Holds(id));
                var oath = Assert.Single(Visible(hello));
                Assert.Equal(Oaths[order], oath.Reply);
                Assert.Equal((bonta ? 21457 : 48904) + order % 3, oath.Next);
                Assert.True(tree.Line(oath.Next)!.NamesTheCharacter);
                Assert.Equal(99000000 + id, oath.Marks);
                Assert.Contains(id, catalogue.WaitingOn("Ue", oath.Marks));
                state.ElementsUsed.Add(oath.Marks);
                Assert.True(state.Achievements.Check(id).Earned);
                Assert.False(state.Achievements.Check(id).Earned);
                Assert.True(state.Achievements.MarkClaimed(id));
                Assert.False(state.Achievements.MarkClaimed(id));
                Assert.Empty(Visible(hello));
            }
        }
        finally
        {
            Alignments.Set(state.CharacterId, Alignments.Neutral, 0);
        }
    }
}
