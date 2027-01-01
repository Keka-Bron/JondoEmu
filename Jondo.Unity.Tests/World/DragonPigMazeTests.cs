using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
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
        private const int Fwed = 784, Up = 186, Right = 177, Down = 402, Left = 367;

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

            await MazeDoors.CrossAsync(start, below);
            Assert.Equal(0, Through(below, Up));
            Assert.Equal(0, Through(below, Down));
            Assert.Equal(beside, Through(below, Right));
            Assert.Equal(maze.Rooms[1][4], Through(below, Left));
            Assert.Equal(below, Through(start, Down));   // the room left stays as it was

            await MazeDoors.CrossAsync(below, beside);
            Assert.Equal(maze.Rooms[2][1], Through(beside, Down));
            Assert.Equal(0, Through(beside, Left));
            // Any other passage moves nothing.
            await MazeDoors.CrossAsync(Slabs, below);
            Assert.Equal(beside, Through(below, Right));
        }

        [Fact]
        public async Task Two_players_in_one_room_never_shut_each_other_in()
        {
            Load();
            var maze = MazeDoors.All[0];
            long room = maze.Rooms[1][1];
            bool Open(int side) => Through(room, maze.Doors[side].Passage) != 0;
            await MazeDoors.CrossAsync(maze.Rooms[0][1], room);   // one comes down, and walks to the right
            Assert.True(Open(1) && Open(3) && !Open(0) && !Open(2));
            await MazeDoors.CrossAsync(maze.Rooms[1][0], room);   // the other comes in by the left before he is there
            Assert.True(Open(0) && Open(2) && !Open(1) && !Open(3));
            // He stands in the doorway that has just shut: he steps back in, and goes on by another.
            var floor = MapManager.WalkableCells[room].Except(maze.Doors[1].Leaves).Except(maze.Doors[3].Leaves).ToHashSet();
            Assert.Contains(Up, MazeDoors.Reach(floor, [Right]));
            // One who follows through the same door finds it as the first did.
            await MazeDoors.CrossAsync(maze.Rooms[1][0], room);
            Assert.True(Open(0) && Open(2));
        }

        [Fact]
        public void The_floor_beyond_a_door_leads_on_in_the_labyrinth_only_and_not_from_the_room_s_side_of_a_shut_door()
        {
            Load();
            var maze = MazeDoors.All[0];
            var rooms = maze.Rooms.SelectMany(row => row).ToHashSet();
            var ways = MazeDoors.Passages();
            Assert.All(ways, way => Assert.True(rooms.Contains(way.SourceMapId) && rooms.Contains(way.DestinationMapId)));
            Assert.Equal(ways.Count, ways.Select(way => (way.SourceMapId, way.SourceCell)).Distinct().Count());
            Assert.True(MazeDoors.MayWalk(Slabs, 303, [303, 300]));   // no room of a maze: nothing to say
            foreach (long room in rooms)
            {
                var bare = MapManager.WalkableCells[room].Except(maze.Doors.SelectMany(d => d.Leaves)).ToHashSet();
                int inside = MapManager.GetNearestWalkableCell(room, maze.Doors[2].Lands);
                for (int pair = 0; pair < 2; pair++)
                {
                    // With that pair open, one walks from the floor to its doors, and to nothing that the other pair leads to.
                    var floor = bare.Concat(maze.Doors.Where((_, at) => at % 2 == pair).SelectMany(d => d.Leaves)).ToHashSet();
                    var reached = MazeDoors.Reach(floor, [inside]);
                    var shut = maze.Doors.Select((_, side) => side).Where(side => side % 2 != pair).Select(side => maze.Next(room, side)).ToHashSet();
                    Assert.DoesNotContain(ways, way => way.SourceMapId == room && shut.Contains(way.DestinationMapId) && reached.Contains(way.SourceCell));
                }
                // Nor by a walk that leaves the doorway out, as a client's own would not.
                foreach (var way in ways.Where(way => way.SourceMapId == room && !maze.Doors.Any(d => d.Passage == way.SourceCell)))
                {
                    var door = maze.Doors[Enumerable.Range(0, 4).First(side => maze.Next(room, side) == way.DestinationMapId)];
                    Assert.False(MazeDoors.MayWalk(room, inside, [inside, way.SourceCell]));
                    Assert.True(MazeDoors.MayWalk(room, inside, [inside, door.Passage, way.SourceCell]));
                    Assert.True(MazeDoors.MayWalk(room, way.SourceCell, [way.SourceCell, door.Passage]));
                }
            }
        }

        [Fact]
        public async Task A_shut_doorway_stops_the_walk_to_the_floor_beyond_it()
        {
            Load();
            var maze = MazeDoors.All[0];
            long room = maze.Rooms[1][1];
            int beyond = MazeDoors.Passages().First(way => way.SourceMapId == room && way.DestinationMapId == maze.Next(room, 0) && way.SourceCell != Up).SourceCell;
            bool Stopped() => WorldMoveHandler.CrossesClosedGate([215, Up, beyond], 215, cell => InteractiveTriggers.IsBlocked(room, cell));
            Assert.False(Stopped());
            await MazeDoors.CrossAsync(maze.Rooms[0][1], room);      // somebody comes down, and it shuts
            Assert.True(Stopped());
            Assert.Equal(maze.Next(room, 0), Through(room, beyond)); // and whoever was past it goes on
        }

        [Fact]
        public void Nobody_ever_stands_where_there_is_no_way_off_whichever_doors_are_open()
        {
            Load();
            var maze = MazeDoors.All[0];
            var caught = new List<string>();
            var slabs = Enumerable.Range(0, 560).Where(cell => TeleportManager.TryGetCellTrigger(Slabs, cell, out _)).ToHashSet();
            foreach (long room in maze.Rooms.SelectMany(row => row))
            {
                var bare = MapManager.WalkableCells[room].Except(maze.Doors.SelectMany(d => d.Leaves)).ToHashSet();
                var floors = new[] { 0, 1 }.Select(pair => bare.Concat(maze.Doors.Where((_, at) => at % 2 == pair).SelectMany(d => d.Leaves)).ToHashSet()).ToArray();
                // Wherever one comes in, by a door or from a slab, and wherever he walks while others swap the doors.
                var places = maze.Doors.Select(d => MapManager.GetNearestWalkableCell(room, d.Lands))
                    .Concat(slabs.Select(s => TeleportManager.TryGetCellTrigger(Slabs, s, out var way) && way.DestinationMapId == room
                                              ? MapManager.GetNearestWalkableCell(room, way.DestinationCellId) : -1).Where(c => c >= 0)).ToHashSet();
                for (int before = 0; before != places.Count;)
                {
                    before = places.Count;
                    foreach (var floor in floors) places.UnionWith(MazeDoors.Reach(floor, places));
                }
                foreach (int cell in places)
                    for (int pair = 0; pair < 2; pair++)
                    {
                        var shut = maze.Doors.Where((_, at) => at % 2 != pair).SelectMany(d => d.Leaves).ToHashSet();
                        var to = MazeDoors.Reach(floors[pair], [cell]);
                        if (to.Count < 2 || !to.Any(c => !shut.Contains(c) && TeleportManager.TryGetCellTrigger(room, c, out _)))
                            caught.Add($"{room}: {cell}, with {(pair == 0 ? "up and down" : "left and right")} open");
                    }
            }
            var hall = MapManager.WalkableCells[Slabs];
            foreach (int cell in MazeDoors.Reach(hall, [303]))
                if (!MazeDoors.Reach(hall, [cell]).Overlaps(slabs)) caught.Add($"{Slabs}: {cell}");
            Assert.True(caught.Count == 0, string.Join("\n", caught));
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
