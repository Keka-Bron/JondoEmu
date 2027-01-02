using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.World.Content
{
    /// <summary>
    /// The gates of a dungeon's room that the party itself opens (content/maps/room_gates.json): by standing on
    /// slabs, or by winning the room. The Great Ougaa's Temple has both.
    /// </summary>
    public static class RoomGateContent
    {
        public const string AuthoredFile = "maps/room_gates.json";

        /// <summary>A gate of a room: its element, the cell of the door it shuts, and the slabs that open it, each
        /// held by somebody; with none, whoever wins the room opens it.</summary>
        /// <param name="ShutsAfter">How many seconds it still stands open once nobody keeps it so.</param>
        public sealed record Gate(long Map, int Element, int Door, int[] Slabs, int ShutsAfter);

        public static IReadOnlyList<Gate> Load(string? path)
            => string.IsNullOrEmpty(path) || !File.Exists(path) ? [] : Parse(File.ReadAllText(path));

        public static IReadOnlyList<Gate> Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var gates = new List<Gate>();
            foreach (var entry in doc.RootElement.GetProperty("gates").EnumerateArray())
            {
                var gate = new Gate(entry.GetProperty("map").GetInt64(), entry.GetProperty("element").GetInt32(), entry.GetProperty("door").GetInt32(),
                    entry.TryGetProperty("slabs", out var slabs) ? slabs.EnumerateArray().Select(c => c.GetInt32()).ToArray() : [],
                    entry.GetProperty("shutsAfter").GetInt32());
                if (gate.Map <= 0 || gate.Element <= 0 || gate.ShutsAfter < 0 || gate.Slabs.Append(gate.Door).Any(c => !MapGeometry.IsValid(c))
                    || gate.Slabs.Append(gate.Door).Distinct().Count() != gate.Slabs.Length + 1
                    || gates.Any(g => g.Map == gate.Map && (g.Element == gate.Element || g.Door == gate.Door)))
                    throw new InvalidDataException($"The gate {gate.Element} of {gate.Map} is badly written.");
                gates.Add(gate);
            }
            return gates;
        }
    }
}
