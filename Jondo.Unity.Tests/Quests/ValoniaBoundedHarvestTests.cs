using System.Text.Json.Nodes;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine=Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>Actual asynchronous server click path, isolated fixture journals/database only.</summary>
[Collection(ReplacedServerTables.Name)]
public sealed class ValoniaBoundedHarvestTests
{
    private const long First=8_906_247_401,Second=8_906_247_402;
    private const int Quest=2474,Step=3131,Objective=18749,Item=27620;
    private static readonly int[] Earlier=[18761,18741,18760,18758,18759,18742,18743,18744,18746,18747];
    private static readonly (long map,int element)[] Props=[(223217171,529369),(223086101,529370),(223085071,529371),(223216136,529372),(223085064,529373),(223087112,529374)];
    private static IDisposable Initialize()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean(First);Clean(Second);
        QuestEngine.Load();QuestEngine.ReloadContent();
        MapManager.Initialize();Npcs.Initialize();
        return new PrivateBindings();
    }

    /// <summary>Temporary parsed bindings only; the authored file is never changed.</summary>
    private sealed class PrivateBindings : IDisposable
    {
        private readonly QuestBindingBook original=QuestEngine.Bindings;
        private static void Set(QuestBindingBook book) =>
            typeof(QuestEngine).GetProperty(nameof(QuestEngine.Bindings))!.SetValue(null,book);
        public PrivateBindings()
        {
            var directory=Directory.CreateTempSubdirectory("ValoniaBoundedHarvest-");
            try
            {
                var source=Jondo.Unity.Launcher.Paths.ContentFile(QuestBindingContent.AuthoredFile);
                var root=JsonNode.Parse(File.ReadAllText(source))!.AsObject();
                var rows=root["bindings"]!.AsArray();
                foreach(var row in rows.Where(r=>r?["objective"]?.GetValue<int>()==Objective).ToArray())
                    rows.Remove(row);
                var own=JsonNode.Parse("""
                    [{"quest":2474,"objective":18749,"kind":"reply","map":223348994,"afterObjectives":[18747],"npc":6803,"replies":[69390],"requires":[{"item":27620,"count":20}],"spends":true},{"quest":2474,"objective":18749,"kind":"click","afterObjectives":[18747],"elements":[{"map":223217171,"element":529369},{"map":223086101,"element":529370},{"map":223085071,"element":529371},{"map":223216136,"element":529372},{"map":223085064,"element":529373},{"map":223087112,"element":529374}],"onlyGives":true,"allElements":true,"givesEach":true,"eachCount":2,"gives":[{"item":27620,"count":20}],"stayOnMap":true}]
                    """)!.AsArray();
                foreach(var row in own)rows.Add(row!.DeepClone());
                var path=Path.Combine(directory.FullName,"objectives.json");
                File.WriteAllText(path,root.ToJsonString());
                var warnings=new List<string>();
                var book=QuestBindingContent.Load(path,warnings.Add);
                Assert.Empty(warnings);
                Assert.Equal(Quest,book.Of(Objective)!.QuestId);
                Assert.Equal(2,book.At(Props[0].map,Props[0].element).Single(b=>b.ObjectiveId==Objective).EachCount);
                Set(book);
            }
            finally{directory.Delete(true);}
        }
        public void Dispose()=>Set(original);
    }

    private static QuestLog Journal(GameSession session)
    {
        session.State.CharacterLevel=200;
        var log=new QuestLog(QuestEngine.Book!,()=>200,()=>session.State.MapId);
        session.State.Quests=log;
        log.Restore(Quest,Step,string.Join(",",Earlier),false);
        return log;
    }
    private static async Task<bool> Click(ClientPipe pipe,int index)
    {
        var prop=Props[index];pipe.Session.State.MapId=prop.map;
        return await QuestEngine.OnInteractiveUsedAsync(pipe.Session,prop.map,prop.element);
    }
    private static void Add(long character,int count)
    {
        var uid=DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid,character,Item,count,Equipment.Bag,""));
        Equipment.Add(SessionContext.Current, uid,Item,count,Equipment.Bag,"");
    }
    private static void Clean(long character)
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",character);cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task Six_distinct_props_grant_two_each_survive_reconnect_and_leave_real_delivery_pending()
    {
        using var fixture=Initialize();
        try
        {
            await using var pipe=await ClientPipe.OpenAsync(First,First,Props[0].map,"HarvestFixture");
            using var scope=SessionContext.Push(pipe.Session);
            var log=Journal(pipe.Session);
            Assert.True(await Click(pipe,0));Assert.Equal(2,Equipment.HowMany(pipe.Session, Item));
            Assert.False(await Click(pipe,0));Assert.Equal(2,Equipment.HowMany(pipe.Session, Item));
            Assert.True(await Click(pipe,1));Assert.Equal(4,Equipment.HowMany(pipe.Session, Item));
            QuestEngine.LoadFrom(First);log=QuestEngine.Log!;
            Assert.False(await Click(pipe,0));Assert.False(await Click(pipe,1));
            Assert.Equal(4,Equipment.HowMany(pipe.Session, Item));
            for(int i=2;i<Props.Length;i++)Assert.True(await Click(pipe,i));
            Assert.Equal(12,Equipment.HowMany(pipe.Session, Item));
            Assert.Equal(63,log.Run(Quest)!.Counted[Objective]);
            Assert.False(log.ObjectiveDone(Objective));
            QuestEngine.LoadFrom(First);log=QuestEngine.Log!;
            for(int i=0;i<Props.Length;i++)Assert.False(await Click(pipe,i));
            Assert.Equal(12,Equipment.HowMany(pipe.Session, Item));Assert.Equal(63,log.Run(Quest)!.Counted[Objective]);
            Assert.False(QuestEngine.CanHandOver(Objective));
            // The NPC contribution is an explicit unit-test inventory fixture,
            // not a claim that the NPC dialogue was played.
            Add(First,8);Assert.Equal(20,Equipment.HowMany(pipe.Session, Item));
            Assert.False(log.ObjectiveDone(Objective));Assert.True(QuestEngine.CanHandOver(Objective));
            pipe.Session.State.MapId=223348994;
            Assert.True(await QuestEngine.CompleteByReplyAsync(pipe.Session,Quest,Objective));
            Assert.True(log.ObjectiveDone(Objective));Assert.Equal(0,Equipment.HowMany(pipe.Session, Item));
            Assert.False(await QuestEngine.CompleteByReplyAsync(pipe.Session,Quest,Objective));
            Assert.Equal(0,Equipment.HowMany(pipe.Session, Item));
        }
        finally{Clean(First);Clean(Second);}
    }

    [Fact]
    public async Task Last_partial_grant_stops_at_twenty_and_a_full_bag_does_not_mark_another_prop()
    {
        using var fixture=Initialize();
        try
        {
            await using var pipe=await ClientPipe.OpenAsync(First,First,Props[0].map,"HarvestCapFixture");
            using var scope=SessionContext.Push(pipe.Session);var log=Journal(pipe.Session);
            Add(First,19);
            Assert.True(await Click(pipe,0));Assert.Equal(20,Equipment.HowMany(pipe.Session, Item));
            int firstMask=log.Run(Quest)!.Counted[Objective];
            Assert.True(firstMask>0 && (firstMask&(firstMask-1))==0);
            Assert.False(await Click(pipe,1));Assert.Equal(20,Equipment.HowMany(pipe.Session, Item));
            Assert.Equal(firstMask,log.Run(Quest)!.Counted[Objective]);
            Assert.False(log.ObjectiveDone(Objective));
        }
        finally{Clean(First);Clean(Second);}
    }

    [Fact]
    public async Task Distinct_players_harvest_the_same_prop_independently()
    {
        using var fixture=Initialize();
        try
        {
            await using var one=await ClientPipe.OpenAsync(First,First,Props[0].map,"HarvestOne");
            await using var two=await ClientPipe.OpenAsync(Second,Second,Props[0].map,"HarvestTwo");
            int firstMask;
            using(SessionContext.Push(one.Session))
            {
                var log=Journal(one.Session);Assert.True(await Click(one,0));Assert.Equal(2,Equipment.HowMany(one.Session, Item));
                firstMask=log.Run(Quest)!.Counted[Objective];
                Assert.True(firstMask>0 && (firstMask&(firstMask-1))==0);
            }
            using(SessionContext.Push(two.Session))
            {
                var log=Journal(two.Session);Assert.True(await Click(two,0));Assert.Equal(2,Equipment.HowMany(two.Session, Item));
                Assert.Equal(firstMask,log.Run(Quest)!.Counted[Objective]);
            }
            using(SessionContext.Push(one.Session))
            {
                QuestEngine.LoadFrom(First);Assert.False(await Click(one,0));Assert.Equal(2,Equipment.HowMany(one.Session, Item));
            }
        }
        finally{Clean(First);Clean(Second);}
    }
    [Fact]
    public async Task Legacy_default_one_per_prop_still_completes_after_all_distinct_sites()
    {
        using var fixture=Initialize();
        try
        {
            var binding=QuestEngine.Bindings.Of(15116)!;
            Assert.Equal(2087,binding.QuestId);
            Assert.Equal(1,binding.EachCount);
            Assert.True(binding.GivesEach && binding.AllElements);Assert.False(binding.OnlyGives);
            Assert.Equal(5,binding.Elements.Count);
            await using var pipe=await ClientPipe.OpenAsync(First,First,binding.Elements[0].MapId,"LegacyHarvestFixture");
            using var scope=SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel=200;
            var log=new QuestLog(QuestEngine.Book!,()=>200,()=>pipe.Session.State.MapId);
            pipe.Session.State.Quests=log;
            log.Restore(2087,2743,"15110,15111,15112,15113,15114,15115",false);
            for(int i=0;i<binding.Elements.Count;i++)
            {
                var prop=binding.Elements[i];pipe.Session.State.MapId=prop.MapId;
                Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,prop.MapId,prop.ElementId));
                Assert.Equal(i+1,Equipment.HowMany(pipe.Session, 21258));
                if(i==1)
                {
                    QuestEngine.LoadFrom(First);log=QuestEngine.Log!;
                    Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,prop.MapId,prop.ElementId));
                    Assert.Equal(2,Equipment.HowMany(pipe.Session, 21258));
                }
                Assert.Equal(i==binding.Elements.Count-1,log.ObjectiveDone(15116));
            }
            Assert.False(log.Run(2087)!.Counted.ContainsKey(15116));
        }
        finally{Clean(First);Clean(Second);}
    }

}
