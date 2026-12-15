using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>Exercise the shipped content after every spawn layer, not just authored JSON rows.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class AlmanaxActivityVisibilityTests
{
    private const long Character = 8_900_119_509;
    private const long FannyMap = 88081687, SihvMap = 216530944;

    [Fact]
    public async Task Calendar_givers_survive_official_maps_and_only_offer_on_their_day_and_alignment()
    {
        Prepare();
        var clock = Almanax.Clock;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, FannyMap);
            using var ambient = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            Alignments.Set(Character, Alignments.Neutral, 0);
            var cases = new[]
            {
                (Quest:1062,Npc:1755,Map:188745735L,Month:11,Day:15),
                (Quest:1195,Npc:1897,Map:FannyMap,Month:1,Day:6),
                (Quest:1196,Npc:1900,Map:70778880L,Month:4,Day:5),
                (Quest:1267,Npc:1991,Map:88083719L,Month:5,Day:25),
                (Quest:1422,Npc:2158,Map:SihvMap,Month:9,Day:12),
            };
            foreach (var t in cases)
            {
                p.Session.State.MapId = t.Map;
                if (t.Quest == 1422) Alignments.Set(Character, Alignments.Brakmar, 0);
                Almanax.Clock = () => new DateTime(2026,t.Month,t.Day,11,0,0,DateTimeKind.Utc);
                var giver = Assert.Single(Npcs.Of(t.Map), n => n.NpcId == t.Npc);
                Assert.True(Npcs.VisibleNow(giver));
                Assert.Contains(t.Quest, QuestEngine.OfferedRightNowBy(t.Npc,t.Map));

                var tomorrow = Almanax.Clock().AddDays(1);
                Almanax.Clock = () => tomorrow;
                Assert.False(Npcs.VisibleNow(giver));
                Assert.DoesNotContain(t.Quest, QuestEngine.OfferedRightNowBy(t.Npc,t.Map));
            }
            p.Session.State.MapId = SihvMap;
            Almanax.Clock = () => new DateTime(2026,9,12,11,0,0,DateTimeKind.Utc);
            var sihv = Assert.Single(Npcs.Of(SihvMap), n => n.NpcId == 2158);
            foreach (int side in new[] { Alignments.Neutral, Alignments.Bonta })
            {
                Alignments.Set(Character,side,0);
                Assert.False(Npcs.VisibleNow(sihv));
                Assert.DoesNotContain(1422,QuestEngine.OfferedRightNowBy(2158,SihvMap));
            }
            Alignments.Set(Character,Alignments.Brakmar,0);
            Assert.True(Npcs.VisibleNow(sihv));
            Assert.Contains(1422,QuestEngine.OfferedRightNowBy(2158,SihvMap));
        }
        finally { Almanax.Clock=clock; Clean(); }
    }

    [Theory]
    [InlineData(-1195001,1899,12863)]
    [InlineData(-1195002,1898,12864)]
    public async Task Isidowe_colour_survives_reload_then_disappears_and_is_cleared_on_repeat(int mark,int npc,int reopening)
    {
        Prepare();
        var clock=Almanax.Clock;
        Almanax.Clock=()=>new DateTime(2026,1,6,11,0,0,DateTimeKind.Utc);
        try
        {
            var codec=new RecordingCodec();
            await using var p=await ClientPipe.OpenAsync(Character,Character,FannyMap,codec:codec);
            using var ambient=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var red=Assert.Single(Npcs.Of(FannyMap),n=>n.NpcId==1899);
            var blue=Assert.Single(Npcs.Of(FannyMap),n=>n.NpcId==1898);
            Assert.False(Npcs.VisibleNow(red)); Assert.False(Npcs.VisibleNow(blue));

            // Fixture represents an interrupted conversation after the native tasting reply.
            // This is a persistence/visibility test, not a native gameplay validation claim.
            string objectives=string.Join(",",Enumerable.Range(6725,9));
            DatabaseManager.SaveQuestProgress(Character,new DatabaseManager.QuestRow(1195,1812,objectives,false));
            DatabaseManager.RememberElement(Character,mark);
            QuestEngine.LoadFrom(Character);
            p.Session.State.ElementsUsed.Clear();
            p.Session.State.ElementsUsed.UnionWith(DatabaseManager.LoadElementsUsed(Character));
            var result=npc==1899?red:blue;
            Assert.True(Npcs.VisibleNow(result));
            Assert.False(Npcs.VisibleNow(npc==1899?blue:red));
            var fanny=Assert.Single(Npcs.Of(FannyMap),n=>n.NpcId==1897);
            await NpcHandler.InteractAsync(p.Session,new NpcGenericActionRequest(Npcs.Talk,FannyMap,(int)fanny.ContextualId));
            Assert.Equal(reopening,p.Session.State.OpenDialogueMessage);
            await NpcHandler.CloseAsync(p.Session);

            codec.Frames.Clear();
            Assert.True(await QuestEngine.CompleteByReplyAsync(p.Session,1195,6734));
            Assert.True(QuestEngine.Log!.Finished(1195));
            Assert.False(Npcs.VisibleNow(red)); Assert.False(Npcs.VisibleNow(blue));
            Assert.Contains(codec.Frames.Select(f=>f.Content),e=>Equals(e,new ContextRemoveElementEvent(result.ContextualId)));

            Assert.True(await QuestEngine.StartAsync(p.Session,1195));
            Assert.DoesNotContain(-1195001,p.Session.State.ElementsUsed);
            Assert.DoesNotContain(-1195002,p.Session.State.ElementsUsed);
            Assert.DoesNotContain(-1195001,DatabaseManager.LoadElementsUsed(Character));
            Assert.DoesNotContain(-1195002,DatabaseManager.LoadElementsUsed(Character));
            Assert.False(Npcs.VisibleNow(red)); Assert.False(Npcs.VisibleNow(blue));
            Assert.False(QuestEngine.Log!.ObjectiveDone(6733));
        }
        finally { Almanax.Clock=clock; Clean(); }
    }

    [Fact]
    public async Task Brakmar_fight_opponents_survive_official_layer_and_only_exist_while_their_objective_is_pending()
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,SihvMap);
            using var ambient=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var targets=new[]{(Npc:2162,Map:212864005L,Obj:7897),(Npc:2163,Map:212860931L,Obj:7898),(Npc:2164,Map:212861697L,Obj:7899)};
            foreach(var t in targets)
            {
                p.Session.State.MapId=t.Map;
                var target=Assert.Single(Npcs.Of(t.Map),n=>n.NpcId==t.Npc);
                Assert.False(Npcs.VisibleNow(target));
                QuestEngine.Log!.Restore(1422,2042,"",false);
                Assert.True(Npcs.VisibleNow(target));
                QuestEngine.Log.Restore(1422,2042,t.Obj.ToString(),false);
                Assert.False(Npcs.VisibleNow(target));
                QuestEngine.Log.Forget(1422);
            }
        }
        finally { Clean(); }
    }

    private static void Prepare()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); NpcDialogues.Reload(); Almanax.Load(); Npcs.Initialize();
    }

    private static void Clean()
    {
        Alignments.Set(Character,Alignments.Neutral,0);
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c; DELETE FROM CharacterAlignments WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character); cmd.ExecuteNonQuery();
    }

    private sealed class RecordingCodec:IGameCodec
    {
        internal readonly List<GameFrame> Frames=[];
        public byte[] Encode(GameFrame f){Frames.Add(f);return [0x71,1];}
        public GameFrame Decode(ReadOnlySpan<byte> payload)=>throw new InvalidOperationException();
    }
}
