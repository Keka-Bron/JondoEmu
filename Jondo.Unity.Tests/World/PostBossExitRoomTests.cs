using System.Linq;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Dungeons whose catalogue named the post-boss room «Salida» as the way out, so leaving it led back
    /// into it, or shut the winners in with no border, interactive or NPC: the Cámara de los Maleficios
    /// (140), the Bastión de los Martilloseco (141), the White and Black Rats' dungeons (42, 43),
    /// Kharnotaurus's Lair (115), the Sylvan Refuge (142) and Kickroach's Lair (88). Winning the boss room loads that room, and
    /// its NPC and the map panel take the winners out to the entrance map.
    /// </summary>
    [Collection("MapManager")]
    public sealed class PostBossExitRoomTests
    {
        [Fact]
        public void Dark_court_starts_with_the_queen_and_uses_the_exit_after_the_waves()
        {
            DungeonManager.Initialize();
            DimensionDungeons.Forget();
            DungeonExitRooms.Forget();
            var court = DungeonManager.Get(83);
            Assert.NotNull(court);
            Assert.Equal(137101312L, Assert.Single(court!.Rooms));
            Assert.Equal(court.FirstRoom, court.LastRoom);
            Assert.Contains(3726, court.Bosses);
            Assert.True(DimensionDungeons.FightsInWaves(court.FirstRoom));
            Assert.False(DimensionDungeons.FightsInWaves(137102336L));
            Assert.Null(DungeonExitRooms.AfterBoss(137102336L));
            // The Queen also has a general dialogue. The exit needs her room-specific reply.
            var queen = NpcDialogues.For(2447, 137103360L);
            Assert.NotNull(queen);
            Assert.Equal(18283L, queen!.Opening);
            Assert.True(queen.Offers(21895L));
        }

        [Theory]
        [InlineData(83, 137101312L, 137103360L, 136056074L, 2447, 21895L)]
        [InlineData(140, 223875072L, 223875074L, 224660233L, 6946, 69743L)]
        [InlineData(141, 225185792L, 225185794L, 225313792L, 6847, 69193L)]
        [InlineData(42, 218632192L, 218632194L, 216402698L, 6612, 66726L)]
        [InlineData(43, 218894336L, 218894338L, 216927751L, 6614, 66779L)]
        [InlineData(115, 199495680L, 199495682L, 84411905L, 4975, 47164L)]
        [InlineData(142, 224137216L, 224137218L, 223350028L, 6807, 69096L)]
        [InlineData(88, 146670592L, 146538496L, 103549440L, 2767, 23569L)]
        [InlineData(71, 112203523L, 112204547L, 112460048L, 2008, 18021L)]
        public void The_salida_room_comes_after_the_boss_and_leads_out_to_the_entrance(
            int dungeonId, long bossRoom, long exitRoom, long entrance, int npc, long reply)
        {
            DungeonManager.Initialize();
            DungeonExitRooms.Forget();

            var room = DungeonExitRooms.AfterBoss(bossRoom);
            Assert.NotNull(room);
            Assert.Equal(dungeonId, room!.Dungeon);
            Assert.Equal(exitRoom, room.MapId);
            Assert.Equal(npc, room.Npc);
            Assert.Contains(reply, room.Replies);
            Assert.Same(room, DungeonExitRooms.At(exitRoom));

            var dungeon = DungeonManager.Get(dungeonId);
            Assert.NotNull(dungeon);
            Assert.Equal(entrance, DungeonManager.WayOut(dungeon!));
            Assert.NotEqual(exitRoom, DungeonManager.WayOut(dungeon!));
            Assert.Contains(bossRoom, dungeon!.Rooms);
        }

        [Theory]
        [InlineData(4975, 199495682L, 35690L, 47164L)]
        [InlineData(6807, 224137218L, 51493L, 69096L)]
        [InlineData(2767, 146538496L, 19687L, 23569L)]
        public void The_exit_room_npc_greets_the_winners_and_offers_the_way_out(int npc, long room, long greeting, long leave)
        {
            var tree = NpcDialogues.For(npc, room);
            Assert.NotNull(tree);
            Assert.Equal(greeting, tree!.Opening);
            Assert.True(tree.Offers(leave));
            Assert.Null(NpcDialogues.For(npc, room + 1));
        }

        /// <summary>
        /// An exit NPC with no written tree said only its template's last reply: Demena offered
        /// «Dejarla tranquila...» and no way out. Its exit reply now comes up front.
        /// </summary>
        [Theory]
        [InlineData(6946, 223875074L, 69743L)]
        [InlineData(6847, 225185794L, 69193L)]
        [InlineData(6612, 218632194L, 66726L)]
        [InlineData(6614, 218894338L, 66779L)]
        public void An_exit_npc_without_a_tree_offers_its_way_out(int npc, long room, long leave)
        {
            DungeonManager.Initialize();
            DungeonExitRooms.Forget();
            if (NpcDialogues.For(npc, room) != null) return;   // a written tree offers it itself

            Assert.Equal(leave, Jondo.Unity.Server.Handlers.DungeonHandler.ExitReplies(npc, room)[0]);
            Assert.Empty(Jondo.Unity.Server.Handlers.DungeonHandler.ExitReplies(npc, room + 1));
        }

        /// <summary>
        /// Rooms whose exit NPC is not there for every winner on purpose, or still under review.
        /// </summary>
        private static readonly int[] ExitNpcNotAlwaysThere =
        {
            91,   // Le Chuko: level 30 and up, which every winner of his ship is.
            131,  // Kumijo: the quest's own template stands in for him while «Quand les esprits s'échauffent» runs.
            139,  // Hell Mina: away while she is sent after Karnhell («Pas de fumée sans feu»).
            108, 109,   // under review: the Brotherhood towers' heart rooms have no NPC of the row.
            213, 214,   // Source (3.8): La Vagabunda (8088) is not placed yet, at her door either, so nobody gets in.
            219, 220,   // Source (3.8): Tiama (8102) and her Vengeance (8099) are not placed yet, nor La Decana at the door.
        };

        /// <summary>
        /// The exit room's NPC must stand there for every winner: Kanigroula, Funoroshi and the Ripper
        /// stood in theirs only during a quest, and everyone else who beat the boss was shut in.
        /// </summary>
        [Fact]
        public void Every_exit_room_npc_stands_in_the_room_for_every_winner()
        {
            var spawns = Jondo.Unity.World.Content.NpcSpawnContent.Load(
                Jondo.Unity.Launcher.Paths.WorldNpcsJson,
                Jondo.Unity.Launcher.Paths.ContentFile(Jondo.Unity.World.Content.NpcSpawnContent.AuthoredFile),
                null,
                Jondo.Unity.Launcher.Paths.WorldNpcsDerivedJson,
                Jondo.Unity.Launcher.Paths.ContentFile(Jondo.Unity.World.Content.NpcSpawnContent.OfficialFile));
            var always = spawns.Values.Where(s => string.IsNullOrWhiteSpace(s.Criterion))
                               .Select(s => (s.MapId, s.NpcId)).ToHashSet();

            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(
                Jondo.Unity.Launcher.Paths.ContentFile(DungeonExitRooms.File)));
            var rows = doc.RootElement.GetProperty("exits").EnumerateArray().ToList();
            Assert.NotEmpty(rows);

            var shutIn = rows.Where(r => r.GetProperty("npc").GetInt32() != 0
                                         && !ExitNpcNotAlwaysThere.Contains(r.GetProperty("dungeon").GetInt32())
                                         && !always.Contains((r.GetProperty("room").GetInt64(), r.GetProperty("npc").GetInt32())))
                             .Select(r => $"dungeon {r.GetProperty("dungeon").GetInt32()}: npc {r.GetProperty("npc").GetInt32()} not always on {r.GetProperty("room").GetInt64()}")
                             .ToList();
            Assert.Empty(shutIn);
        }
    }
}
