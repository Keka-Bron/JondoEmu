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
public sealed class KraloveReportQuestTests
{
    private const long Character = 8_900_170_918;
    private const long Sufokia = 90704898, Astrub = 188743687, BossRoom = 26740736;

    [Fact]
    public async Task The_Kralove_report_must_precede_Emmas_reward()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        MapManager.Initialize();
        DungeonManager.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Sufokia);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            Assert.False(log.CanStart(918, out _));
            log.Restore(917, QuestEngine.Book!.Of(917)!.Steps[0].Id, null, true);
            await Talk(1581, Sufokia);
            await Answer(19566);
            Assert.True(log.Active(918));
            await Talk(1581, Sufokia);
            Assert.DoesNotContain(19573L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(7990));
            pipe.Session.State.MapId = BossRoom;
            var fight = new FightInstance(Character, BossRoom, 0);
            fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
            fight.AddMonster(new Fighter { Id = -1, MonsterId = 423, GradeIndex = 0,
                IsMonster = true, MaxHP = 100, CurrentHP = 0, Level = 180 });
            Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
            Assert.True(log.ObjectiveDone(7989));
            await Talk(1577, Astrub);
            Assert.DoesNotContain(19556L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(7991));
            await Talk(1581, Sufokia);
            await Answer(19573);
            Assert.True(log.ObjectiveDone(7990));
            Assert.False(log.Finished(918));
            int ink = Equipment.HowMany(pipe.Session, 8812);
            await Talk(1577, Astrub);
            Assert.False(log.Finished(918));
            await Answer(19556);
            Assert.True(log.Finished(918));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 13192));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 13193));
            Assert.Equal(ink + 1, Equipment.HowMany(pipe.Session, 8812));
            await Talk(1577, Astrub);
            Assert.DoesNotContain(19556L, pipe.Session.State.LastNpcReplies);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 13192));

            async Task Talk(int npc, long map)
            {
                pipe.Session.State.MapId = map;
                var spawn = Assert.Single(Npcs.OnMap(map), n => n.NpcId == npc);
                await NpcHandler.InteractAsync(pipe.Session,
                    new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
            }

            async Task Answer(int reply)
            {
                Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(reply));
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
