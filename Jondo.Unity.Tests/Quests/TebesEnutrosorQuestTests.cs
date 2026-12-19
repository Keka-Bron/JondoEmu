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
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class TebesEnutrosorQuestTests
    {
        private const long Character = 8_900_102_612;
        private const long Bank = 129499136, Outpost = 131597312, Retreat = 131862017, Mine = 131859969, Throne = 129502208;

        private static void Prepare()
        {
            Assert.True(File.Exists(Paths.WorldDb));
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            DatabaseManager.EnsureProgressionTables();
            Npcs.Initialize();
            Clean();
        }

        [Fact]
        public async Task Maximilio_to_Richard_through_the_two_royal_guards()
        {
            Prepare();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Outpost);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                var prerequisite = QuestEngine.Book!.Of(1500)!;
                log.Restore(1500, prerequisite.Steps.Last().Id, null, true);
                await Reply(pipe, 2342, Outpost, 17898, 21450);
                Assert.True(log.Active(1492));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 15286));
                pipe.Session.State.MapId = Bank;
                Assert.Null(NpcFights.For(2363, Bank, 21330));
                await Reply(pipe, 2363, Bank, 17799, 21332);
                Assert.True(log.ObjectiveDone(8389));
                var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(2363, Bank, 21330));
                Assert.Equal(2, fight.Monsters.Count(m => m.Monster == 3672));
                await Win(pipe, Bank, 3672);
                Assert.False(log.ObjectiveDone(8390)); // two guards, in one fight
                await Win(pipe, Bank, 3672, 3672);
                Assert.True(log.ObjectiveDone(8390));
                await Reply(pipe, 2363, Bank, 17801, 21335);
                Assert.True(log.ObjectiveDone(8391));
                pipe.Session.State.MapId = Retreat;
                await QuestEngine.OnMapEnteredAsync(pipe.Session, Retreat, 822);
                Assert.True(log.ObjectiveDone(8392));
                await Reply(pipe, 2364, Retreat, 17807, 21343);
                Assert.True(log.Finished(1492));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, 15286));
                await Reply(pipe, 2364, Retreat, 17809, 21340);
                Assert.True(log.Active(1493));
            }
            finally { Clean(); }
        }

        [Fact]
        public async Task Bandit_investigation_uses_first_duel_then_three_robbers_and_watch()
        {
            Prepare();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Outpost);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                log.Restore(1493, 2113, null, false);
                var first = Assert.IsType<NpcFights.Fight>(NpcFights.For(2368, Outpost, 21372));
                Assert.Equal(3720, Assert.Single(first.Monsters).Monster);
                await Win(pipe, Outpost, 3720);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 15334));
                Assert.False(log.ObjectiveDone(8394));
                await Reply(pipe, 2368, Outpost, 17831, 21371);
                Assert.True(log.ObjectiveDone(8394));
                pipe.Session.State.MapId = Mine;
                await QuestEngine.OnMapEnteredAsync(pipe.Session, Mine, 822);
                Assert.True(log.ObjectiveDone(8395));
                Assert.Null(NpcFights.For(2366, Mine, 21390));
                await Reply(pipe, 2368, Mine, 17839, 21385);
                await Reply(pipe, 2367, Mine, 17843, 21391);
                await Reply(pipe, 2366, Mine, 17842, 21389);
                Assert.True(log.ObjectiveDone(8396));
                Assert.True(log.ObjectiveDone(8397));
                Assert.True(log.ObjectiveDone(8398));
                var second = Assert.IsType<NpcFights.Fight>(NpcFights.For(2366, Mine, 21390));
                Assert.Equal(new[]{3673, 3675, 3703}, second.Monsters.Select(m => m.Monster).OrderBy(m => m));
                await Win(pipe, Mine, 3703, 3675, 3673);
                Assert.True(log.ObjectiveDone(8399));
                Assert.True(log.ObjectiveDone(8400));
                Assert.True(log.ObjectiveDone(8401));
                Assert.Contains(Npcs.OnMap(Mine), n => n.NpcId == 2413);
                // The preceding paid dialogue is represented by its final reply here.
                await Reply(pipe, 2413, Mine, 17605, 21087);
                Assert.True(log.ObjectiveDone(8402));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 15288));
                await Reply(pipe, 2364, Bank, 17812, 21412);
                Assert.True(log.Finished(1493));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, 15288));
            }
            finally { Clean(); }
        }

        [Fact]
        public async Task Counterfeit_kamas_five_barrels_any_order_and_Nidas_handover()
        {
            Prepare();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Bank);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                log.Restore(1493, 2113, null, true);
                await Reply(pipe, 2364, Bank, 17873, 21409);
                Assert.True(log.Active(1494));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 15289));
                foreach (var (map, element, objective) in new (long,int,int)[]{
                    (128975874,485018,8407),(130547712,485017,8406),
                    (129368579,485015,8404),(130285568,485016,8405)})
                {
                    pipe.Session.State.MapId = map;
                    Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, element));
                    Assert.True(log.ObjectiveDone(objective));
                    Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, element));
                }
                pipe.Session.State.MapId = 129761538;
                var fight = Assert.IsType<NpcFights.Fight>(NpcFights.ForElement(129761538,485019,_=>false));
                Assert.Equal(new[]{3676,3677,3678}, fight.Monsters.Select(m=>m.Monster).OrderBy(m=>m));
                await Win(pipe, 129761538,3676,3677,3678);
                Assert.True(log.ObjectiveDone(8408));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, 15290));
                await Reply(pipe,2364,Bank,17812,21419);
                Assert.True(log.Finished(1494));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, 15290));
                await Reply(pipe,2364,Bank,17879,21420);
                Assert.True(log.Active(1495));
                Add(15292);
                pipe.Session.State.MapId = 129500160;
                await QuestEngine.OnGatheredAsync(pipe.Session,15292,129500160);
                Assert.True(log.ObjectiveDone(8410));
                await Reply(pipe,2364,Bank,17812,21424);
                Assert.True(log.Finished(1495));
                Assert.Equal(0,Equipment.HowMany(pipe.Session, 15292));
            }
            finally { Clean(); }
        }

        [Fact]
        public async Task Royal_audience_investigations_and_final_report()
        {
            Prepare();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Bank);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                log.Restore(1495,2115,null,true);
                await Reply(pipe,2364,Bank,17882,21426);
                Assert.True(log.Active(1496));
                Assert.Equal(1,Equipment.HowMany(pipe.Session, 15293));
                // Validate the seal handover without making the socket fixture perform a world transfer.
                Assert.True(await QuestEngine.CompleteByReplyAsync(pipe.Session,1496,8412));
                Assert.Equal(1,Equipment.HowMany(pipe.Session, 15293));
                await Reply(pipe,2369,Throne,17892,21442);
                Assert.True(log.ObjectiveDone(8413));
                await Reply(pipe,2373,129238530,17907,21465);
                await Reply(pipe,2372,129762306,17903,21459);
                await Reply(pipe,2370,128975874,17928,21494);
                pipe.Session.State.MapId=129368578;
                Assert.NotNull(NpcFights.For(2371,129368578,21488));
                await Win(pipe,129368578,3681);
                Assert.True(log.ObjectiveDone(8415));
                await Reply(pipe,2369,Throne,17891,21447);
                Assert.True(log.ObjectiveDone(8418));
                await Reply(pipe,2342,Outpost,17478,21455);
                Assert.True(log.Finished(1496));
            }
            finally { Clean(); }
        }

        private static async Task Reply(ClientPipe pipe,int npc,long map,long message,long reply)
        {
            pipe.Session.State.MapId=map;
            pipe.Session.State.OpenDialogueNpcId=npc;
            pipe.Session.State.OpenDialogueMapId=map;
            pipe.Session.State.OpenDialogueMessage=message;
            await NpcHandler.ReplyAsync(pipe.Session,new(checked((int)reply)));
        }

        private static async Task Win(ClientPipe pipe,long map,params int[] monsters)
        {
            pipe.Session.State.MapId=map;
            var fight=new FightInstance(Character,map,0);
            fight.AddPlayer(new Fighter {Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
            long id=-1;
            foreach(int monster in monsters)
                fight.AddMonster(new Fighter{Id=id--,MonsterId=monster,GradeIndex=0,IsMonster=true,MaxHP=100,CurrentHP=0,Level=200});
            Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient,fight));
        }

        private static void Add(int template)
        {
            long uid=DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid,Character,template,1,Equipment.Bag,""));
            Equipment.Add(SessionContext.Current, uid,template,1,Equipment.Bag,"");
        }

        private static void Clean()
        {
            using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command=db.CreateCommand();
            command.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
            command.Parameters.AddWithValue("$c",Character);
            command.ExecuteNonQuery();
        }
    }
}
