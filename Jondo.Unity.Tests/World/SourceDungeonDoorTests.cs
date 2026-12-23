using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Source's dungeons (client 3.8): one keeper per door guards an adventure-mode dungeon and
    /// its normal-mode twin, and her written replies name which one they open or resume. Each case
    /// walks a dungeon from its door to its first room, wins its last room, lands in its exit room
    /// and leaves by the exit NPC's reply to the door.
    /// </summary>
    /// <remarks>
    /// On a world without the Source (the 3.6 base) the dungeons and maps are absent and every case
    /// returns at once: the content is still loaded and checked by the dialogue and exit-room tests.
    /// A keeper or exit NPC nobody has placed yet stands in for the walk on a cell of the room.
    /// </remarks>
    [Collection("MapManager")]
    public sealed class SourceDungeonDoorTests
    {
        public static IEnumerable<object[]> Doors() => new[]
        {
            // keeper, door, dungeon, its exit room, the exit room's NPC, his reply that leaves
            new object[] { 8087, 244974849L, 211, 245631236L, 8087, 94371L },
            new object[] { 8087, 244974849L, 212, 245630976L, 8087, 94371L },
            new object[] { 8088, 244191495L, 213, 245895428L, 8088, 94373L },
            new object[] { 8088, 244191495L, 214, 245895168L, 8088, 94373L },
            new object[] { 8089, 243270407L, 215, 246157572L, 8089, 94375L },
            new object[] { 8089, 243270407L, 216, 246157312L, 8089, 94375L },
            new object[] { 8090, 241972244L, 209, 246417668L, 8090, 94377L },
            new object[] { 8090, 241972244L, 210, 246417408L, 8090, 94377L },
            new object[] { 8091, 241973515L, 217, 246681860L, 8091, 94379L },
            new object[] { 8091, 241973515L, 218, 246681600L, 8091, 94379L },
            new object[] { 8092, 245367305L, 219, 246946052L, 8102, 94421L },
            new object[] { 8092, 245367305L, 220, 246945792L, 8099, 94665L },
        };

        /// <summary>Whether this world has the Source: that dungeon and its door.</summary>
        private static bool SourceHere(long door, int dungeon)
        {
            if (MapManager.GetMapInfo(door) == null) MapManager.Initialize();
            DungeonManager.Initialize();
            if (DungeonManager.Get(dungeon) == null || MapManager.GetMapInfo(door) == null) return false;
            Npcs.Initialize();
            DungeonDoor.Initialize();
            // Those nobody has placed yet are read as a placement while the server runs would read them.
            foreach (int npc in new[] { 8035, 8087, 8088, 8089, 8090, 8091, 8092, 8093, 8099, 8102 })
                Assert.NotNull(Npcs.EnsureTemplate(npc));
            return true;
        }

        /// <summary>Each adventure-mode dungeon is odd and its normal-mode twin the next id.</summary>
        private static int Twin(int dungeon) => dungeon % 2 == 1 ? dungeon + 1 : dungeon - 1;

        [Theory]
        [MemberData(nameof(Doors))]
        public async Task The_keeper_opens_the_mode_and_its_exit_room_sees_the_winners_out(
            int keeper, long door, int id, long exitRoom, int exitNpc, long leave)
        {
            if (!SourceHere(door, id)) return;
            var dungeon = DungeonManager.Get(id)!;
            var twin = DungeonManager.Get(Twin(id))!;
            Assert.Equal(door, dungeon.EntranceMapId);
            Assert.Equal(door, twin.EntranceMapId);

            // Her tree at the door names this dungeon on its way in and on both steps of its resume.
            var tree = NpcDialogues.For(keeper, door);
            Assert.NotNull(tree);
            Assert.Equal(door, tree!.MapId);
            var choices = tree.Lines.SelectMany(line => line.Choices).ToList();
            var entry = choices.First(c => c.Door == DialogueChoice.KeyDoor && c.Dungeon == id);
            Assert.Contains(choices, c => c.Door == DialogueChoice.ResumeDoor && c.Dungeon == id && c.Next != 0);
            Assert.Contains(choices, c => c.Door == DialogueChoice.ResumeDoor && c.Dungeon == id && c.Next == 0);
            if (id % 2 == 0) Assert.Equal("OA=9104", entry.Criterion);

            // The win in its last room leaves the winners in its exit room, with the NPC that sees them out.
            var row = DungeonExitRooms.AfterBoss(dungeon.LastRoom);
            Assert.NotNull(row);
            Assert.Equal((id, exitRoom, exitNpc), (row!.Dungeon, row.MapId, row.Npc));
            Assert.Contains(leave, row.Replies);
            Assert.Equal(door, DungeonHandler.ExitForReply(exitNpc, exitRoom, leave));

            long account = 8_923_700_000 + id;
            long character = DatabaseManager.CreateCharacter(account, 1, $"Source-Door-{id}", 5, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, door, 300, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            Npcs.Spawn? placed = null;
            try
            {
                await using (var pipe = await ClientPipe.OpenAsync(account, character, door))
                {
                    using (SessionContext.Push(pipe.Session))
                    {
                        var state = pipe.Session.State;
                        state.CharacterLevel = 200;
                        state.OpenDialogueNpcId = keeper;
                        state.OpenDialogueMapId = door;
                        Assert.True(await DungeonHandler.AtTheDoorAsync(pipe.Session, door, entry.Reply, entry.Door, entry.Dungeon));
                        Assert.Equal(dungeon.FirstRoom, state.MapId);
                        Assert.Equal(dungeon.FirstRoom, DungeonProgress.SavedRoom(character, dungeon));
                        Assert.Equal(0, DungeonProgress.SavedRoom(character, twin));
                        state.MapId = dungeon.LastRoom;
                        state.CellId = 300;
                    }
                    Assert.Equal(dungeon.FirstRoom, (await LoadMapAsync(pipe)).MapId);

                    await WinAsync(pipe, character, dungeon.LastRoom);
                    Assert.Equal(exitRoom, (await LoadMapAsync(pipe)).MapId);
                    Assert.Equal(exitRoom, pipe.Session.State.MapId);
                    Assert.Equal(row.Cell, pipe.Session.State.CellId);
                }

                var npc = Npcs.OnMap(exitRoom).FirstOrDefault(n => n.NpcId == exitNpc);
                if (npc == null)
                    npc = placed = Npcs.PlaceAtRuntime(exitRoom, exitNpc, MapManager.GetNearestWalkableCell(exitRoom, 200), 1);
                Assert.NotNull(npc);

                await using var talk = await ClientPipe.OpenAsync(account, character, exitRoom);
                using (SessionContext.Push(talk.Session))
                {
                    talk.Session.State.CharacterLevel = 200;
                    await NpcHandler.InteractAsync(talk.Session, new(Npcs.Talk, exitRoom, checked((int)npc!.ContextualId)));
                    await NextAsync<NpcDialogCreationEvent>(talk);
                    var question = await NextAsync<NpcDialogQuestionEvent>(talk);
                    Assert.Contains(question.VisibleReplies, r => r.ReplyId == leave);

                    await NpcHandler.ReplyAsync(talk.Session, new(checked((int)leave)));
                    Assert.Equal(door, (await LoadMapAsync(talk)).MapId);
                    Assert.Equal(door, talk.Session.State.MapId);
                }
            }
            finally
            {
                if (placed != null) Npcs.RemoveAtRuntime(exitRoom, placed.ContextualId);
                DatabaseManager.DeleteCharacter(character, account);
            }
        }

        /// <summary>
        /// «Retomar ... donde la dejaste» shows only with a room saved in that mode, leads to «*un lugar
        /// aparece en tu mente: mapa#1 *» with that room as its #1, and «Regresar a este lugar» goes there.
        /// The template's resume reply, found by its wording, is not offered beside them.
        /// </summary>
        [Theory]
        [MemberData(nameof(Doors))]
        public async Task A_saved_room_is_resumed_in_its_own_mode_through_the_keepers_line(
            int keeper, long door, int id, long exitRoom, int exitNpc, long leave)
        {
            _ = (exitRoom, exitNpc, leave);
            if (!SourceHere(door, id)) return;
            var dungeon = DungeonManager.Get(id)!;
            var choices = NpcDialogues.For(keeper, door)!.Lines.SelectMany(line => line.Choices).ToList();
            var resume = choices.Single(c => c.Door == DialogueChoice.ResumeDoor && c.Dungeon == id && c.Next != 0);
            var twinResume = choices.Single(c => c.Door == DialogueChoice.ResumeDoor && c.Dungeon == Twin(id) && c.Next != 0);
            var back = NpcDialogues.For(keeper, door)!.Line(resume.Next)!.Choices.Single();
            Assert.Equal((DialogueChoice.ResumeDoor, id, 0L), (back.Door, back.Dungeon, back.Next));

            long account = 8_923_710_000 + id;
            long character = DatabaseManager.CreateCharacter(account, 1, $"Source-Back-{id}", 5, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, door, 300, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            long room = dungeon.Rooms[^1];
            DungeonProgress.SetRoom(character, dungeon, room);

            var npc = Npcs.OnMap(door).FirstOrDefault(n => n.NpcId == keeper);
            Npcs.Spawn? placed = null;
            if (npc == null) npc = placed = Npcs.PlaceAtRuntime(door, keeper, MapManager.GetNearestWalkableCell(door, 200), 1);
            Assert.NotNull(npc);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(account, character, door);
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    // A journal with no quest and no achievement: only what the saved room opens shows.
                    pipe.Session.State.Quests = new QuestLog(new QuestCatalogue(), () => 200, () => door);
                    Assert.Equal(0, DungeonHandler.ResumeReply(keeper, door, character));

                    await NpcHandler.InteractAsync(pipe.Session, new(Npcs.Talk, door, checked((int)npc!.ContextualId)));
                    await NextAsync<NpcDialogCreationEvent>(pipe);
                    var offered = Replies(await NextAsync<NpcDialogQuestionEvent>(pipe));
                    var party = choices.Single(c => DungeonDoor.For(keeper).PartyCalls.Contains(c.Reply)).Reply;
                    Assert.Equal(new[] { resume.Reply, party }, offered);
                    Assert.DoesNotContain(twinResume.Reply, offered);

                    await NpcHandler.ReplyAsync(pipe.Session, new(checked((int)resume.Reply)));
                    var line = await NextAsync<NpcDialogQuestionEvent>(pipe);
                    Assert.Equal(resume.Next, line.MessageId);
                    Assert.Equal(room.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(line.DialogParams));
                    Assert.Equal(new[] { back.Reply }, Replies(line));
                    Assert.Equal(door, pipe.Session.State.MapId);

                    await NpcHandler.ReplyAsync(pipe.Session, new(checked((int)back.Reply)));
                    Assert.Equal(room, (await LoadMapAsync(pipe)).MapId);
                    Assert.Equal(room, pipe.Session.State.MapId);
                }
            }
            finally
            {
                if (placed != null) Npcs.RemoveAtRuntime(door, placed.ContextualId);
                DatabaseManager.DeleteCharacter(character, account);
            }
        }

        /// <summary>
        /// Zuhul's summit (208) and the five terraces (221-225) are their own door: a reply that names
        /// no door there -- Joris's «Esperar antes de iniciar hostilidades» -- takes nobody in.
        /// </summary>
        [Theory]
        [InlineData(8035, 243013126L, 221, 94415L)]
        [InlineData(8093, 243139584L, 208, 94295L)]
        public async Task A_reply_that_names_no_door_does_not_enter_a_dungeon_that_is_its_own_door(int npc, long map, int id, long reply)
        {
            if (!SourceHere(map, id)) return;
            Assert.Equal(map, DungeonManager.Get(id)!.FirstRoom);
            await using var pipe = await ClientPipe.OpenAsync(8_923_720_001, 8_923_720_101, map);
            using (SessionContext.Push(pipe.Session))
            {
                pipe.Session.State.CharacterLevel = 200;
                pipe.Session.State.OpenDialogueNpcId = npc;
                pipe.Session.State.OpenDialogueMapId = map;
                Assert.False(await DungeonHandler.AtTheDoorAsync(pipe.Session, map, reply));
                Assert.Equal(map, pipe.Session.State.MapId);
            }
        }

        /// <summary>A written dungeon whose door is another map opens nothing from this one.</summary>
        [Fact]
        public async Task A_written_dungeon_whose_door_is_elsewhere_opens_nothing()
        {
            const long arena = 244974849;
            if (!SourceHere(arena, 210)) return;
            Assert.Null(DungeonHandler.WrittenDungeon(210, arena));
            Assert.Null(DungeonHandler.WrittenDungeon(99_999, arena));
            Assert.NotNull(DungeonHandler.WrittenDungeon(212, arena));

            await using var pipe = await ClientPipe.OpenAsync(8_923_720_002, 8_923_720_102, arena);
            using (SessionContext.Push(pipe.Session))
            {
                pipe.Session.State.CharacterLevel = 200;
                pipe.Session.State.OpenDialogueNpcId = 8087;
                pipe.Session.State.OpenDialogueMapId = arena;
                Assert.False(await DungeonHandler.AtTheDoorAsync(pipe.Session, arena, 94304, DialogueChoice.KeyDoor, 210));
                Assert.Equal(arena, pipe.Session.State.MapId);
            }
        }

        /// <summary>
        /// Joris (8035) and Zuhul (8093) keep no key: each «Teletransportar a los miembros del grupo»
        /// they declare, and every one their written lines offer, brings the party to their door.
        /// </summary>
        [Fact]
        public async Task Joris_and_Zuhul_call_the_party_with_every_call_they_declare()
        {
            const long terrace = 243013126;
            if (!SourceHere(terrace, 221)) return;
            Assert.Equal(new long[] { 83586, 94410, 94413, 94577 }, DungeonDoor.For(8035).PartyCalls.OrderBy(r => r));
            Assert.Equal(new long[] { 94295, 94707 }, DungeonDoor.For(8093).PartyCalls.OrderBy(r => r));
            foreach (int npc in new[] { 8035, 8093 })
            {
                var trees = new[] { 243013126L, 243014150, 243015174, 243016198, 243017222, 243139584 }
                    .Select(map => NpcDialogues.For(npc, map)).Where(t => t != null && t.MapId != 0);
                foreach (var tree in trees)
                {
                    var calls = tree!.Lines.SelectMany(l => l.Choices).Where(c => DungeonDoor.For(npc).PartyCalls.Contains(c.Reply));
                    Assert.NotEmpty(calls);
                    // A terrace can have several questions for different quest phases. The visible
                    // question offers one party call, not one call across the entire conversation.
                    Assert.All(tree.Lines, line => Assert.InRange(line.Choices.Count(
                        c => DungeonDoor.For(npc).PartyCalls.Contains(c.Reply)), 0, 1));
                }
            }

            await using var pipe = await ClientPipe.OpenAsync(8_923_720_003, 8_923_720_103, terrace);
            using (SessionContext.Push(pipe.Session))
            {
                pipe.Session.State.OpenDialogueNpcId = 8035;
                pipe.Session.State.OpenDialogueMapId = terrace;
                Assert.True(await DungeonHandler.TryCallPartyAsync(pipe.Session, 94413));
                Assert.False(await DungeonHandler.TryCallPartyAsync(pipe.Session, 94414));
            }
        }

        private static async Task WinAsync(ClientPipe pipe, long character, long room)
        {
            var fight = new FightInstance(character, room);
            fight.AddPlayer(new Fighter { Id = character, TeamId = 0, CellId = 300,
                Level = 200, MaxHP = 100, CurrentHP = 100 });
            fight.AddMonster(new Fighter { Id = -1, TeamId = 1, CellId = 314,
                MonsterId = 4051, IsMonster = true, Level = 1, MaxHP = 1, CurrentHP = 0 });
            pipe.Session.State.IsInFight = true;
            pipe.Session.State.RoleplayMapId = room;
            pipe.Session.State.RoleplayCellId = 300;

            using (SessionContext.Push(pipe.Session))
            {
                var finish = typeof(FightHandler).GetMethod("TerminarParaUnoAsync",
                    BindingFlags.Static | BindingFlags.NonPublic)!;
                await (Task)finish.Invoke(null, new object[] { pipe.Session, fight, true, true })!;
            }
        }

        private static Task<MapCurrentEvent> LoadMapAsync(ClientPipe pipe) => NextAsync<MapCurrentEvent>(pipe);

        private static async Task<T> NextAsync<T>(ClientPipe pipe) where T : GameEvent
        {
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            while (true)
            {
                var frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer)
                    .WaitAsync(TimeSpan.FromSeconds(10));
                string alias = ConnectionProtocol.ReadOpcode(frame);
                if (Jondo.Unity.Protocol.Game.Wire.GameBindings.StableName(alias ?? "") == typeof(T).Name)
                    return Assert.IsType<T>(codec.Decode(frame).Content);
            }
        }

        private static long[] Replies(NpcDialogQuestionEvent question)
            => question.VisibleReplies.Select(r => (long)r.ReplyId).ToArray();
    }
}
