using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Maps;
using static Jondo.Unity.World.Content.InteractiveTriggerContent;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The doors of the labyrinths in content/maps/maze_doors.json (<see cref="MazeDoorContent"/>): they are
/// gates like any other (<see cref="InteractiveTriggers"/>), moved by whoever crosses them.
/// </summary>
internal static class MazeDoors
{
    private static readonly object Sync = new();
    private static IReadOnlyList<MazeDoorContent.Maze>? _mazes;

    internal static IReadOnlyList<MazeDoorContent.Maze> All
    {
        get
        {
            lock (Sync) return _mazes ??= MazeDoorContent.Load(Paths.ContentFile(MazeDoorContent.AuthoredFile));
        }
    }

    internal static void Forget()
    {
        lock (Sync) _mazes = null;
    }

    /// <summary>Every door of every room as a gate, and whether it starts open. One whose map lacks the element is left out.</summary>
    internal static List<(Target Target, bool OpenFirst)> Doors()
    {
        var doors = new List<(Target, bool)>();
        foreach (var maze in All)
            foreach (long map in maze.Rooms.SelectMany(row => row))
                for (int side = 0; side < maze.Doors.Length; side++)
                    if (ElementOf(map, maze.Doors[side]) is > 0 and var element)
                        doors.Add((new Target(map, element, maze.Doors[side].Leaves, []), side % 2 == 0 == maze.UpAndDownFirst));
        return doors;
    }

    /// <summary>
    /// Somebody goes from one room of a maze to the next: there, the pair of doors he comes in by is shut and the
    /// other one opens, before he sees the room. Nothing for any other passage.
    /// </summary>
    internal static async Task CrossAsync(long from, long to)
    {
        var maze = All.FirstOrDefault(m => m.Rooms.Any(row => row.Contains(from)));
        if (maze == null) return;
        int side = Enumerable.Range(0, maze.Doors.Length).FirstOrDefault(s => maze.Next(from, s) == to, -1);
        if (side < 0) return;
        await InteractiveTriggers.SetAsync(to, maze.Doors.Select((door, at) =>
            (ElementOf(to, door), at % 2 == side % 2 ? InteractiveTriggers.ClosedState : InteractiveTriggers.OpenState)).ToArray());
    }

    /// <summary>
    /// The cells that lead on. The client lets one walk past an open door: the floor beyond leads on too, and whether
    /// or not the door has shut meanwhile, or whoever was past it would have no way back.
    /// </summary>
    internal static List<FloorPassage> Passages() => All.SelectMany(maze => maze.Passages((map, door) => Beyond(maze, map, door))).ToList();

    private static HashSet<int> Beyond(MazeDoorContent.Maze maze, long map, MazeDoorContent.Door door)
    {
        if (!MapManager.WalkableCells.TryGetValue(map, out var walkable)) return [];
        var floor = walkable.Except(maze.Doors.SelectMany(d => d.Leaves)).ToHashSet();
        var inside = Reach(floor, maze.Doors.Select(d => MapManager.GetNearestWalkableCell(map, d.Lands)));
        floor.UnionWith(door.Leaves);
        return Reach(floor, [door.Passage]).Except(inside).Except(door.Leaves).ToHashSet();
    }

    /// <summary>
    /// Whether a walk gets past the doors of a maze's room by the doorways only: the floor beyond leads on even behind
    /// a door that is shut, so a walk from the room's side has to cross the doorway, which a shut door does not let it.
    /// </summary>
    internal static bool MayWalk(long map, int from, IReadOnlyList<int> cells)
    {
        var maze = All.FirstOrDefault(m => m.Rooms.Any(row => row.Contains(map)));
        if (maze == null) return true;
        foreach (var door in maze.Doors)
        {
            var beyond = Beyond(maze, map, door);
            int before = from;
            foreach (int cell in cells)
            {
                if (beyond.Contains(cell) && !beyond.Contains(before) && !door.Leaves.Contains(before)) return false;
                before = cell;
            }
        }
        return true;
    }

    /// <summary>The cells one walks to, in eight directions; a slanted step wants one of the two cells beside it.</summary>
    internal static HashSet<int> Reach(IReadOnlySet<int> floor, IEnumerable<int> from)
    {
        var seen = from.ToHashSet();
        var open = new Queue<int>(seen);
        while (open.TryDequeue(out int cell))
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int next = MapGeometry.PointToCell(x + dx, y + dy);
                    if (!floor.Contains(next)) continue;
                    if (dx != 0 && dy != 0 && !floor.Contains(MapGeometry.PointToCell(x + dx, y))
                                           && !floor.Contains(MapGeometry.PointToCell(x, y + dy))) continue;
                    if (seen.Add(next)) open.Enqueue(next);
                }
        }
        return seen;
    }

    private static int ElementOf(long map, MazeDoorContent.Door door)
        => Interactives.ElementsOf(map).FirstOrDefault(element => element.Gfx == door.Gfx).Id;
}
