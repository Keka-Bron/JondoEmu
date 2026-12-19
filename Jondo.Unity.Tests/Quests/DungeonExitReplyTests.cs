using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class DungeonExitReplyTests
    {
        private const long Character = 8_900_100_211;

        private sealed class RecordingCodec : IGameCodec
        {
            private readonly GameCodec _codec = new();
            public readonly System.Collections.Generic.List<GameFrame> Frames = new();
            public byte[] Encode(GameFrame frame) { Frames.Add(frame); return _codec.Encode(frame); }
            public GameFrame Decode(System.ReadOnlySpan<byte> packet) => _codec.Decode(packet);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Meriana_reloads_the_pedestal_map_only_after_the_final_conversation_is_available(bool ready)
        {
            const int quest = 1471, meriana = 2205, cell = 314;
            const long map = 122685953;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            NpcDialogues.Reload();
            Npcs.Initialize();
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            DatabaseManager.EnsureProgressionTables();
            ClearCharacter();
            var codec = new RecordingCodec();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, map, codec: codec);
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                pipe.Session.State.CellId = cell;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                var step = QuestEngine.Book!.Of(quest)!.Steps.Single();
                log.Restore(quest, step.Id, string.Join(",", step.Objectives
                    .TakeWhile(o => o.Id != (ready ? 8199 : 8198)).Select(o => o.Id)), false);
                var spawn = Assert.Single(Npcs.OnMap(map), npc => npc.NpcId == meriana);
                await NpcHandler.InteractAsync(pipe.Session, new NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
                if (ready)
                {
                    foreach (int reply in new[] { 20249, 20248 })
                    {
                        Assert.Contains(reply, pipe.Session.State.LastNpcReplies);
                        await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(reply));
                    }
                    Assert.Contains(20247, pipe.Session.State.LastNpcReplies);
                }
                else Assert.DoesNotContain(20249, pipe.Session.State.LastNpcReplies);

                codec.Frames.Clear();
                await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(20247));
                var sent = codec.Frames.Select(frame => frame.Content).ToList();
                Assert.Equal(ready, log.ObjectiveDone(8199));
                Assert.False(log.ObjectiveDone(8200));
                Assert.Equal(ready ? 1 : 0, sent.Count(message => message is MapCurrentEvent current && current.MapId == map));
                if (ready)
                {
                    Assert.Single(sent.OfType<DialogLeaveEvent>());
                    Assert.True(sent.FindIndex(message => message is DialogLeaveEvent) <
                                sent.FindIndex(message => message is MapCurrentEvent));
                    Assert.Equal(map, pipe.Session.MapId);
                    Assert.Equal(cell, pipe.Session.State.CellId);
                }
            }
            finally { ClearCharacter(); }
        }

        [Fact]
        public async Task A_reply_that_leaves_the_dungeon_also_hands_over_its_item_once()
        {
            // The Despedazadora's «leave» (80539) at her altar closes 19401 of «Un hôte de marque»
            // and gives the scarlet tablet with her mark before the door takes the character out.
            const int quest = 2532, objective = 19401, tablet = 31849, npc = 7702, line = 58859, leave = 80539;
            const long altar = 236716546;
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            DungeonManager.Initialize();
            // The way out is checked against the world data, which another test may or may not have read yet.
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            ClearCharacter();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, altar);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                var step = QuestEngine.Book!.Of(quest)!.Steps.First(s => s.Objectives.Any(o => o.Id == objective));
                var run = log.Restore(quest, step.Id, null, false);
                run.Done.UnionWith(step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, tablet));

                pipe.Session.State.MapId = altar;
                pipe.Session.State.OpenDialogueNpcId = npc;
                pipe.Session.State.OpenDialogueMapId = altar;
                pipe.Session.State.OpenDialogueMessage = line;
                await NpcHandler.ReplyAsync(pipe.Session, new(leave));

                Assert.True(log.ObjectiveDone(objective));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, tablet));
                Assert.NotEqual(altar, pipe.Session.State.MapId);

                // Back at the altar and leaving again: the objective is done, so no second tablet.
                pipe.Session.State.MapId = altar;
                pipe.Session.State.OpenDialogueNpcId = npc;
                pipe.Session.State.OpenDialogueMapId = altar;
                pipe.Session.State.OpenDialogueMessage = line;
                await NpcHandler.ReplyAsync(pipe.Session, new(leave));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, tablet));
            }
            finally
            {
                ClearCharacter();
            }
        }

        [Fact]
        public async Task Belladone_gives_collars_only_once_and_the_real_exit_remains_available()
        {
            const int quest = 2489, objective = 18981, collar = 29188, npc = 6946;
            const int bossWitness = -2489129, collarWitness = -2489130;
            const long room = 223875074, entrance = 224660233;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            DatabaseManager.EnsureProgressionTables();
            DungeonManager.Initialize();
            DungeonExitRooms.Forget();
            NpcDialogues.Reload();
            Npcs.Initialize();
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            ClearCharacter();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, room);
            try
            {
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var state = pipe.Session.State;
                var spawn = Assert.Single(Npcs.OnMap(room), x => x.NpcId == npc);

                async Task Talk()
                {
                    state.MapId = room;
                    await NpcHandler.InteractAsync(pipe.Session, new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(
                        Npcs.Talk, room, (int)spawn.ContextualId));
                    Assert.Equal(51962L, state.OpenDialogueMessage);
                    Assert.Contains(69743L, state.LastNpcReplies);
                }

                // A winner without the quest can leave, but not get collars.
                await Talk();
                Assert.DoesNotContain(73338L, state.LastNpcReplies);
                Assert.Equal(entrance, DungeonHandler.ExitForReply(npc, room, 69743));
                Assert.Equal(0L, DungeonHandler.ExitForReply(npc, room, 73343));
                await NpcHandler.ReplyAsync(pipe.Session, new(69743));
                Assert.Equal(entrance, state.MapId);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, collar));

                var step = QuestEngine.Book!.Step(QuestEngine.Book.Objective(objective)!.StepId)!;
                QuestEngine.Log!.Restore(quest, step.Id, "18977,18978,18979,18980", false);
                state.ElementsUsed.Add(bossWitness);
                Equipment.Add(pipe.Session, 71140001, 7114, 1, 9, null);
                await Talk();
                foreach (int reply in new int[] { 73338, 73342, 73341, 73340, 73339, 73346, 73345, 73344, 73343 })
                {
                    Assert.Contains(reply, state.LastNpcReplies);
                    await NpcHandler.ReplyAsync(pipe.Session, new(reply));
                }
                Assert.Equal(room, state.MapId);
                Assert.Equal(2, Equipment.HowMany(pipe.Session, collar));
                Assert.Contains(collarWitness, DatabaseManager.LoadElementsUsed(Character));
                Assert.False(QuestEngine.Log!.ObjectiveDone(objective));

                // Reopen after handover. The quest branch is gone, but the normal
                // exit still works; a forged repeat of the old final reply gives nothing.
                await Talk();
                Assert.DoesNotContain(73338L, state.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(73343));
                Assert.Equal(2, Equipment.HowMany(pipe.Session, collar));
                await Talk();
                await NpcHandler.ReplyAsync(pipe.Session, new(69743));
                Assert.Equal(entrance, state.MapId);
            }
            finally
            {
                ClearCharacter();
            }
        }

        private static void ClearCharacter()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $id; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $id; " +
                                  "DELETE FROM CharacterElements WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", Character);
            command.ExecuteNonQuery();
        }
    }
}
