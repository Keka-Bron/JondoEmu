using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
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

namespace Jondo.Unity.Tests.Content;

/// <summary>A continuing prize dialogue must persist its purse as well as its one-time mark.</summary>
[Collection("NpcDialogueFees")]
public sealed class DialoguePayoutPersistenceTests
{
    private const int Buck = 3589;
    private const long Sabloon = 173938178, WinningQuestion = 26015;
    private const long InitialKamas = 10000, Payout = 2000;

    [Fact]
    public async Task Buck_prize_is_durable_before_the_next_answer_and_reopening_does_not_pay_twice()
    {
        // This published contract belongs to quest 1817; the generic engine path also
        // serves later prizes without requiring unpublished quest content in this test.
        const int quest = 1817, pendingObjective = 11909, winningReply = 31204,
                  resumeQuestion = 26020, mark = -1817001;
        Assert.True(File.Exists(Paths.WorldDb), "A real test database is required for the persistence regression.");
        long character = 8_906_170_000L + quest;
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        Clean(character);
        Seed(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, Sabloon, "BuckPayoutFixture");
            var owner = pipe.Session;
            using var context = SessionContext.Push(owner);
            owner.State.CharacterLevel = 200;
            owner.State.Kamas = InitialKamas;
            var nativeQuest = QuestEngine.Book!.Of(quest);
            Assert.NotNull(nativeQuest);
            var step = Assert.Single(nativeQuest!.Steps);
            string preceding = string.Join(",", step.Objectives.TakeWhile(o => o.Id != pendingObjective).Select(o => o.Id));
            Assert.NotEmpty(preceding);
            var log = new QuestLog(QuestEngine.Book!, () => owner.State.CharacterLevel, () => owner.State.MapId);
            log.Restore(quest, step.Id, preceding, false);
            owner.State.Quests = log;
            Assert.False(log.ObjectiveDone(pendingObjective));
            owner.State.OpenDialogueNpcId = Buck;
            owner.State.OpenDialogueMapId = Sabloon;
            owner.State.OpenDialogueMessage = WinningQuestion;
            owner.State.LastNpcQuestion = WinningQuestion;
            owner.State.LastNpcReplies = new long[] { winningReply };

            var choice = NpcDialogues.For(Buck, Sabloon)!.Line(WinningQuestion)!.Choice(winningReply);
            Assert.NotNull(choice);
            Assert.Equal(Payout, choice!.GivesKamas);
            Assert.Equal(mark, choice.Marks);
            Assert.Equal(mark, choice.BeforeElement);
            Assert.Equal(resumeQuestion, choice.Next);

            await NpcHandler.ReplyAsync(owner, new Game.NpcDialogReplyRequest(winningReply));
            Assert.Equal(InitialKamas + Payout, owner.State.Kamas);
            Assert.Contains(mark, owner.State.ElementsUsed);
            Assert.Equal(resumeQuestion, owner.State.OpenDialogueMessage);
            Assert.False(log.ObjectiveDone(pendingObjective)); // Prize precedes the service answer.
            Assert.Equal(ConnectionProtocol.BuildKamas(InitialKamas + Payout), await pipe.Next(Op.Ivf));
            await pipe.Next(Op.Lqn);
            await pipe.Next("ios");

            // Independent SQLite connection while the dialogue is STILL OPEN. No travel,
            // terminal answer, session teardown, test-side Save or character reload can mask the bug.
            Assert.Equal(1, PersistedMarkCount(character, mark));
            Assert.Equal(InitialKamas + Payout, PersistedKamas(character));

            await NpcHandler.CloseAsync(owner);
            await pipe.Next("kld");
            var spawn = Assert.Single(Npcs.Of(Sabloon), n => n.NpcId == Buck);
            await NpcHandler.InteractAsync(owner,
                new Game.NpcGenericActionRequest(Npcs.Talk, Sabloon, checked((int)spawn.ContextualId)));
            await pipe.Next("ioc");
            await pipe.Next("ios");
            Assert.Equal(resumeQuestion, owner.State.OpenDialogueMessage);
            Assert.DoesNotContain((long)winningReply, owner.State.LastNpcReplies);
            Assert.Equal(InitialKamas + Payout, PersistedKamas(character));

            // Even a stale winning answer cannot evade the durable one-time mark.
            owner.State.OpenDialogueMessage = WinningQuestion;
            owner.State.LastNpcQuestion = WinningQuestion;
            owner.State.LastNpcReplies = new long[] { winningReply };
            await NpcHandler.ReplyAsync(owner, new Game.NpcDialogReplyRequest(winningReply));
            await pipe.Next("kld");
            Assert.Equal(InitialKamas + Payout, owner.State.Kamas);
            Assert.Equal(InitialKamas + Payout, PersistedKamas(character));
            Assert.Equal(1, PersistedMarkCount(character, mark));
            Assert.False(log.ObjectiveDone(pendingObjective));
            await pipe.Quiet();
        }
        finally { Clean(character); }
    }

    private static long PersistedKamas(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Kamas FROM Characters WHERE Id=$c;";
        command.Parameters.AddWithValue("$c", character);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static long PersistedMarkCount(long character, int mark)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM CharacterElements WHERE CharacterId=$c AND ElementId=$e;";
        command.Parameters.AddWithValue("$c", character);
        command.Parameters.AddWithValue("$e", mark);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void Seed(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText =
            "INSERT INTO Characters(Id,AccountId,Name,Breed,Sex,Level,MapId,CellId,Kamas,Experience) " +
            "VALUES($c,$c,'BuckPayoutFixture',1,0,200,$m,300,$k,0);";
        command.Parameters.AddWithValue("$c", character);
        command.Parameters.AddWithValue("$m", Sabloon);
        command.Parameters.AddWithValue("$k", InitialKamas);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static void Clean(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText =
            "DELETE FROM CharacterElements WHERE CharacterId=$c;" +
            "DELETE FROM CharacterQuests WHERE CharacterId=$c;" +
            "DELETE FROM CharacterItems WHERE CharacterId=$c;" +
            "DELETE FROM Characters WHERE Id=$c;";
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }
}
