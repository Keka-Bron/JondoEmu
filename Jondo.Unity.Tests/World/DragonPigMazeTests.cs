using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Dragon Pig's labyrinth, between the way in (72221696) and the den's door (72092676): its keeper took the
    /// keys at the way in and led straight to the den's first room (issue 557, dungeon 6).
    /// </summary>
    [Collection("MapManager")]
    public sealed class DragonPigMazeTests
    {
        private const long Entrance = 72221696, Slabs = 72089600, Middle = 72092676;
        private const int Fwed = 784, Up = 186, Right = 163, Down = 402, Left = 367;

        private static void Load()
        {
            MapManager.Initialize();
            Interactives.Initialize();
            MazeDoors.Forget();
            InteractiveTriggers.Forget();
            TeleportManager.Initialize();
            DungeonManager.Initialize();
        }

        private static long Through(long map, int cell)
            => TeleportManager.TryGetCellTrigger(map, cell, out var way) && !InteractiveTriggers.IsBlocked(map, cell) ? way.DestinationMapId : 0;

        [Fact]
        public void The_keys_are_taken_in_the_middle_room_and_only_shown_at_the_way_in()
        {
            Load();
            var den = DungeonManager.Get(6)!;
            Assert.Equal((Entrance, Middle), (den.EntranceMapId, den.DoorMapId));
            var atTheWayIn = NpcDialogues.For(Fwed, Entrance)!.Lines.SelectMany(l => l.Choices).ToList();
            Assert.Equal(Slabs, atTheWayIn.Single(c => c.Reply == 2847).TeleportsTo);
            Assert.DoesNotContain(atTheWayIn, c => c.Door is "key" or "keyring");
            var atTheDoor = NpcDialogues.For(Fwed, Middle)!.Lines.SelectMany(l => l.Choices).ToList();
            Assert.Equal(new[] { "key", "keyring", "keyring", "resume" }, atTheDoor.Where(c => c.Door.Length > 0).Select(c => c.Door));
            Assert.All(atTheDoor.Where(c => c.Door.Length > 0), c => Assert.Equal(6, c.Dungeon));
        }

        [Fact]
        public void The_slabs_lead_to_the_sixteen_rooms_of_the_rim()
        {
            Load();
            var maze = Assert.Single(MazeDoors.All);
            var rim = maze.Rooms.SelectMany((row, y) => row.Where((_, x) => x is 0 or 4 || y is 0 or 4)).OrderBy(m => m);
            Assert.Equal(rim, Enumerable.Range(0, 560).Select(cell => Through(Slabs, cell)).Where(m => m != 0).OrderBy(m => m));
        }

        [Fact]
        public async Task Whoever_comes_in_shuts_the_doors_he_came_by_and_opens_the_others()
        {
            Load();
            var maze = MazeDoors.All[0];
            long start = maze.Rooms[0][0], below = maze.Rooms[1][0], beside = maze.Rooms[1][1];
            // Before anybody comes, up and down.
            Assert.Equal(below, Through(start, Down));
            Assert.Equal(maze.Rooms[4][0], Through(start, Up));
            Assert.Equal(0, Through(start, Right));
            Assert.Equal(0, Through(start, Left));

            await MazeDoors.CrossAsync(start, Down, below);
            Assert.Equal(0, Through(below, Up));
            Assert.Equal(0, Through(below, Down));
            Assert.Equal(beside, Through(below, Right));
            Assert.Equal(maze.Rooms[1][4], Through(below, Left));
            Assert.Equal(below, Through(start, Down));   // the room left stays as it was

            await MazeDoors.CrossAsync(below, Right, beside);
            Assert.Equal(maze.Rooms[2][1], Through(beside, Down));
            Assert.Equal(0, Through(beside, Left));
            // Any other passage moves nothing.
            await MazeDoors.CrossAsync(Slabs, 300, below);
            Assert.Equal(beside, Through(below, Right));
        }

        [Fact]
        public void The_middle_room_is_reached_from_every_slab_and_every_landing_can_be_stood_on()
        {
            Load();
            var maze = MazeDoors.All[0];
            foreach (long map in maze.Rooms.SelectMany(row => row))
                foreach (var door in maze.Doors)
                    Assert.True(MapManager.GetNearestWalkableCell(map, door.Lands) is var near && (near == door.Lands || map == 72092674), $"{map}: {door.Lands}");
            foreach (long slab in Enumerable.Range(0, 560).Select(cell => Through(Slabs, cell)).Where(m => m != 0))
            {
                // A room as its doors stand when one comes in: up and down first, then by the pair one did not come by.
                var seen = new HashSet<(long Map, bool UpAndDown)> { (slab, true) };
                var open = new Queue<(long Map, bool UpAndDown)>(seen);
                while (open.Count > 0)
                {
                    var (map, upAndDown) = open.Dequeue();
                    foreach (int side in upAndDown ? new[] { 0, 2 } : new[] { 1, 3 })
                        if (seen.Add((maze.Next(map, side), !upAndDown))) open.Enqueue((maze.Next(map, side), !upAndDown));
                }
                Assert.Contains(seen, room => room.Map == Middle);
            }
        }
    }
}
