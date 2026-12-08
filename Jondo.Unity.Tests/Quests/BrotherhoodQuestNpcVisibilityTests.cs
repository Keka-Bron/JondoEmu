using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class BrotherhoodQuestNpcVisibilityTests
{
    const long Character = 8_900_195_401, Peer = 8_900_195_402, Domain = 188219392, Forge = 188220416;

    [Fact]
    public async Task Feca_appears_after_the_talisman_and_disappears_on_completion_for_only_the_quest_owner()
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize();
        try
        {
            var codec = new RecordingCodec(); var peerCodec = new RecordingCodec();
            await using var p = await ClientPipe.OpenAsync(Character, Character, Domain, codec: codec);
            await using var peer = await ClientPipe.OpenAsync(Peer, Peer, Domain, codec: peerCodec);
            var log = Init(p.Session);
            Init(peer.Session);
            log.Restore(1938,2578,"13470,13471",false);
            using var ambient = SessionContext.Push(peer.Session);
            var goddess = Assert.Single(Npcs.Of(Domain),n=>n.NpcId==4209);
            using (SessionContext.Push(p.Session)) Assert.False(Npcs.VisibleNow(goddess));
            using (await p.Session.EnterTurnAsync())
            {
                Assert.True(await QuestEngine.CompleteByReplyAsync(p.Session,1938,13472));
                Assert.Same(peer.Session,SessionContext.Actual);
                var added = codec.Frames.Select(f=>f.Content).OfType<GameRolePlayShowActorsEvent>();
                Assert.Single(added.SelectMany(e=>e.Actors).Where(a=>a.ActorId==goddess.ContextualId));
                using (SessionContext.Push(p.Session)) Assert.True(Npcs.VisibleNow(goddess));
                codec.Frames.Clear();
                Assert.True(await QuestEngine.CompleteByReplyAsync(p.Session,1938,13490));
                Assert.True(log.Finished(1938));
                Assert.Contains(codec.Frames.Select(f=>f.Content),e=>Equals(e,new ContextRemoveElementEvent(goddess.ContextualId)));
                using (SessionContext.Push(p.Session)) Assert.False(Npcs.VisibleNow(goddess));
                Assert.Empty(peerCodec.Frames);
                Assert.False(Npcs.VisibleNow(goddess));
            }
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Starting_the_next_quest_reveals_its_priestess_and_an_unchanged_tick_sends_no_actor_delta()
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize();
        try
        {
            var codec = new RecordingCodec();
            await using var p = await ClientPipe.OpenAsync(Character,Character,Forge,codec:codec);
            using var scope = SessionContext.Push(p.Session);
            var log = Init(p.Session);
            log.Restore(1938,0,null,true);
            var priestess = Assert.Single(Npcs.Of(Forge),n=>n.NpcId==4208);
            Assert.False(Npcs.VisibleNow(priestess));
            Assert.True(await QuestEngine.StartAsync(p.Session,1939));
            Assert.True(Npcs.VisibleNow(priestess));
            Assert.Single(codec.Frames.Select(f=>f.Content).OfType<GameRolePlayShowActorsEvent>()
                .SelectMany(e=>e.Actors).Where(a=>a.ActorId==priestess.ContextualId));
            codec.Frames.Clear();
            await QuestEngine.TickAsync(p.Session,1939,13473);
            Assert.True(log.ObjectiveDone(13473));
            Assert.DoesNotContain(codec.Frames,f=>f.Content is GameRolePlayShowActorsEvent or ContextRemoveElementEvent);
        }
        finally { Clean(); }
    }

    private static QuestLog Init(GameSession session)
    {
        session.State.CharacterLevel=200;
        var log = new QuestLog(QuestEngine.Book!,()=>session.State.CharacterLevel,()=>session.MapId);
        session.State.Quests=log;
        return log;
    }

    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character);cmd.ExecuteNonQuery();
    }

    private sealed class RecordingCodec : IGameCodec
    {
        internal List<GameFrame> Frames = [];
        public byte[] Encode(GameFrame f) { Frames.Add(f); return [0x71,1]; }
        public GameFrame Decode(ReadOnlySpan<byte> payload) => throw new InvalidOperationException();
    }
}
