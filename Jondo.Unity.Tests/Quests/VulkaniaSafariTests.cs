using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class VulkaniaSafariTests
{
    private const long NevarkMap = 76288008;
    private const int Nevark = 1458;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_last_safari_takes_shards_only_for_the_bonus(bool bonus, bool oldSave)
    {
        long character = 8_900_740_000L + (bonus ? 1 : oldSave ? 2 : 0);
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        Clean(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, NevarkMap);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = 180;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            log.Restore(742, 0, "", true);
            async Task Reply(int line, int reply)
            {
                session.State.OpenDialogueNpcId = Nevark;
                session.State.OpenDialogueMapId = NevarkMap;
                session.State.OpenDialogueMessage = session.State.LastNpcQuestion = line;
                session.State.LastNpcReplies = new long[] { reply };
                await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            }

            void Stone(params int[] monsters)
            {
                var souls = monsters.Select(m => new Equipment.ItemEffect(SoulCapture.SoulEffect, m, 1, 0)).ToArray();
                Assert.NotNull(Equipment.Create(session, SoulCapture.ArchmonsterStone, 1, souls));
            }

            await Reply(9266, 9177);
            Assert.False(log.Active(740));
            log.Restore(739, 0, "", true);
            await Reply(9266, 9177);
            Assert.True(log.Active(740));
            long xp = session.State.Experience;
            long kamas = session.State.Kamas;
            if (oldSave)
            {
                // Older versions left the journal open with all five souls already taken.
                Stone(3193, 3194, 3195, 3196, 3197);
                foreach (int id in Enumerable.Range(4794, 5))
                    Assert.True(await QuestEngine.CompleteByReplyAsync(session, 740, id));
            }
            else
            {
                foreach (int shard in Enumerable.Range(12560, 19))
                    Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, shard, 1));
                if (bonus) Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, 12579, 1));
                Stone(3197, 3193);
                await Reply(9270, 10064);
                Assert.Equal(1, Equipment.HowMany(session, 12560));
                Assert.False(log.ObjectiveDone(4794));
                await Reply(9270, 9511);
                Assert.True(log.ObjectiveDone(4798));
                Assert.True(log.ObjectiveDone(4794));
                Assert.False(log.ObjectiveDone(4795));
                Assert.False(log.ObjectiveDone(4799));
                Stone(3194, 3196, 3195);
                if (!bonus)
                {
                    await Reply(9270, 10064);
                    Assert.False(log.ObjectiveDone(4795));
                }
            }

            Assert.True(log.Active(740));
            Assert.Equal(xp, session.State.Experience);
            await Reply(9270, bonus ? 10064 : 9511);
            Assert.True(log.Finished(740));
            Assert.True(session.State.Experience > xp);
            Assert.True(session.State.Kamas > kamas);
            Assert.Equal(0, Equipment.HowMany(session, SoulCapture.ArchmonsterStone));
            foreach (int shard in Enumerable.Range(12560, 19))
                Assert.Equal(bonus || oldSave ? 0 : 1, Equipment.HowMany(session, shard));
            Assert.Equal(0, Equipment.HowMany(session, 12579));
            long paid = session.State.Experience;
            await Reply(9270, 10064);
            Assert.Equal(paid, session.State.Experience);
            Assert.Equal(bonus ? 5 : 0, Equipment.HowMany(session, 9690));
            Assert.Equal(bonus ? 1 : 0, Equipment.HowMany(session, 1557));
            Assert.Equal(bonus ? 1 : 0, Equipment.HowMany(session, 1558));
            QuestEngine.LoadFrom(character);
            Assert.True(QuestEngine.Log!.Finished(740));
        }
        finally { Clean(character); }
    }

    [Theory]
    [InlineData(737, 9267, 82804, 9261, 9508, 9262, 9175, 3178, 183, 1059581, 13920)]
    [InlineData(738, 9262, 9175, 9268, 9509, 9263, 9176, 3183, 183, 5323499, 47920)]
    [InlineData(739, 9263, 9176, 9269, 9510, 9266, 9177, 3188, 184, 9667007, 101920)]
    public async Task Partial_souls_never_open_the_next_tier(int quest, int offer, int accept,
        int report, int handOver, int nextLine, int nextReply, int firstMonster, int level, long xp, long kamas)
    {
        long character = 8_900_738_000L + quest;
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        Clean(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, NevarkMap);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = level;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            log.Restore(742, 0, "", true);
            for (int previous = 737; previous < quest; previous++)
                log.Restore(previous, 0, "", true);
            async Task Reply(int line, int reply)
            {
                session.State.OpenDialogueNpcId = Nevark;
                session.State.OpenDialogueMapId = NevarkMap;
                session.State.OpenDialogueMessage = session.State.LastNpcQuestion = line;
                session.State.LastNpcReplies = new long[] { reply };
                await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            }

            void Stone(int monster) => Assert.NotNull(Equipment.Create(session, SoulCapture.ArchmonsterStone, 1,
                new[] { new Equipment.ItemEffect(SoulCapture.SoulEffect, monster, 1, 0) }));

            await Reply(offer, accept);
            Assert.True(log.Active(quest));
            long before = session.State.Experience, wallet = session.State.Kamas;
            Stone(firstMonster + 4);
            Stone(firstMonster);
            await Reply(report, handOver);
            Assert.Equal(0, Equipment.HowMany(session, SoulCapture.ArchmonsterStone));
            Assert.Equal(2, log.Run(quest)!.Done.Count);
            await Reply(nextLine, nextReply);
            Assert.False(log.Active(quest + 1));
            Assert.Equal(before, session.State.Experience);
            Assert.Equal(wallet, session.State.Kamas);
            for (int offset = 1; offset <= 3; offset++) Stone(firstMonster + offset);
            await Reply(report, handOver);
            Assert.True(log.Finished(quest));
            Assert.Equal(0, Equipment.HowMany(session, SoulCapture.ArchmonsterStone));
            Assert.Equal(before + xp, session.State.Experience);
            Assert.Equal(wallet + kamas, session.State.Kamas);
            await Reply(nextLine, nextReply);
            Assert.True(log.Active(quest + 1));
        }
        finally { Clean(character); }
    }

    private static void Clean(long character)
    {
        foreach (int quest in FollowedQuests.Of(character)) FollowedQuests.Unfollow(character, quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterEmotes WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }
}
