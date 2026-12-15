using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.World.Content
{
    /// <summary>Validation and shared definitions for the authored cross-map lever format.</summary>
    public static class InteractiveTriggerContent
    {
        public const string TriggersFile = "interactives/interactive_triggers.json";
        public const string GatesFile = "interactives/interactive_gates.json";
        public const int MaxTimeoutSeconds = 4294967;

        public sealed record Target(long Map, int Element, int[] Obstacles, int[] Cells);
        public sealed record Action(Target Target, int State, int TimeoutSeconds);
        public sealed record Trigger(long Map, int Element, Action[] Targets);
        public sealed record Definitions(Trigger[] Triggers, Target[] Targets);

        /// <summary>Whether a shared target would interfere with an existing plate gate.</summary>
        public static bool ConflictsWithPlate(Target target, long map, int lever,
            IEnumerable<int> elements, IEnumerable<int> obstacles, IEnumerable<int> plates)
            => target.Map == map && (elements.Contains(target.Element) || lever == target.Element ||
                target.Cells.Concat(target.Obstacles).Intersect(obstacles.Concat(plates)).Any());

        public static Definitions Parse(string triggersJson, string gatesJson)
        {
            using var triggers = JsonDocument.Parse(triggersJson);
            using var gates = JsonDocument.Parse(gatesJson);
            var targets = new Dictionary<(long, int), Target>();
            foreach (var gate in gates.RootElement.GetProperty("gates").EnumerateArray())
            {
                long map = gate.GetProperty("map").GetInt64();
                int element = gate.GetProperty("element").GetInt32();
                int[] cells = Cells(gate.GetProperty("cells"));
                if (map <= 0 || element <= 0 || cells.Length == 0 ||
                    !targets.TryAdd((map, element), new(map, element, [], cells)))
                    throw new InvalidDataException($"Invalid or duplicate gate {map}:{element}.");
            }

            var rows = new List<(long Map, int Element, List<((long Map, int Element) Key, int State, int Timeout)> Actions)>();
            var triggerKeys = new HashSet<(long, int)>();
            foreach (var trigger in triggers.RootElement.GetProperty("triggers").EnumerateArray())
            {
                long map = trigger.GetProperty("map").GetInt64();
                int element = trigger.GetProperty("element").GetInt32();
                if (map <= 0 || element <= 0 || !triggerKeys.Add((map, element)))
                    throw new InvalidDataException($"Invalid or duplicate trigger {map}:{element}.");
                var actions = new List<((long Map, int Element) Key, int State, int Timeout)>();
                var seen = new HashSet<(long, int)>();
                foreach (var action in trigger.GetProperty("targets").EnumerateArray())
                {
                    long targetMap = action.TryGetProperty("targetMap", out var m) ? m.GetInt64() : map;
                    int targetElement = action.GetProperty("element").GetInt32();
                    int state = action.GetProperty("state").GetInt32();
                    int timeout = action.TryGetProperty("timeoutSeconds", out var t) && t.ValueKind != JsonValueKind.Null ? t.GetInt32() : 0;
                    int[] obstacles = action.TryGetProperty("obstacles", out var o) ? Cells(o) : [];
                    var key = (targetMap, targetElement);
                    if (targetMap <= 0 || targetElement <= 0 || state < 0 || timeout < 0 ||
                        timeout > MaxTimeoutSeconds || !seen.Add(key))
                        throw new InvalidDataException($"Invalid or duplicate target {targetMap}:{targetElement}.");
                    if (targets.TryGetValue(key, out var existing))
                    {
                        if (obstacles.Length > 0 && existing.Obstacles.Length > 0 &&
                            !existing.Obstacles.SequenceEqual(obstacles))
                            throw new InvalidDataException($"Conflicting obstacles for {targetMap}:{targetElement}.");
                        if (existing.Obstacles.Length == 0) targets[key] = existing with { Obstacles = obstacles };
                    }
                    else targets.Add(key, new(targetMap, targetElement, obstacles, []));
                    actions.Add((key, state, timeout));
                }
                if (actions.Count == 0) throw new InvalidDataException($"Trigger {map}:{element} has no targets.");
                rows.Add((map, element, actions));
            }

            var occupied = new HashSet<(long, int)>();
            foreach (var target in targets.Values)
                foreach (int cell in target.Cells.Concat(target.Obstacles).Distinct())
                    if (!occupied.Add((target.Map, cell)))
                        throw new InvalidDataException($"Cell {target.Map}:{cell} belongs to multiple targets.");
            var result = rows.Select(row => new Trigger(row.Map, row.Element,
                row.Actions.Select(a => new Action(targets[a.Key], a.State, a.Timeout)).ToArray())).ToArray();
            if (result.SelectMany(t => t.Targets).Any(a => (a.Target.Cells.Length > 0 || a.Target.Obstacles.Length > 0) && a.State is not (0 or 1)))
                throw new InvalidDataException("A gate or obstacle target only supports states 0 and 1.");
            return new(result, targets.Values.ToArray());
        }

        private static int[] Cells(JsonElement array)
        {
            int[] cells = array.EnumerateArray().Select(c => c.GetInt32()).Distinct().OrderBy(c => c).ToArray();
            if (cells.Any(c => !MapGeometry.IsValid(c))) throw new InvalidDataException("Invalid gate cell.");
            return cells;
        }
    }
}
