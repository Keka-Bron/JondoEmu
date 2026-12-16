using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class PandalaFieldworkTests
{
    private const int Quest = 2157, Step = 2813, Reports = 16651, Notebook = 23317;
    private const long Character = 8_900_215_710, SurivitnaMap = 207619072;
    private static readonly int[] Earlier = [16630, 16631, 16632, 16633, 16634, 16636, 16639, 16645];

    [Fact]
    public async Task Unsupported_spirits_leave_the_report_pending()
    {
        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, SurivitnaMap);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, string.Join(",", Earlier), false);
            Add(Notebook, 1);

            var unimplemented = QuestEngine.Book!.Step(Step)!.Objectives
                .Where(objective => objective.Id != Reports && !Earlier.Contains(objective.Id))
                .ToArray();
            Assert.Equal(14, unimplemented.Length);
            Assert.All(unimplemented, objective => Assert.False(log.ObjectiveDone(objective.Id)));
            Assert.DoesNotContain(unimplemented, objective =>
                QuestEngine.Bindings.Of(objective.Id) is QuestBinding { FieldNote.Length: > 0 });
            Assert.False(await QuestEngine.ReadPandalaFieldNotesAsync(pipe.Session));
            await OpenReport(pipe);
            Assert.DoesNotContain(54488L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.Finished(Quest));
        }
        finally { Clean(); }
    }

    private static async Task OpenReport(ClientPipe pipe)
    {
        pipe.Session.State.MapId = SurivitnaMap;
        var npc = Assert.Single(Npcs.OnMap(SurivitnaMap), row => row.NpcId == 5561);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, SurivitnaMap, (int)npc.ContextualId));
    }

    private static void Add(int item, int count)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, count, Equipment.Bag, ""));
        Equipment.Add(uid, item, count, Equipment.Bag, "");
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", Character);
        command.ExecuteNonQuery();
    }
}
