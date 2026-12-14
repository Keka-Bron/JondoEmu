using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.World.Maps;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Data
{
    /// <summary>The authored plate gates consumed by the running server, including unrecognised data.</summary>
    internal sealed class MapGateDocument
    {
        internal const string AuthoredFile = "maps/gates.json";
        private readonly string _path;
        private readonly ContentFileSnapshot _snapshot;
        private readonly ContentFileSnapshot _triggerSnapshot, _interactiveGateSnapshot;
        private readonly InteractiveTriggerContent.Definitions _crossMap;
        private readonly JsonObject _root;
        private readonly JsonArray _gates;

        internal MapGateDocument(string path, string triggerPath, string interactiveGatePath)
        {
            _path = path;
            _snapshot = new ContentFileSnapshot(path);
            _triggerSnapshot = new ContentFileSnapshot(triggerPath);
            _interactiveGateSnapshot = new ContentFileSnapshot(interactiveGatePath);
            _root = File.Exists(path)
                ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                    ?? throw new InvalidDataException("Gate content must be a JSON object.")
                : new JsonObject { ["gates"] = new JsonArray() };
            _crossMap = MapEventConflicts.ReadCrossMap(triggerPath, interactiveGatePath);
            _snapshot.EnsureUnchanged();
            _triggerSnapshot.EnsureUnchanged();
            _interactiveGateSnapshot.EnsureUnchanged();
            _gates = _root["gates"] as JsonArray
                ?? throw new InvalidDataException("Gate content must contain a gates array.");
        }

        internal IEnumerable<(int Index, JsonObject Gate)> On(long map)
        {
            for (int i = 0; i < _gates.Count; i++)
                if (_gates[i] is JsonObject row && Long(row["map"]) == map)
                    yield return (i, row);
        }

        internal void Put(long map, int? index, IReadOnlyDictionary<string, JsonNode?> changes)
        {
            if (map <= 0) throw new InvalidDataException("Select a positive map ID.");
            var matches = On(map).ToArray();
            if (matches.Length > (index.HasValue ? 1 : 0) ||
                (index.HasValue && (matches.Length != 1 || matches[0].Index != index.Value)))
                throw new InvalidDataException("This map has conflicting gate entries; resolve them outside the editor.");

            var row = index.HasValue ? (JsonObject)matches[0].Gate.DeepClone() : new JsonObject { ["map"] = map };
            foreach (var (key, value) in changes)
            {
                if (key is not ("elements" or "plates" or "obstacles" or "lever" or "openSeconds"))
                    throw new InvalidDataException($"Cannot edit {key} here.");
                if (value == null) row.Remove(key);
                else row[key] = value.DeepClone();
            }
            Validate(row);
            if (index.HasValue) _gates[index.Value] = row;
            else _gates.Add(row);
        }

        internal void Remove(long map, int index)
        {
            var matches = On(map).ToArray();
            if (matches.Length != 1 || matches[0].Index != index)
                throw new InvalidDataException("This map has conflicting gate entries; resolve them outside the editor.");
            _gates.RemoveAt(index);
        }

        internal void Save()
        {
            EnsureUnchanged();
            MapEventConflicts.Validate(_crossMap, _root.ToJsonString());
            string directory = Path.GetDirectoryName(Path.GetFullPath(_path))!;
            Directory.CreateDirectory(directory);
            string staging = Path.Combine(directory, "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".new");
            try
            {
                byte[] json = Encoding.UTF8.GetBytes(_root.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }) + Environment.NewLine);
                File.WriteAllBytes(staging, ContentJsonFormatting.Prepare(_path, json));
                EnsureUnchanged();
                File.Move(staging, _path, true);
                _snapshot.Refresh();
            }
            finally
            {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }

        private void EnsureUnchanged()
        {
            _snapshot.EnsureUnchanged();
            _triggerSnapshot.EnsureUnchanged();
            _interactiveGateSnapshot.EnsureUnchanged();
        }

        internal static long Long(JsonNode? node)
        {
            if (node is not JsonValue value) return 0;
            if (value.TryGetValue<long>(out long n)) return n;
            return value.TryGetValue<int>(out int i) ? i : 0;
        }

        private static void Validate(JsonObject gate)
        {
            int[] elements = Numbers(gate, "elements", false);
            int[] obstacles = Numbers(gate, "obstacles", true);
            int[] plates = Numbers(gate, "plates", true);
            if (plates.Length == 0 || (elements.Length == 0 && obstacles.Length == 0))
                throw new InvalidDataException("A gate needs plates and at least one element or obstacle.");
            foreach (string field in new[] { "lever", "openSeconds" })
                if (gate[field] is JsonNode value &&
                    (value is not JsonValue scalar || !scalar.TryGetValue<int>(out int n) || n < (field == "lever" ? 0 : 1)))
                    throw new InvalidDataException($"{field} must be a {(field == "lever" ? "non-negative" : "positive")} integer.");
        }

        private static int[] Numbers(JsonObject gate, string name, bool cells)
        {
            if (!gate.TryGetPropertyValue(name, out var value)) return Array.Empty<int>();
            if (value is not JsonArray list) throw new InvalidDataException($"{name} must be an array.");
            var numbers = new List<int>();
            foreach (var node in list)
            {
                if (node is not JsonValue scalar || !scalar.TryGetValue<int>(out int n) ||
                    (cells ? !MapGeometry.IsValid(n) : n <= 0) || numbers.Contains(n))
                    throw new InvalidDataException($"{name} contains an invalid or duplicate {(cells ? "cell" : "element")}.");
                numbers.Add(n);
            }
            return numbers.ToArray();
        }
    }
}
