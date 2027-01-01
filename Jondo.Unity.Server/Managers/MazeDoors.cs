using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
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
    internal static async Task CrossAsync(long from, int cell, long to)
    {
        var maze = All.FirstOrDefault(m => m.Rooms.Any(row => row.Contains(from)));
        if (maze == null) return;
        int side = Array.FindIndex(maze.Doors, door => door.Passage == cell);
        if (side < 0 || maze.Next(from, side) != to) return;
        await InteractiveTriggers.SetAsync(to, maze.Doors.Select((door, at) =>
            (ElementOf(to, door), at % 2 == side % 2 ? InteractiveTriggers.ClosedState : InteractiveTriggers.OpenState)).ToArray());
    }

    private static int ElementOf(long map, MazeDoorContent.Door door)
        => Interactives.ElementsOf(map).FirstOrDefault(element => element.Gfx == door.Gfx).Id;
}
