using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Data
{
    /// <summary>Edits one authored lever file at a time without replacing unknown data.</summary>
    internal sealed class MapTriggerDocument
    {
        private readonly string _triggerPath, _gatePath;
        private readonly ContentFileSnapshot _triggerSnapshot, _gateSnapshot, _plateSnapshot;
        private readonly string _plateJson;
        private JsonObject _triggers, _gates;
        private string? _dirty;

        internal MapTriggerDocument(string triggerPath, string gatePath, string platePath)
        {
            _triggerPath = triggerPath;
            _gatePath = gatePath;
            _triggerSnapshot = new(triggerPath);
            _gateSnapshot = new(gatePath);
            _plateSnapshot = new(platePath);
            _triggers = Read(triggerPath, "triggers");
            _gates = Read(gatePath, "gates");
            _plateJson = File.Exists(platePath) ? File.ReadAllText(platePath) : """{"gates":[]}""";
            _triggerSnapshot.EnsureUnchanged();
            _gateSnapshot.EnsureUnchanged();
            _plateSnapshot.EnsureUnchanged();
            Validate(_triggers, _gates);
        }

        private static JsonObject Read(string path, string name)
            => File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new InvalidDataException($"Invalid {name} file.")
                : new JsonObject { [name] = new JsonArray() };

        private static void Validate(JsonObject triggers, JsonObject gates)
            => InteractiveTriggerContent.Parse(triggers.ToJsonString(), gates.ToJsonString());

        internal bool Dirty => _dirty != null;
        internal JsonObject[] TriggersOn(long map)
            => ((JsonArray)_triggers["triggers"]!).OfType<JsonObject>()
                .Where(r => MapGateDocument.Long(r["map"]) == map).ToArray();
        internal JsonObject[] GatesOn(long map)
            => ((JsonArray)_gates["gates"]!).OfType<JsonObject>()
                .Where(r => MapGateDocument.Long(r["map"]) == map).ToArray();

        internal void PutAction(long map, int lever, long targetMap, int element, int state, int timeout, int[] obstacles)
        {
            RequireKind("triggers");
            var root = (JsonObject)_triggers.DeepClone();
            var rows = (JsonArray)root["triggers"]!;
            var trigger = rows.OfType<JsonObject>().SingleOrDefault(r => MapGateDocument.Long(r["map"]) == map &&
                MapGateDocument.Long(r["element"]) == lever);
            if (trigger == null)
            {
                trigger = new JsonObject { ["map"] = map, ["element"] = lever, ["targets"] = new JsonArray() };
                rows.Add(trigger);
            }
            var actions = (JsonArray)trigger["targets"]!;
            var action = actions.OfType<JsonObject>().SingleOrDefault(a =>
                (a["targetMap"] == null ? map : MapGateDocument.Long(a["targetMap"])) == targetMap &&
                MapGateDocument.Long(a["element"]) == element);
            if (action == null)
            {
                action = new JsonObject { ["element"] = element };
                if (targetMap != map) action["targetMap"] = targetMap;
                actions.Add(action);
            }
            action["state"] = state;
            if (timeout != 0 || action["timeoutSeconds"] != null)
                action["timeoutSeconds"] = timeout;
            var oldObstacles = action["obstacles"] is JsonArray existing
                ? existing.Select(x => checked((int)MapGateDocument.Long(x))).ToArray()
                : Array.Empty<int>();
            if (!oldObstacles.SequenceEqual(obstacles))
            {
                if (obstacles.Length == 0) action.Remove("obstacles");
                else action["obstacles"] = new JsonArray(obstacles.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            }
            Validate(root, _gates);
            _triggers = root;
            _dirty = "triggers";
        }

        internal void RemoveAction(long map, int lever, long targetMap, int element)
        {
            RequireKind("triggers");
            var root = (JsonObject)_triggers.DeepClone();
            var rows = (JsonArray)root["triggers"]!;
            var trigger = rows.OfType<JsonObject>().Single(r => MapGateDocument.Long(r["map"]) == map &&
                MapGateDocument.Long(r["element"]) == lever);
            var actions = (JsonArray)trigger["targets"]!;
            var action = actions.OfType<JsonObject>().Single(a =>
                (a["targetMap"] == null ? map : MapGateDocument.Long(a["targetMap"])) == targetMap &&
                MapGateDocument.Long(a["element"]) == element);
            actions.Remove(action);
            if (actions.Count == 0) rows.Remove(trigger);
            Validate(root, _gates);
            _triggers = root;
            _dirty = "triggers";
        }

        internal void PutGate(long map, int element, int[] cells)
        {
            RequireKind("gates");
            var root = (JsonObject)_gates.DeepClone();
            var rows = (JsonArray)root["gates"]!;
            var gate = rows.OfType<JsonObject>().SingleOrDefault(r => MapGateDocument.Long(r["map"]) == map &&
                MapGateDocument.Long(r["element"]) == element);
            if (gate == null)
            {
                gate = new JsonObject { ["map"] = map, ["element"] = element };
                rows.Add(gate);
            }
            gate["cells"] = new JsonArray(cells.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            Validate(_triggers, root);
            _gates = root;
            _dirty = "gates";
        }

        internal void RemoveGate(long map, int element)
        {
            RequireKind("gates");
            var root = (JsonObject)_gates.DeepClone();
            var rows = (JsonArray)root["gates"]!;
            rows.Remove(rows.OfType<JsonObject>().Single(r => MapGateDocument.Long(r["map"]) == map &&
                MapGateDocument.Long(r["element"]) == element));
            Validate(_triggers, root);
            _gates = root;
            _dirty = "gates";
        }

        private void RequireKind(string kind)
        {
            if (_dirty != null && _dirty != kind)
                throw new InvalidOperationException("Save the current file before editing the other file.");
        }

        internal void Save()
        {
            if (_dirty == null) return;
            EnsureUnchanged();
            MapEventConflicts.Validate(InteractiveTriggerContent.Parse(_triggers.ToJsonString(), _gates.ToJsonString()), _plateJson);
            string path = _dirty == "triggers" ? _triggerPath : _gatePath;
            JsonObject root = _dirty == "triggers" ? _triggers : _gates;
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(directory);
            string staging = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".new");
            try
            {
                byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions
                    { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + Environment.NewLine);
                File.WriteAllBytes(staging, ContentJsonFormatting.Prepare(path, json));
                EnsureUnchanged();
                File.Move(staging, path, true);
                if (_dirty == "triggers") _triggerSnapshot.Refresh(); else _gateSnapshot.Refresh();
                _dirty = null;
            }
            finally { if (File.Exists(staging)) File.Delete(staging); }
        }

        private void EnsureUnchanged()
        {
            _triggerSnapshot.EnsureUnchanged();
            _gateSnapshot.EnsureUnchanged();
            _plateSnapshot.EnsureUnchanged();
        }
    }
}
