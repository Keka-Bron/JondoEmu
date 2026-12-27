using System.Linq;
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
public class DofusAudienceTests
{
    [Theory]
    [InlineData(1656, 1650, 1654)]
    [InlineData(1656, 1654, 1650)]
    [InlineData(7761, 5222, 7760)]
    [InlineData(7761, 7760, 5222)]
    public void Neither_the_prerequisites_nor_the_first_reply_grant_the_Dofus(int id, int first, int second)
    {
        QuestEngine.Load();
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        bool forge = id == 1656;
        state.CharacterId = 9_460_100_000 + id;
        state.CharacterLevel = 200;
        state.MapId = forge ? 173015560 : 147850754;
        var catalogue = new AchievementCatalogue();
        var facts = new Achievements.CharacterFacts();
        var log = state.Achievements = new AchievementLog(catalogue, facts) { Owner = state.CharacterId };
        state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, facts.Scalar);
        var origin = NpcDialogues.For(forge ? 3923 : 2854, state.MapId)!;
        var start = forge ? origin.Line(27640)!.Choice(36474)! : origin.Line(54221)!.Choice(72681)!;
        var destination = forge ? origin : NpcDialogues.For(2854, 224921604)!;
        int[] lines = forge ? new[] { 30289, 30290, 30291 } : new[] { 54189, 54190, 54191, 54192 };
        var replies = lines.Select(n => Assert.Single(destination.Line(n)!.Choices)).ToArray();
        void Finish(int quest) => state.Quests.Restore(quest, QuestEngine.Book!.Of(quest)!.Steps.Last().Id,
            null, finished: true);
        if (!forge) Finish(2489);
        log.Restore(first, claimed: true);
        Assert.False(NpcHandler.SeLeOfrece(start));
        Assert.False(NpcHandler.SeLeOfrece(replies.Last()));
        log.Restore(second, claimed: true);
        Assert.True(NpcHandler.SeLeOfrece(start));
        Assert.False(log.Check(id).Earned);
        if (!forge)
        {
            Assert.True(state.Quests.ObjectiveDone(18983));
            Assert.Equal(224921604, start.TeleportsTo);
            Assert.All(replies, r => Assert.False(NpcHandler.SeLeOfrece(r)));
            state.ElementsUsed.Add(start.Marks);
            state.MapId = start.TeleportsTo;
            Assert.Contains(start.Marks, replies.Last().Unmarks);
            Assert.Equal(147850754, replies.Last().TeleportsTo);
        }
        else
        {
            Assert.Equal(0, start.Marks);
            Assert.Equal(lines[0], start.Next);
        }
        for (int i = 0; i < replies.Length; i++)
        {
            Assert.True(NpcHandler.SeLeOfrece(replies[i]));
            Assert.Equal(0, replies[i].Gives);
            if (i == replies.Length - 1) break;
            Assert.Equal(lines[i + 1], replies[i].Next);
            Assert.Equal(0, replies[i].Marks);
        }
        Assert.False(log.Check(id).Earned);
        var gift = replies.Last();
        Assert.Equal(99000000 + id, gift.Marks);
        Assert.Contains(id, catalogue.WaitingOn("Ue", gift.Marks));
        state.ElementsUsed.Add(gift.Marks);
        Assert.True(log.Check(id).Earned);
        Assert.False(log.Check(id).Earned);
        Assert.True(log.MarkClaimed(id));
        Assert.False(log.MarkClaimed(id));
        Assert.False(NpcHandler.SeLeOfrece(start));
        Assert.All(replies, r => Assert.False(NpcHandler.SeLeOfrece(r)));
    }

    [Fact]
    public void Having_a_pine_cone_is_no_substitute_for_finishing_Flovoraison()
    {
        QuestEngine.Load();
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_107_762;
        state.CharacterLevel = 200;
        state.MapId = 147850754;
        var facts = new Achievements.CharacterFacts();
        state.Achievements = new AchievementLog(new AchievementCatalogue(), facts);
        state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, facts.Scalar);
        foreach (int id in new[] { 5222, 7760 }) state.Achievements.Restore(id, claimed: true);
        state.EquipmentItems[1] = new Equipment.Item { Uid = 1, Template = 27803, Quantity = 1, Position = Equipment.Bag };
        Assert.False(NpcHandler.SeLeOfrece(NpcDialogues.For(2854, state.MapId)!.Line(54221)!.Choice(72681)!));
    }
}
