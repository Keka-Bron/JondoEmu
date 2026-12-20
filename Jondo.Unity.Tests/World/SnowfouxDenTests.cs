using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Snowfoux Den as the game has it (Dofus pour les noobs, «Tanière Givrefoux»): four fight
    /// rooms, then a transition room where Givrihaltès lets the party fight Tengu Snowfoux alone or
    /// Tengu and Fuji Snowfoux together, each in its own room. The Tengu-alone route passes through the
    /// Path to the Petrified Forest before the exit.
    /// </summary>
    [Collection("MapManager")]
    public sealed class SnowfouxDenTests
    {
        private const long Entrance = 59510784, FourthRoom = 59514880, Transition = 59516928,
                           TenguRoom = 205787160, TenguFujiRoom = 205916168, ForestPath = 59517952, ExitRoom = 59518976;
        private const int Tengu = 2967, Fuji = 3234, Givrihaltes = 1385;

        private static void Load()
        {
            if (MapManager.GetMapInfo(Transition) == null) MapManager.Initialize();
            DungeonManager.Initialize();
        }

        [Fact]
        public void The_fourth_room_leads_to_the_transition_and_each_boss_room_to_the_exit()
        {
            Load();
            var den = DungeonManager.Get(58)!;
            Assert.Equal(4, den.Rooms.Count);
            Assert.Equal(FourthRoom, den.Rooms[^1]);
            Assert.Empty(den.Bosses);
            Assert.Same(den, DungeonManager.AtEntrance(Entrance));
            Assert.Equal(Transition, DungeonHandler.AfterAWinIn(0, FourthRoom).Map);
            Assert.False(DungeonManager.IsRoom(Transition));

            foreach (var (room, bosses) in new[] { (TenguRoom, new[] { Tengu }), (TenguFujiRoom, new[] { Tengu, Fuji }) })
            {
                var dungeon = DungeonManager.OfRoom(room)!;
                Assert.Equal(bosses, dungeon.Bosses);
                Assert.Equal(room, dungeon.LastRoom);
                Assert.Equal(room == TenguRoom ? ForestPath : ExitRoom, DungeonHandler.AfterAWinIn(0, room).Map);
            }
        }

        /// <summary>
        /// The run goes on through the transition room: the den's checkpoint can hold it, so Resume
        /// takes the party back to Givrihaltès, and a defeat against either boss sends the party to
        /// the den's door with the choice still to make.
        /// </summary>
        [Fact]
        public void The_boss_rooms_keep_the_dens_checkpoint_and_a_defeat_goes_back_to_its_door()
        {
            Load();
            var den = DungeonManager.Get(58)!;
            Assert.Equal(Transition, DungeonManager.ChoiceRoom(den));
            foreach (var room in new[] { TenguRoom, TenguFujiRoom })
            {
                var boss = DungeonManager.OfRoom(room)!;
                Assert.Same(den, DungeonManager.ChosenFrom(boss));
                Assert.Equal(0, DungeonManager.ChoiceRoom(boss));
                Assert.Equal(Entrance, DungeonHandler.RecordFightProgress(0, room, won: false));
                Assert.Equal(0, DungeonHandler.RecordFightProgress(0, room, won: true));
            }
            Assert.Null(DungeonManager.ChosenFrom(den));
        }

        /// <summary>«Fuji remplace la Kami Givrefoux dans le combat» (Dofus pour les noobs).</summary>
        [Fact]
        public void The_verified_forest_path_has_two_native_holes_to_the_outside()
        {
            Load();
            Interactives.Initialize();
            TeleportManager.Initialize();
            Assert.True(TeleportManager.TryGet(ForestPath, 458460, out var first));
            Assert.Equal(247, first.SourceCellId);
            Assert.Equal(ExitRoom, first.DestinationMapId);
            Assert.True(TeleportManager.TryGet(ExitRoom, 458461, out var second));
            Assert.Equal(288, second.SourceCellId);
            Assert.Equal(60031488L, second.DestinationMapId);
        }

        [Fact]
        public void Tengu_comes_with_the_kami_and_fuji_takes_her_place()
        {
            Load();
            MobSpawnManager.EnsureMonsterData();
            var alone = MobSpawnManager.RecomposeDungeonRoom(TenguRoom)!;
            Assert.Equal(new[] { Tengu, 2982, 2891, 2888 }, alone.Members.Select(m => m.Monster.Id));
            var both = MobSpawnManager.RecomposeDungeonRoom(TenguFujiRoom)!;
            Assert.Equal(new[] { Tengu, Fuji, 2891, 2888 }, both.Members.Select(m => m.Monster.Id));
        }

        [Fact]
        public void Givrihaltes_offers_both_boss_rooms_in_the_transition_room()
        {
            var tree = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile)).Rows
                .Select(r => r.Value.Value).Single(d => d.NpcId == Givrihaltes && d.MapId == Transition);
            Assert.Equal(8988, tree.Opening);
            var goesTo = tree.Lines.SelectMany(l => l.Choices).Where(c => c.TeleportsTo != 0)
                .Select(c => c.TeleportsTo).OrderBy(m => m);
            Assert.Equal(new[] { TenguRoom, TenguFujiRoom }.OrderBy(m => m), goesTo);
        }
    }
}
