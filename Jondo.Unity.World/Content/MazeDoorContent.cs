using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.World.Content
{
    /// <summary>
    /// The labyrinths whose rooms have four doors that open and shut as they are crossed
    /// (content/maps/maze_doors.json): the Dragon Pig's.
    /// </summary>
    /// <remarks>
    /// Its keeper explains it (784's line 3219): «les portes de chaque salle se referment après chaque
    /// passage ... si tu cherches à progresser dans une direction, les portes se fermeront derrière et
    /// devant toi, tu devras en permanence changer de direction», and other adventurers «peuvent ouvrir
    /// les portes de ta salle». So a room has one pair of doors open at a time, for everybody in it, and
    /// whoever comes in by one pair shuts it and opens the other.
    /// </remarks>
    public static class MazeDoorContent
    {
        public const string AuthoredFile = "maps/maze_doors.json";

        /// <summary>The doors in the order the file names them; the opposite of one is two further on.</summary>
        public static readonly string[] Sides = { "up", "right", "down", "left" };

        /// <summary>One door of every room: its element's graphic, the cell that leads on, the cells its
        /// leaves stand on and where one comes out of it.</summary>
        public sealed record Door(int Gfx, int Passage, int[] Leaves, int Lands);

        public sealed class Maze
        {
            public string Name { get; init; } = "";
            /// <summary>The rooms by rows; a door of the last room of a line leads to the first one.</summary>
            public long[][] Rooms { get; init; } = Array.Empty<long[]>();
            public Door[] Doors { get; init; } = Array.Empty<Door>();
            /// <summary>Whether the doors up and down are the ones open before anybody comes.</summary>
            public bool UpAndDownFirst { get; init; }

            /// <summary>The room behind that side of a room, and the room's own place; zero for a map of no room.</summary>
            public long Next(long map, int side)
            {
                for (int y = 0; y < Rooms.Length; y++)
                {
                    int x = Array.IndexOf(Rooms[y], map);
                    if (x < 0) continue;
                    int dx = side == 1 ? 1 : side == 3 ? -1 : 0, dy = side == 2 ? 1 : side == 0 ? -1 : 0;
                    var row = Rooms[(y + dy + Rooms.Length) % Rooms.Length];
                    return row[(x + dx + row.Length) % row.Length];
                }
                return 0;
            }

            /// <summary>The cells that lead from one room to another: each door's, and the floor beyond it.</summary>
            public IEnumerable<FloorPassage> Passages(Func<long, Door, IEnumerable<int>> beyond)
                => from row in Rooms
                   from map in row
                   from side in Enumerable.Range(0, Doors.Length)
                   from cell in beyond(map, Doors[side]).Prepend(Doors[side].Passage)
                   select new FloorPassage
                   {
                       SourceMapId = map, SourceCell = cell,
                       DestinationMapId = Next(map, side), DestinationCell = Doors[(side + 2) % 4].Lands,
                       Criterion = "",
                   };
        }

        public static IReadOnlyList<Maze> Load(string? path)
            => string.IsNullOrEmpty(path) || !File.Exists(path) ? Array.Empty<Maze>() : Parse(File.ReadAllText(path));

        public static IReadOnlyList<Maze> Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var mazes = new List<Maze>();
            foreach (var entry in doc.RootElement.GetProperty("mazes").EnumerateArray())
            {
                string name = entry.GetProperty("name").GetString() ?? "";
                var rooms = entry.GetProperty("rooms").EnumerateArray()
                                 .Select(row => row.EnumerateArray().Select(map => map.GetInt64()).ToArray()).ToArray();
                if (rooms.Length == 0 || rooms.Any(row => row.Length != rooms[0].Length || row.Length == 0)
                    || rooms.SelectMany(row => row).Distinct().Count() != rooms.Length * rooms[0].Length)
                    throw new InvalidDataException($"The rooms of «{name}» are no rectangle of different maps.");
                var doors = Sides.Select(side =>
                {
                    var door = entry.GetProperty("doors").GetProperty(side);
                    var read = new Door(door.GetProperty("gfx").GetInt32(), door.GetProperty("passage").GetInt32(),
                        door.GetProperty("leaves").EnumerateArray().Select(c => c.GetInt32()).ToArray(), door.GetProperty("lands").GetInt32());
                    if (read.Gfx <= 0 || read.Leaves.Length == 0 || !read.Leaves.Contains(read.Passage) || read.Leaves.Contains(read.Lands)
                        || read.Leaves.Append(read.Lands).Any(c => !MapGeometry.IsValid(c)))
                        throw new InvalidDataException($"The door «{side}» of «{name}» is badly written.");
                    return read;
                }).ToArray();
                string first = entry.GetProperty("openFirst").GetString() ?? "";
                if (first is not ("upAndDown" or "leftAndRight")) throw new InvalidDataException($"«{name}» opens no pair of doors first.");
                mazes.Add(new Maze { Name = name, Rooms = rooms, Doors = doors, UpAndDownFirst = first == "upAndDown" });
            }
            return mazes;
        }
    }
}
