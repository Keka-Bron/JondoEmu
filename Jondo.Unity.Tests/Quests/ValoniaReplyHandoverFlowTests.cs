using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[CollectionDefinition("ValoniaReplyHandover", DisableParallelization = true)]
public sealed class ValoniaReplyHandoverCollection { }

/// <summary>Actual NPC handler regression: direct completes used to bypass Reply spending.</summary>
[Collection("ValoniaReplyHandover")]
public sealed class ValoniaReplyHandoverFlowTests
{
    [Theory]
    [InlineData(0, 2473, 6878, 223216143L, 51611L, 69270, 18725, 27643, 10, 9)]
    [InlineData(1, 2473, 6878, 223216143L, 51611L, 69270, 18725, 27643, 10, 10)]
    [InlineData(2, 2473, 6878, 223216143L, 51611L, 69270, 18725, 27643, 10, 11)]
    [InlineData(3, 2473, 6878, 223216143L, 51613L, 69270, 18725, 27643, 10, 9)]
    [InlineData(4, 2473, 6878, 223216143L, 51613L, 69270, 18725, 27643, 10, 10)]
    [InlineData(5, 2473, 6878, 223216143L, 51613L, 69270, 18725, 27643, 10, 11)]
    [InlineData(6, 2474, 6849, 227279874L, 51737L, 69437, 18758, 27619, 1, 0)]
    [InlineData(7, 2474, 6849, 227279874L, 51737L, 69437, 18758, 27619, 1, 1)]
    [InlineData(8, 2474, 6849, 227279874L, 51737L, 69437, 18758, 27619, 1, 2)]
    [InlineData(9, 2474, 6803, 223348994L, 51223L, 69390, 18749, 27620, 20, 19)]
    [InlineData(10, 2474, 6803, 223348994L, 51223L, 69390, 18749, 27620, 20, 20)]
    [InlineData(11, 2474, 6803, 223348994L, 51223L, 69390, 18749, 27620, 20, 21)]
    public async Task Actual_npc_reply_requires_spends_once_and_preserves_surplus(
        int scenario, int quest, int npc, long map, long line, int reply, int objective,
        int item, int required, int carried)
    {
        long character = 8_900_247_300 + scenario;
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables(); Clean(character);
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); MapManager.Initialize(); DungeonManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(character, character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            var step = Assert.Single(QuestEngine.Book!.Of(quest)!.Steps);
            var preceding = step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id).ToArray();
            Assert.Contains(step.Objectives, o => o.Id == objective);
            log.Restore(quest - 1, 0, "", true);
            log.Restore(quest, step.Id, string.Join(",", preceding), false);
            if (carried > 0) Assert.True(await QuestFollowers.GiveAsync(p.ToClient, item, carried));
            Assert.Equal(carried, Equipment.HowMany(p.Session, item));
            var authored = NpcDialogues.For(npc, map)!.Line(line)!.Choice(reply);
            Assert.NotNull(authored);
            // The fixture chooses a real authored line; the production NPC handler owns the action.
            SetDialogue(p.Session, npc, map, line, reply);
            long xp = p.Session.State.Experience, kamas = p.Session.State.Kamas;
            await NpcHandler.ReplyAsync(p.Session, new Game.NpcDialogReplyRequest(reply));
            bool enough = carried >= required;
            Assert.Equal(enough, log.ObjectiveDone(objective));
            Assert.Equal(enough ? carried - required : carried, Equipment.HowMany(p.Session, item));
            Assert.False(log.Finished(quest));
            Assert.Equal(xp, p.Session.State.Experience); Assert.Equal(kamas, p.Session.State.Kamas);
            Assert.All(preceding, o => Assert.True(log.ObjectiveDone(o)));
            if (enough)
            {
                int after = Equipment.HowMany(p.Session, item);
                SetDialogue(p.Session, npc, map, line, reply);
                await NpcHandler.ReplyAsync(p.Session, new Game.NpcDialogReplyRequest(reply));
                Assert.Equal(after, Equipment.HowMany(p.Session, item));
                Assert.True(log.ObjectiveDone(objective));
            }
        }
        finally { Clean(character); }
    }

    private static void SetDialogue(GameSession session, int npc, long map, long line, int reply)
    {
        session.State.OpenDialogueNpcId = npc; session.State.OpenDialogueMapId = map;
        session.State.OpenDialogueMessage = line; session.State.LastNpcQuestion = line;
        session.State.LastNpcReplies = new long[] { reply };
    }

    private static void Clean(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", character); command.ExecuteNonQuery();
    }
}
