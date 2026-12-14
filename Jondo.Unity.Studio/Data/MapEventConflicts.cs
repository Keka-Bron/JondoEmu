using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Data
{
    /// <summary>Checks the same plate-gate conflicts as the running server without changing either file.</summary>
    internal static class MapEventConflicts
    {
        internal static InteractiveTriggerContent.Definitions ReadCrossMap(string triggers, string gates)
            => InteractiveTriggerContent.Parse(
                File.Exists(triggers) ? File.ReadAllText(triggers) : """{"triggers":[]}""",
                File.Exists(gates) ? File.ReadAllText(gates) : """{"gates":[]}""");

        internal static void Validate(InteractiveTriggerContent.Definitions definitions, string plateJson)
        {
            using var document = JsonDocument.Parse(plateJson);
            var plates = new Dictionary<long, (int Lever, int[] Elements, int[] Obstacles, int[] Plates)>();
            foreach (var row in document.RootElement.GetProperty("gates").EnumerateArray())
            {
                long map = row.GetProperty("map").GetInt64();
                int[] elements = Ints(row, "elements");
                int[] obstacles = Ints(row, "obstacles");
                int[] cells = Ints(row, "plates");
                int lever = row.TryGetProperty("lever", out var value) ? value.GetInt32() : 0;
                if (map > 0 && cells.Length > 0 && (elements.Length > 0 || obstacles.Length > 0))
                    plates[map] = (lever, elements, obstacles, cells);
            }
            foreach (var target in definitions.Targets)
                if (plates.TryGetValue(target.Map, out var plate) &&
                    InteractiveTriggerContent.ConflictsWithPlate(target, target.Map, plate.Lever,
                        plate.Elements, plate.Obstacles, plate.Plates))
                    throw new InvalidDataException($"Target {target.Map}:{target.Element} conflicts with a plate gate.");
        }

        private static int[] Ints(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
                ? value.EnumerateArray().Select(v => v.GetInt32()).ToArray()
                : Array.Empty<int>();
    }
}
