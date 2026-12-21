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
public sealed class CrocabuliaEggQuestTests
{
    private const long Character = 8_900_172_043;
    private const long Heights = 136052736, Tavern = 137367552, Quarter = 138674178, Passage = 135267841;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_interviews_gate_the_clue_and_both_reports_are_required(bool tavernFirst)
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        NpcFights.Forget();
        MapManager.Initialize();
        DungeonManager.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Heights);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(2043, 2695, "14548,14549,14551,14552,14553,14554", false);
            await Talk(Heights, 2454, 40900, 40899, 40898, 40897, 40896);
            Assert.True(log.ObjectiveDone(14555));
            Assert.Null(NpcFights.For(4783, Passage, 40926));
            if (tavernFirst) await Talk(Tavern, 4708, 40921, 40919);
            else await Talk(Quarter, 4707, 40913, 40911);
            pipe.Session.State.MapId = Passage;
            Assert.DoesNotContain(Npcs.OnMap(Passage), n => n.NpcId == 4783);
            Assert.Null(NpcFights.For(4783, Passage, 40926));
            if (tavernFirst) await Talk(Quarter, 4707, 40913, 40912);
            else await Talk(Tavern, 4708, 40921, 40920);
            pipe.Session.State.MapId = Passage;
            var hunters = Assert.IsType<NpcFights.Fight>(NpcFights.For(4783, Passage, 40926));
            Assert.Equal(new[] { 5642, 5642 }, hunters.Monsters.Select(m => m.Monster));
            await Victory(Passage, 5642, 5642);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 20716));
            Assert.Null(NpcFights.For(4783, Passage, 40926));
            if (tavernFirst) await ReportToSissipie();
            else await ReportToBlak();
            Assert.False(log.ObjectiveDone(14556));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 20716));
            if (tavernFirst) await ReportToBlak();
            else await ReportToSissipie();
            Assert.True(log.ObjectiveDone(14556));
            foreach (int item in new[] { 20689, 20690, 20714, 20715, 20716 })
                Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            await Talk(Heights, 2454, 40903, 40902, 40901);
            Assert.True(log.ObjectiveDone(14557));
            Assert.Null(NpcFights.For(2454, Heights, 40904));
            await Victory(137101312, 3726);
            Assert.True(log.ObjectiveDone(14558));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 20204));
            await Talk(Heights, 2454, 40906, tavernFirst ? 40905 : 40908);
            Assert.True(log.ObjectiveDone(14559));
            Assert.Equal(tavernFirst ? 0 : 1, Equipment.HowMany(pipe.Session, 20204));
            var ambush = Assert.IsType<NpcFights.Fight>(NpcFights.For(2454, Heights, tavernFirst ? 40904 : 40907));
            Assert.Equal(new[] { 5441, 5442, 5443, 5444 }, ambush.Monsters.Select(m => m.Monster));
            if (tavernFirst)
            {
                // Reopen the conversation after handing over the only chest.
                await Talk(Heights, 2454, 40909);
                Assert.Contains(40907L, pipe.Session.State.LastNpcReplies);
                Assert.DoesNotContain(40905L, pipe.Session.State.LastNpcReplies);
            }
            await Victory(Heights, 5441, 5442, 5443, 5444);
            Assert.True(log.ObjectiveDone(14560));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 20205));
            Assert.Null(NpcFights.For(2454, Heights, 40904));
            var kamas = pipe.Session.State.Kamas;
            // The Dark Court fight can also drop 15444. Measure only the hand-in.
            int skulls = Equipment.HowMany(pipe.Session, 15444);
            await Talk(122421248, 2205, 40878);
            Assert.True(log.Finished(2043));
            Assert.Equal(kamas + 105552, pipe.Session.State.Kamas);
            Assert.Equal(skulls + 3, Equipment.HowMany(pipe.Session, 15444));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 20205));

            Task ReportToSissipie() => Talk(Tavern, 4708, 40925, 40924, 40922);
            Task ReportToBlak() => Talk(Quarter, 4707, 40918, 40917, 40916, 40914);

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
