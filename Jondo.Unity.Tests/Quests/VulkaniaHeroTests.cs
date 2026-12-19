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
public sealed class VulkaniaHeroTests
{
    private const long Crater = 76285958;

    [Theory]
    [InlineData(3295, 3298, 924, 65)]
    [InlineData(3294, 3297, 924, 65)]
    [InlineData(3293, 3296, 731, 51)]
    [InlineData(3142, 3143, 731, 51)]
    public async Task Cortek_rewards_only_a_complete_pair_once(int first, int second, int quest, int emote)
    {
        Assert.True(File.Exists(Paths.WorldDb));
        long character = 8_900_731_000L + first;
        int other = quest == 731 ? 924 : 731;
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        Emotes.Load();
        Clean(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, Crater);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = 180;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            log.Restore(741, 0, "", true);
            session.State.OpenDialogueNpcId = 1467;
            session.State.OpenDialogueMapId = Crater;
            session.State.OpenDialogueMessage = session.State.LastNpcQuestion = 9032;
            session.State.LastNpcReplies = new long[] { 9165 };
            await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(9165));
            Assert.True(log.Active(731));
            Assert.True(log.Active(924));

            async Task Fight(bool won, params int[] monsters)
            {
                var fight = new FightInstance(9_731_001, Crater);
                fight.AddPlayer(new Fighter { Id = character, TeamId = 0, MaxHP = 100, CurrentHP = won ? 100 : 0 });
                long id = -1;
                foreach (int monster in monsters)
                    fight.AddMonster(new Fighter { Id = id--, TeamId = 1, MonsterId = monster,
                        IsMonster = true, MaxHP = 1, CurrentHP = won ? 0 : 1 });
                await QuestWatcher.FightEndedAsync(session, fight, won);
            }

            long xp = session.State.Experience;
            await Fight(false, first, second);
            await Fight(true, first);
            await Fight(true, second);
            await Fight(true, 3293, 3143);
            await Fight(true, 3294, 3298);
            Assert.True(log.Active(731));
            Assert.True(log.Active(924));
            Assert.Equal(xp, session.State.Experience);
            Assert.DoesNotContain(emote, DatabaseManager.LoadEmotes(character));

            await Fight(true, second, first);
            Assert.True(log.Finished(quest));
            Assert.True(log.Active(other));
            Assert.Contains(emote, DatabaseManager.LoadEmotes(character));
            Assert.DoesNotContain(emote == 51 ? 65 : 51, DatabaseManager.LoadEmotes(character));
            Assert.True(session.State.Experience > xp);
            long paid = session.State.Experience;
            QuestEngine.LoadFrom(character);
            Assert.True(QuestEngine.Log!.Finished(quest));
            await Fight(true, first, second);
            Assert.Equal(paid, session.State.Experience);
        }
        finally { Clean(character); }
    }

    private static void Clean(long character)
    {
        foreach (int quest in FollowedQuests.Of(character)) FollowedQuests.Unfollow(character, quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterEmotes WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }
}
