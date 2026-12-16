using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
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
            Assert.All(unimplemented, objective => Assert.Null(QuestEngine.Bindings.Of(objective.Id)));
            await OpenReport(pipe);
            Assert.DoesNotContain(54488L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.Finished(Quest));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Main_dans_la_main_can_resume_the_lemonade_handoff_without_spending_twice()
    {
        const int quest = 2200, step = 2857, priest = 5955, grandapan = 5796, lemonade = 23731;
        const int permission = 16979, wake = 16980, giveLemonade = 56987;
        const long prayerRoom = 211294208;

        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, prayerRoom);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(quest, step, "16974,16975,16976,16977,16978", false);

            await OpenNpc(pipe, prayerRoom, priest);
            Assert.DoesNotContain(56993L, pipe.Session.State.LastNpcReplies);
            Add(lemonade, 2);
            await OpenNpc(pipe, prayerRoom, priest);
            await Choose(pipe, 56993, 56992, 56991, 56989, 56988);
            Assert.True(log.ObjectiveDone(permission));
            Assert.Equal(2, Equipment.HowMany(lemonade));
            await NpcHandler.CloseAsync(pipe.Session);

            await OpenNpc(pipe, prayerRoom, grandapan);
            Assert.DoesNotContain(57369L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(wake));

            await OpenNpc(pipe, prayerRoom, priest);
            await Choose(pipe, giveLemonade);
            Assert.Equal(1, Equipment.HowMany(lemonade));
            await OpenNpc(pipe, prayerRoom, priest);
            Assert.DoesNotContain((long)giveLemonade, pipe.Session.State.LastNpcReplies);

            await OpenNpc(pipe, prayerRoom, grandapan);
            await Choose(pipe, 57369, 57375, 57378, 57374, 57373, 57372);
            Assert.True(log.ObjectiveDone(wake));
            Assert.Equal(1, Equipment.HowMany(lemonade));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Main_dans_la_main_keeps_the_two_ether_visits_separate()
    {
        const int quest = 2200, step = 2857, grandapan = 5570;
        const int firstVisit = 16974, secondVisit = 16978;
        const long ether = 207618048;

        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, ether);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;

            log.Restore(quest, step, "", false);
            await OpenNpc(pipe, ether, grandapan);
            await Choose(pipe, 56976, 56975, 56974);
            Assert.Equal(43601, pipe.Session.State.OpenDialogueMessage);
            Assert.False(log.ObjectiveDone(firstVisit));
            Assert.DoesNotContain(56979L, pipe.Session.State.LastNpcReplies);
            await Choose(pipe, 56973);
            Assert.True(log.ObjectiveDone(firstVisit));

            log.Restore(quest, step, "16974,16975,16976,16977", false);
            await OpenNpc(pipe, ether, grandapan);
            await Choose(pipe, 56980);
            Assert.Equal(43602, pipe.Session.State.OpenDialogueMessage);
            Assert.False(log.ObjectiveDone(secondVisit));
            await Choose(pipe, 56979);
            Assert.Equal(43603, pipe.Session.State.OpenDialogueMessage);
            await Choose(pipe, 56978);
            Assert.True(log.ObjectiveDone(secondVisit));
        }
        finally { Clean(); }
    }

    private static Task OpenReport(ClientPipe pipe) => OpenNpc(pipe, SurivitnaMap, 5561);

    private static async Task OpenNpc(ClientPipe pipe, long map, int npcId)
    {
        pipe.Session.State.MapId = map;
        var npc = Assert.Single(Npcs.OnMap(map), row => row.NpcId == npcId);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)npc.ContextualId));
    }

    private static async Task Choose(ClientPipe pipe, params int[] replies)
    {
        foreach (int reply in replies)
        {
            Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new Game.NpcDialogReplyRequest(reply));
        }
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
