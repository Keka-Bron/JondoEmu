using System.Linq;
using System.Threading.Tasks;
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
public sealed class SleepingBeastTests
{
    private const long Character = 8_900_172_449;
    private const long Temple = 183765002, Forest = 221119494, Prison = 221251586;

    [Fact]
    public async Task The_trial_can_be_deferred_and_the_cure_survives_reopening()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        NpcFights.Forget();
        MapManager.Initialize();
        Interactives.Initialize();
        InteractiveMessages.Load();
        InteractiveRegistry.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Temple);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(2448, 0, "", finished: true);
            log.Restore(2449, 3105, "18523,18524,18525", false);
            await Talk(Temple, 4298, 68234, 68233, 68232, 68231);
            Assert.False(log.ObjectiveDone(18526));
            await Talk(Temple, 4298);
            Assert.Contains(68235L, pipe.Session.State.LastNpcReplies);
            Assert.DoesNotContain(68234L, pipe.Session.State.LastNpcReplies);
            await Victory(Temple, 6927);
            Assert.True(log.ObjectiveDone(18526));
            Assert.Null(NpcFights.For(4298, Temple, 68235));
            await Talk(Temple, 6743, 68242, 68241, 68240, 68239, 68238, 68237, 68236);
            Assert.True(log.ObjectiveDone(18527));
            pipe.Session.State.MapId = Forest;
            Assert.Null(NpcFights.For(6687, Forest, 68246));
            await InteractiveActionHandler.UseAsync(pipe.Session, new Game.InteractiveUseRequest(
                Interactives.SkillInstanceOf(524395), 524395, null));
            Assert.True(log.ObjectiveDone(18528));
            Assert.NotNull(NpcFights.For(6687, Forest, 68246));
            await Victory(Forest, 6928);
            Assert.True(log.ObjectiveDone(18529));
            await Talk(Forest, 6687, 68251);
            Assert.DoesNotContain(68250L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(68248));
            Give(16460, 2);
            await Talk(Forest, 6687, 68251, 68250, 68249);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 16460));
            Assert.False(log.ObjectiveDone(18593));
            await Talk(Forest, 6687, 68302, 68301, 68300, 68299, 68298, 68297, 68296, 68295, 68294);
            Assert.True(log.ObjectiveDone(18593));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 16460));
            await Talk(221250562, 2217, 68005);
            Assert.Contains(68004L, pipe.Session.State.LastNpcReplies);
            pipe.Session.State.MapId = Prison;
            log.Restore(2449, 3105, "18523,18524,18525,18526,18527,18528,18529,18593,18530", false);
            Assert.DoesNotContain(Npcs.OnMap(Prison), n => n.NpcId == 6742);
            Give(7754, 1);
            await Talk(Prison, 6689, 68266, 68265, 68264, 68263);
            Assert.True(log.ObjectiveDone(18531));
            var kamas = pipe.Session.State.Kamas;
            await Talk(Prison, 6742, 68286, 68285, 68284, 68289, 68288, 68287);
            Assert.True(log.Finished(2449));
            Assert.Equal(kamas + 52776, pipe.Session.State.Kamas);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 7754));
            Assert.DoesNotContain(Npcs.OnMap(Prison), n => n.NpcId == 6742);

            void Give(int item, int count)
            {
                long uid = DatabaseManager.NextItemUid();
                Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, count, Equipment.Bag, ""));
                Equipment.Add(pipe.Session, uid, item, count, Equipment.Bag, "");
            }

            async Task Talk(long map, int npc, params int[] replies)
            {
                pipe.Session.State.MapId = map;
                var spawn = Assert.Single(Npcs.OnMap(map), n => n.NpcId == npc);
                await NpcHandler.InteractAsync(pipe.Session,
                    new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
                foreach (int reply in replies)
                {
                    Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                    await NpcHandler.ReplyAsync(pipe.Session, new(reply));
                }
            }

            async Task Victory(long map, params int[] monsters)
            {
                pipe.Session.State.MapId = map;
                var fight = new FightInstance(Character, map, 0);
                fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
                long id = -1;
                foreach (int monster in monsters)
                    fight.AddMonster(new Fighter { Id = id--, MonsterId = monster, GradeIndex = 0,
                        IsMonster = true, MaxHP = 100, CurrentHP = 0, Level = 200 });
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
            }
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            DELETE FROM CharacterQuests WHERE CharacterId=$c;
            DELETE FROM CharacterItems WHERE CharacterId=$c;
            DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;
            DELETE FROM CharacterElements WHERE CharacterId=$c;
            """;
        cmd.Parameters.AddWithValue("$c", Character);
        cmd.ExecuteNonQuery();
    }
}
