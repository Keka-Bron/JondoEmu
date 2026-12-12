using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

/// <summary>Isolated catalogues and real handlers on loopback; no native gameplay credit.</summary>
[Collection("ValoniaEngineOptIns")]
public sealed class ValoniaMidDialogueRemovalTests : IDisposable
{
    private const long Character = 8_906_247_811, Peer = 8_906_247_812;
    private const long Scene = 224923656;
    private const int Gray = 6941, King = 6939, Knight = 6940, Ashes = -2478024;

    private ValoniaEngineFixture? _fixture;
    public void Dispose() => _fixture?.Dispose();

    private void Initialize()
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent(); NpcDialogues.Reload();
        if (MapManager.GetMapInfo(Scene) == null) MapManager.Initialize();
        Npcs.Initialize(); Interactives.Initialize(); TeleportManager.Initialize();
        _fixture = new ValoniaEngineFixture();
        Clean();
    }

    private static void BeforeAshes(GameSession session)
    {
        using var context = SessionContext.Push(session);
        session.State.CharacterLevel = 200;
        DatabaseManager.SaveQuestProgress(session.CharacterId,
            new DatabaseManager.QuestRow(2478, 3135, string.Join(",", Enumerable.Range(18781, 9)), false));
        // Fixture preconditions only; the ashes mark is created exclusively by the actual reply.
        foreach (int mark in new[] { -2478021, -2478022, -2478023 })
        {
            session.State.ElementsUsed.Add(mark);
            DatabaseManager.RememberElement(session.CharacterId, mark);
        }
        QuestEngine.LoadFrom(session.CharacterId);
        Assert.True(QuestEngine.Log!.ObjectiveDone(18789));
        Assert.False(QuestEngine.Log.ObjectiveDone(18790));
        Assert.DoesNotContain(Ashes, DatabaseManager.LoadElementsUsed(session.CharacterId));
    }

    private static List<long> SceneActors()
        => Npcs.OnMap(Scene).Where(s => s.NpcId is King or Knight).Select(s => s.ContextualId).ToList();

    private static ulong ReadVar(byte[] data, ref int index)
    {
        ulong value = 0; int shift = 0;
        while (true)
        {
            byte next = data[index++]; value |= (ulong)(next & 127) << shift;
            if ((next & 128) == 0) return value;
            shift += 7; Assert.True(shift < 70);
        }
    }

    private static long Number(byte[] data, int field)
    {
        int i = 0;
        while (i < data.Length)
        {
            ulong tag = ReadVar(data, ref i); int wire = (int)(tag & 7), key = (int)(tag >> 3);
            if (wire == 0)
            {
                ulong value = ReadVar(data, ref i);
                if (key == field) return unchecked((long)value);
            }
            else if (wire == 2) { int length = checked((int)ReadVar(data, ref i)); i += length; }
            else if (wire == 1) i += 8;
            else if (wire == 5) i += 4;
            else throw new InvalidDataException("Unexpected protobuf wire type");
        }
        return 0;
    }

    private static async Task<List<(string Opcode, byte[] Payload)>> ThroughQuestion(ClientPipe pipe, long expected)
    {
        var frames = new List<(string, byte[])>();
        for (int count = 0; count < 100; count++)
        {
            var frame = await pipe.NextAny(); frames.Add(frame);
            if (frame.Opcode != "ios") continue;
            Assert.Equal(expected, Number(frame.Payload, 1));
            return frames;
        }
        throw new InvalidDataException("Dialogue did not reach its actual next question");
    }

    [Fact]
    public async Task Reply_removes_every_newly_hidden_actor_before_next_question_for_only_this_character()
    {
        Initialize();
        try
        {
            await using (var pipe = await ClientPipe.OpenAsync(Character, Character, Scene))
            await using (var peer = await ClientPipe.OpenAsync(Peer, Peer, Scene))
            {
                BeforeAshes(pipe.Session); BeforeAshes(peer.Session);
                using var scope = SessionContext.Push(pipe.Session);
                var beforeActors = SceneActors();
                Assert.True(beforeActors.Count > 2);
                Assert.Equal(beforeActors.Count, beforeActors.Distinct().Count());
                Assert.True(Npcs.OnMap(Scene).Count(s => s.NpcId == Knight) > 1);
                var gray = Assert.Single(Npcs.OnMap(Scene), s => s.NpcId == Gray);
                var economy = (pipe.Session.State.Experience, pipe.Session.State.Kamas);
                var original = Assert.IsType<NpcDialogue>(NpcDialogues.For(Gray, Scene));
                var choice = Assert.Single(original.Lines.SelectMany(l => l.Choices), c => c.Reply == 69648);
                Assert.Equal(new[] { King, Knight }, choice.HidesNpcs);
                Assert.Equal(51877, choice.Next);

                await NpcHandler.InteractAsync(pipe.Session, new NpcGenericActionRequest(Npcs.Talk, Scene, checked((int)gray.ContextualId)));
                await ThroughQuestion(pipe, 51875);
                Assert.Contains(69646L, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(69646));
                await ThroughQuestion(pipe, 51876);
                Assert.Contains(69648L, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(69648));
                var frames = await ThroughQuestion(pipe, 51877);

                var removed = frames.Where(f => f.Opcode == "kmu").Select(f => Number(f.Payload, 2)).ToList();
                Assert.Equal(beforeActors.Order(), removed.Order());
                Assert.DoesNotContain(gray.ContextualId, removed);
                Assert.Equal("ios", frames[^1].Opcode);
                Assert.DoesNotContain(frames, f => f.Opcode is "kld" or "jrk" or "jrn");
                Assert.Equal(Gray, pipe.Session.State.OpenDialogueNpcId);
                Assert.Equal(51877, pipe.Session.State.OpenDialogueMessage);
                Assert.Equal(Scene, pipe.Session.MapId);
                Assert.Contains(Ashes, pipe.Session.State.ElementsUsed);
                Assert.Contains(Ashes, DatabaseManager.LoadElementsUsed(Character));
                Assert.Empty(SceneActors());
                Assert.False(QuestEngine.Log!.ObjectiveDone(18790));
                Assert.False(QuestEngine.Log.Finished(2478));
                Assert.Equal(economy, (pipe.Session.State.Experience, pipe.Session.State.Kamas));

                using (SessionContext.Push(peer.Session))
                {
                    Assert.Equal(beforeActors.Order(), SceneActors().Order());
                    Assert.DoesNotContain(Ashes, peer.Session.State.ElementsUsed);
                    Assert.DoesNotContain(Ashes, DatabaseManager.LoadElementsUsed(Peer));
                }
                // A stale previous reply cannot send the removal a second time.
                await NpcHandler.ReplyAsync(pipe.Session, new(69648));
                Assert.Empty(SceneActors());
                Assert.Equal(economy, (pipe.Session.State.Experience, pipe.Session.State.Kamas));
                await peer.Quiet();
            }
            await using var resumed = await ClientPipe.OpenAsync(Character, Character, Scene);
            using var resumedScope = SessionContext.Push(resumed.Session);
            resumed.Session.State.CharacterLevel = 200;
            resumed.Session.State.ElementsUsed = DatabaseManager.LoadElementsUsed(Character);
            QuestEngine.LoadFrom(Character);
            Assert.Contains(Ashes, resumed.Session.State.ElementsUsed);
            Assert.Empty(SceneActors());
            Assert.False(QuestEngine.Log!.ObjectiveDone(18790));
            Assert.False(QuestEngine.Log.Finished(2478));
        }
        finally { Clean(); }
    }

    [Fact]
    public void Authored_dialogue_roundtrip_preserves_mid_conversation_removal()
    {
        Initialize();
        string file = Path.Combine(Path.GetTempPath(), "jondo-scene-roundtrip-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var tree = Assert.IsType<NpcDialogue>(NpcDialogues.For(Gray, Scene));
            NpcDialogueContent.Save(file, new[] { tree });
            var loaded = Assert.IsType<NpcDialogue>(NpcDialogueContent.For(NpcDialogueContent.Load(file), Gray, Scene));
            var choice = Assert.Single(loaded.Lines.SelectMany(l => l.Choices), c => c.Reply == 69648);
            Assert.Equal(new[] { King, Knight }, choice.HidesNpcs);
            Assert.Equal(Ashes, choice.Marks); Assert.Equal(51877, choice.Next);
            var moved = choice.Leading(69648, 51877);
            Assert.Equal(choice.HidesNpcs, moved.HidesNpcs);
        }
        finally { File.Delete(file); Clean(); }
    }

    private static void Clean()
    {
        foreach (long character in new[] { Character, Peer })
        {
            foreach (int quest in FollowedQuests.Of(character)) FollowedQuests.Unfollow(character, quest);
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
            command.Parameters.AddWithValue("$c", character); command.ExecuteNonQuery();
        }
    }
}
