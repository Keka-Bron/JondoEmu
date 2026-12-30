using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    [Collection("MapManager")]
    public sealed class KardorimExitTests
    {
        private const long BossRoom = 152834048, ExitRoom = 152835072, Outside = 153881600;

        private static void Load()
        {
            if (MapManager.GetMapInfo(ExitRoom) == null) MapManager.Initialize();
            DungeonManager.Initialize();
        }

        [Fact]
        public async Task Winning_the_boss_loads_the_exit_room_on_cell_382()
        {
            Load();
            const long account = 8_923_000_031;
            long character = DatabaseManager.CreateCharacter(account, 1, "Kardorim-Salida", 5, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, BossRoom, 300, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(account, character, BossRoom);
                await FinishFightAsync(pipe, character, won: true);

                Assert.False(pipe.Session.State.IsInFight);
                Assert.Equal(ExitRoom, pipe.Session.State.MapId);
                Assert.Equal(382, pipe.Session.State.CellId);
                Assert.Equal(ExitRoom, Number(await LoadMapAsync(pipe), 2));
                Assert.False(DungeonManager.IsRoom(ExitRoom));
                Assert.False(DungeonHandler.IsBossRoom(ExitRoom));
                Assert.Equal(Outside, DungeonManager.WayOut(DungeonManager.Get(90)!));
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, account);
            }
        }

        [Fact]
        public async Task Boss_defeat_returns_to_the_guardian_and_the_saved_room_survives_reconnect()
        {
            const long account = 8_923_000_034, resume = 24967;
            Load();
            Npcs.Initialize();
            DungeonDoor.Initialize();
            var dungeon = DungeonManager.Get(90)!;
            var guardian = Assert.Single(Npcs.OnMap(Outside), n => n.NpcId == 2907);
            long character = DatabaseManager.CreateCharacter(account, 1, "Kardorim-Reprise", 5, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, BossRoom, 300, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                Assert.Equal(0, DungeonHandler.ResumeReply(guardian.NpcId, Outside, character));
                await using (var defeated = await ClientPipe.OpenAsync(account, character, BossRoom))
                {
                    await FinishFightAsync(defeated, character, won: false);
                    Assert.Equal(Outside, defeated.Session.State.MapId);
                    Assert.Equal(Outside, Number(await LoadMapAsync(defeated), 2));
                }

                Assert.Equal(Outside, DatabaseManager.MapOfOffline(character));
                Assert.Equal(BossRoom, DungeonProgress.SavedRoom(character, dungeon));
                Assert.Equal(0, DungeonHandler.ResumeReply(guardian.NpcId, Outside, character + 1));

                await using var resumed = await ClientPipe.OpenAsync(account, character, Outside);
                resumed.Session.State.CharacterLevel = 5;
                using (SessionContext.Push(resumed.Session))
                {
                    Assert.Empty(Equipment.All(resumed.Session));
                    await NpcHandler.InteractAsync(resumed.Session, new(Npcs.Talk, Outside, checked((int)guardian.ContextualId)));
                    await resumed.Next(Op.Ioc);
                    var options = ProtoMessage.Parse(await resumed.Next(Op.Ios)).Fields;
                    Assert.Contains(options, f => f.FieldNumber == 2 && Number(f.BytesValue, 1) == resume);

                    await NpcHandler.ReplyAsync(resumed.Session, new(checked((int)resume)));
                    await resumed.Next(Op.Kld);
                    Assert.Equal(BossRoom, Number(await LoadMapAsync(resumed), 2));
                    Assert.Equal(BossRoom, resumed.Session.State.MapId);
                    Assert.False(NpcHandler.IsDialogueOpen(resumed.Session));
                    Assert.Empty(Equipment.All(resumed.Session));
                }

                await FinishFightAsync(resumed, character, won: true);
                Assert.Equal(ExitRoom, Number(await LoadMapAsync(resumed), 2));
                Assert.Equal(0, DungeonProgress.SavedRoom(character, dungeon));
                Assert.Equal(0, DungeonHandler.ResumeReply(guardian.NpcId, Outside, character));
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, account);
            }
        }

        private static async Task FinishFightAsync(ClientPipe pipe, long character, bool won)
        {
            var fight = new FightInstance(character, BossRoom);
            fight.AddPlayer(new Fighter { Id = character, TeamId = 0, CellId = 300,
                Level = 5, MaxHP = 100, CurrentHP = won ? 100 : 0 });
            fight.AddMonster(new Fighter { Id = -1, TeamId = 1, CellId = 314,
                MonsterId = 4051, IsMonster = true, Level = 1, MaxHP = 1, CurrentHP = won ? 0 : 1 });
            pipe.Session.State.IsInFight = true;
            pipe.Session.State.RoleplayMapId = BossRoom;
            pipe.Session.State.RoleplayCellId = 300;

            using (SessionContext.Push(pipe.Session))
            {
                var finish = typeof(FightHandler).GetMethod("TerminarParaUnoAsync",
                    BindingFlags.Static | BindingFlags.NonPublic)!;
                await (Task)finish.Invoke(null, new object[] { pipe.Session, fight, won, won })!;
            }
        }

        private static async Task<byte[]> LoadMapAsync(ClientPipe pipe)
        {
            while (true)
            {
                var (op, body) = await pipe.NextAny();
                if (op == Op.Jru) return body;
            }
        }

        [Fact]
        public async Task The_npcs_explicit_exit_reply_closes_the_dialogue_then_loads_the_outside()
        {
            const long reply = 24994; // The way out his written opening offers.
            Load();
            Npcs.Initialize();
            var npc = Assert.Single(Npcs.OnMap(ExitRoom), n => n.NpcId == 2936);
            Assert.Contains(reply, Npcs.TemplateOf(npc.NpcId)!.Replies);
            await using var pipe = await ClientPipe.OpenAsync(8_923_000_032, 8_923_100_032, ExitRoom);
            using (SessionContext.Push(pipe.Session))
            {
                await NpcHandler.InteractAsync(pipe.Session, new(Npcs.Talk, ExitRoom, checked((int)npc.ContextualId)));
                await pipe.Next(Op.Ioc);
                var question = await pipe.Next(Op.Ios);
                Assert.Contains(ProtoMessage.Parse(question).Fields, f => f.FieldNumber == 2
                    && Number(f.BytesValue, 1) == reply);
                Assert.Equal(ExitRoom, pipe.Session.State.MapId);

                await NpcHandler.ReplyAsync(pipe.Session, new(checked((int)reply)));
                Assert.Equal(1, Number(await pipe.Next(Op.Kld), 1));
                await pipe.Next(Op.Jsd);
                Assert.Equal(Outside, Number(await pipe.Next(Op.Jru), 2));
                Assert.Equal(Outside, pipe.Session.State.MapId);
                Assert.False(NpcHandler.IsDialogueOpen(pipe.Session));
            }
        }

        [Theory]
        [InlineData(24994)]
        [InlineData(24997)]
        [InlineData(25000)]
        [InlineData(25001)]
        public void All_four_template_exit_replies_lead_outside(long reply)
        {
            Load();
            Npcs.Initialize();
            Assert.Contains(reply, Npcs.TemplateOf(2936)!.Replies);
            Assert.Equal(Outside, DungeonHandler.ExitForReply(2936, ExitRoom, reply));
        }

        [Theory]
        [InlineData(2936, ExitRoom, 24993)] // Learn about him.
        [InlineData(2936, ExitRoom, 25015)] // Milimilou's crypt.
        [InlineData(2907, ExitRoom, 25001)] // Another NPC.
        [InlineData(2936, BossRoom, 25001)]
        [InlineData(2936, Outside, 25001)]
        public void Only_Kardorims_exit_replies_in_his_exit_room_choose_the_outside(int npc, long map, long reply)
        {
            Load();
            Assert.Equal(0, DungeonHandler.ExitForReply(npc, map, reply));
        }

        [Fact]
        public async Task The_map_panels_exit_also_leaves_the_post_boss_room()
        {
            Load();
            await using var pipe = await ClientPipe.OpenAsync(8_923_000_033, 8_923_100_033, ExitRoom);
            using (SessionContext.Push(pipe.Session))
            {
                pipe.Session.State.IsInFight = true;
                Assert.False(await DungeonHandler.LeaveAsync(pipe.Session));
                Assert.Equal(ExitRoom, pipe.Session.State.MapId);
                pipe.Session.State.IsInFight = false;
                Assert.True(await DungeonHandler.LeaveAsync(pipe.Session));
                Assert.Equal(Outside, pipe.Session.State.MapId);
            }
        }

        [Theory]
        [InlineData(152833024, BossRoom)] // Kardorim's fourth room still leads to the boss.
        [InlineData(Outside, 0)]
        public void Other_victory_routes_keep_their_destination_and_default_cell(long room, long expected)
        {
            Load();
            Assert.Equal((expected, TeleportHandler.MapCentre), DungeonHandler.AfterAWinIn(0, room));
        }

        [Fact]
        public void Royal_Gobball_leads_to_the_exit_room_where_Rotable_waits()
        {
            // The Royal Gobball's Court has an exit room like the other dungeons: Rotable the
            // Shepherd (173) stands there with «Leave the Royal Gobball's Court.» (10533).
            Load();
            Assert.Equal((121375235L, 232), DungeonHandler.AfterAWinIn(0, 121374211));
        }

        [Theory]
        [InlineData(87033346, 87034370, 400, 6459, 65567, 82314753)]
        [InlineData(96209922, 96210946, 300, 777, 13401, 88082705)]
        public void Key_Master_dungeons_reach_their_quest_exit_and_guardian(
            long boss, long room, int cell, int guardian, long reply, long outside)
        {
            Load();
            Assert.Equal((room, cell), DungeonHandler.AfterAWinIn(0, boss));
            Assert.Equal(outside, DungeonHandler.ExitForReply(guardian, room, reply));
        }

        private static long Number(byte[] body, int field)
            => ProtoMessage.Parse(body).Fields.FirstOrDefault(f => f.FieldNumber == field && f.WireType == 0)?.VarIntValue ?? 0;
    }
}
