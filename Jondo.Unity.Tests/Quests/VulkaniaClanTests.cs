using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class VulkaniaClanTests
{
    [Theory]
    [InlineData(934, 1607, 76284416, 11680, 13028, 11679, 13036, 13037)]
    [InlineData(935, 1606, 76286989, 11665, 13005, 11664, 13013, 13014)]
    public async Task Expert_tasks_require_fifteen_kills_and_five_of_each_sample(
        int clan, int npc, long map, int acceptLine, int accept, int reportLine, int crater, int forest)
    {
        long character = 8_900_929_000L + clan;
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        Clean(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, map);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = 151;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            async Task Reply(int line, int reply)
            {
                session.State.OpenDialogueNpcId = npc;
                session.State.OpenDialogueMapId = map;
                session.State.OpenDialogueMessage = session.State.LastNpcQuestion = line;
                session.State.LastNpcReplies = new long[] { reply };
                await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            }

            Assert.False(QuestEngine.MayTake(929));
            Assert.False(QuestEngine.MayTake(933));
            log.Restore(clan, 0, "", true);
            session.State.CharacterLevel = 150;
            Assert.False(QuestEngine.MayTake(929));
            Assert.False(QuestEngine.MayTake(933));
            session.State.CharacterLevel = 151;
            await Reply(acceptLine, accept);
            await Reply(acceptLine + 1, accept + (clan == 934 ? 2 : 3));
            Assert.True(log.Active(929));
            Assert.True(log.Active(933));
            Assert.True(log.ObjectiveDone(clan == 934 ? 5658 : 5657));
            Assert.True(log.ObjectiveDone(clan == 934 ? 8626 : 8625));

            var blood = Enumerable.Range(13309, 5).ToArray();
            foreach (int item in blood)
                Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, item, item == 13313 ? 4 : 6));
            long xp = session.State.Experience;
            int tokens = Equipment.HowMany(13218);
            await Reply(reportLine, forest);
            Assert.True(log.Active(933));
            Assert.Equal(6, Equipment.HowMany(13309));
            Assert.Equal(4, Equipment.HowMany(13313));
            Assert.Equal(xp, session.State.Experience);
            Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, 13313, 1));
            await Reply(reportLine, forest);
            Assert.True(log.Finished(933));
            Assert.All(blood, i => Assert.Equal(i == 13313 ? 0 : 1, Equipment.HowMany(i)));
            Assert.Equal(tokens + 1, Equipment.HowMany(13218));
            Assert.True(session.State.Experience > xp);
            Assert.True(QuestEngine.MayTake(933));

            async Task Win(int number)
            {
                var fight = new FightInstance(9_929_000 + number, 75762694);
                fight.AddPlayer(new Fighter { Id = character, TeamId = 0, MaxHP = 100, CurrentHP = 100 });
                for (int i = 0; i < number; i++)
                    fight.AddMonster(new Fighter { Id = -i - 1, TeamId = 1, IsMonster = true,
                        MonsterId = 3167, MaxHP = 1, CurrentHP = 0 });
                await QuestWatcher.FightEndedAsync(session, fight, true);
            }

            await Win(8);
            await Win(6);
            xp = session.State.Experience;
            await Reply(reportLine, crater);
            Assert.Equal(14, log.Run(929)!.Counted[5622]);
            Assert.True(log.Active(929));
            Assert.Equal(xp, session.State.Experience);
            await Win(1);
            Assert.True(log.ObjectiveDone(5622));
            await Reply(reportLine, crater);
            Assert.True(log.Finished(929));
            Assert.True(session.State.Experience > xp);
            Assert.True(QuestEngine.MayTake(929));
            xp = session.State.Experience;
            await Reply(reportLine, crater);
            Assert.Equal(xp, session.State.Experience);
            await Reply(acceptLine, accept);
            Assert.True(log.Active(929));
            Assert.False(log.ObjectiveDone(5622));
            Assert.Empty(log.Run(929)!.Counted);
        }
        finally { Clean(character); }
    }

    private static void Clean(long character)
    {
        foreach (int quest in FollowedQuests.Of(character)) FollowedQuests.Unfollow(character, quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }
}
