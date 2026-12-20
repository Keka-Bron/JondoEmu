using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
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
        DungeonManager.Initialize();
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
                long room = first switch { 3142 => 74978817, 3293 => 74978819, 3294 => 74978821, _ => 74978823 };
                var fight = new FightInstance(9_731_001, room);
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

    [Theory]
    [InlineData(923, 9238, 74978817, 74979841, 3142, 3143, 12540, 4)]
    [InlineData(732, 12961, 74978819, 74979843, 3293, 3296, 12540, 1)]
    [InlineData(922, 12960, 74978821, 74979845, 3294, 3297, 13200, 4)]
    [InlineData(921, 12959, 74978823, 74979847, 3295, 3298, 13200, 1)]
    public async Task Malikila_rewards_the_matching_exit_and_shares_the_daily_reset(
        int quest, int reply, long room, long exit, int first, int second, int token, int quantity)
    {
        const long lobby = 74977795;
        long character = 8_900_920_000L + quest;
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        MapManager.Initialize();
        DungeonManager.Initialize();
        DungeonExitRooms.Load();
        Npcs.Initialize();
        Clean(character);
        var clock = QuestLog.Clock;
        bool forced = SeasonalEvents.ForcedOn.TryGetValue(SeasonalEvents.Vulkania, out bool original);
        try
        {
            SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = true;
            DateTime now = new(2026, 7, 15, 6, 59, 55);
            QuestLog.Clock = () => now;
            await using var pipe = await ClientPipe.OpenAsync(character, character, lobby);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            log.Restore(741, 0, "", true);
            int previous = quest == 923 ? 921 : 923;
            Assert.True(await QuestEngine.StartAsync(session, previous));
            session.State.OpenDialogueNpcId = 1468;
            session.State.OpenDialogueMapId = lobby;
            session.State.OpenDialogueMessage = session.State.LastNpcQuestion = 9094;
            session.State.LastNpcReplies = new long[] { reply };
            await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            Assert.True(log.Active(quest));
            Assert.False(log.Active(previous));
            Assert.False(log.Finished(previous));
            Assert.Equal(room, session.State.MapId);
            var dungeon = DungeonManager.OfRoom(room);
            Assert.NotNull(dungeon);
            Assert.Equal(new[] { first, second }, dungeon.Bosses);
            Assert.Equal(exit, DungeonHandler.AfterAWinIn(character, room).Map);
            Assert.Contains(13467L, DungeonHandler.ExitReplies(1468, exit));
            long xp = session.State.Experience;
            int before = Equipment.HowMany(token);
            var fight = new FightInstance(9_923_000 + quest, room);
            fight.AddPlayer(new Fighter { Id = character, TeamId = 0, MaxHP = 100, CurrentHP = 100 });
            foreach (int monster in new[] { first, second })
                fight.AddMonster(new Fighter { Id = -monster, TeamId = 1, MonsterId = monster,
                    IsMonster = true, MaxHP = 1, CurrentHP = 0 });
            await QuestWatcher.FightEndedAsync(session, fight, true);
            Assert.True(log.Active(quest));
            Assert.Equal(before, Equipment.HowMany(token));
            await QuestEngine.OnMapEnteredAsync(session, exit, 771);
            Assert.True(log.Finished(quest));
            Assert.Equal(before + quantity, Equipment.HowMany(token));
            Assert.True(session.State.Experience > xp);
            await QuestEngine.OnMapEnteredAsync(session, exit, 771);
            Assert.Equal(before + quantity, Equipment.HowMany(token));
            QuestEngine.LoadFrom(character);
            Assert.True(QuestEngine.Log!.Finished(quest));
            foreach (int other in new[] { 732, 921, 922, 923 })
                Assert.False(QuestEngine.MayTake(other));
            now = now.AddSeconds(5);
            foreach (int other in new[] { 732, 921, 922, 923 })
                Assert.True(QuestEngine.MayTake(other));
        }
        finally
        {
            QuestLog.Clock = clock;
            if (forced) SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = original;
            else SeasonalEvents.ForcedOn.TryRemove(SeasonalEvents.Vulkania, out _);
            Clean(character);
        }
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
