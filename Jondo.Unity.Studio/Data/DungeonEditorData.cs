using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Data
{
    /// <summary>The server's catalogue and whole-record authored replacements, plus post-boss routes.</summary>
    public sealed class DungeonEditorData
    {
        private readonly string _authoredPath, _exitsPath;
        private readonly ContentFileSnapshot _baseSnapshot, _authoredSnapshot, _exitsSnapshot;
        private readonly JsonObject _base;
        private JsonObject _authored, _exits;
        private static readonly JsonSerializerOptions Formatting = new() { WriteIndented = true };

        public DungeonEditorData(string basePath, string authoredPath, string exitsPath)
        {
            _authoredPath = authoredPath;
            _exitsPath = exitsPath;
            _baseSnapshot = new ContentFileSnapshot(basePath);
            _authoredSnapshot = new ContentFileSnapshot(authoredPath);
            _exitsSnapshot = new ContentFileSnapshot(exitsPath);
            _base = Read(basePath, required: true);
            _authored = Read(authoredPath, required: false);
            DungeonOverrideContent.ValidateTargets(_base, DungeonOverrideContent.Overrides(_authored));
            _exits = Read(exitsPath, required: false);
            if (!_exits.ContainsKey("exits")) _exits["exits"] = new JsonArray();
            if (_exits["exits"] is not JsonArray) throw new InvalidDataException(Words.T("dungeon.badExitList"));
            if (((JsonArray)_exits["exits"]!).Any(row => row is not JsonObject))
                throw new InvalidDataException(Words.T("dungeon.badExitList"));
            _baseSnapshot.EnsureUnchanged();
            _authoredSnapshot.EnsureUnchanged();
            _exitsSnapshot.EnsureUnchanged();
        }

        private static JsonObject Read(string path, bool required)
        {
            if (!File.Exists(path))
            {
                if (required) throw new FileNotFoundException(Words.T("dungeon.badCatalogueFile", path), path);
                return new JsonObject();
            }
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new InvalidDataException(Words.T("dungeon.badObjectFile", path));
        }

        public IReadOnlyList<int> DungeonIds => _base.Concat(_authored)
            .Where(p => int.TryParse(p.Key, out int id) && id > 0 && p.Value is JsonObject)
            .Select(p => int.Parse(p.Key)).Distinct().OrderBy(id => id).ToArray();

        public bool IsAuthored(int id) => _authored[id.ToString()] is JsonObject;
        public bool IsOverridden(int id) => DungeonOverrideContent.Overrides(_authored)?[id.ToString()] is JsonObject;

        internal string CatalogueName(int id)
            => _base[id.ToString()]?["name"] is JsonValue name && name.TryGetValue<string>(out string? text)
                ? text ?? "" : "";

        public JsonObject Dungeon(int id)
        {
            var row = (_authored[id.ToString()] ?? _base[id.ToString()]) as JsonObject
                ?? throw new KeyNotFoundException($"Dungeon {id} not found.");
            if (!IsAuthored(id) && DungeonOverrideContent.Overrides(_authored)?[id.ToString()] is JsonObject patch)
                return DungeonOverrideContent.ApplyRecord(row, patch);
            return (JsonObject)row.DeepClone();
        }

        public IReadOnlyList<JsonObject> Exits => ((JsonArray)_exits["exits"]!)
            .Select(node => node is JsonObject row ? (JsonObject)row.DeepClone()
                : throw new InvalidDataException(Words.T("dungeon.badExitList"))).ToArray();

        public IReadOnlyList<(int Index, JsonObject Exit)> ExitsFor(int dungeonId) => Exits
            .Select((row, index) => (Index: index, Exit: row))
            .Where(item => Number(item.Exit, "dungeon") == dungeonId).ToArray();

        public void SaveDungeon(int id, JsonObject draft)
        {
            if (id <= 0) throw new InvalidDataException(Words.T("dungeon.positiveId"));
            _baseSnapshot.EnsureUnchanged();
            if (!IsAuthored(id) && _base[id.ToString()] is JsonObject catalogue)
            {
                SaveCatalogueDungeon(id, catalogue, draft);
                return;
            }
            var original = (_authored[id.ToString()] ?? _base[id.ToString()]) as JsonObject;
            var row = Merge(original, draft);
            row = (JsonObject)JsonNode.Parse(row.ToJsonString())!;
            ValidateDungeon(row);
            var next = (JsonObject)_authored.DeepClone();
            next[id.ToString()] = row;
            Write(_authoredPath, next, _authoredSnapshot);
            _authored = next;
        }

        private void SaveCatalogueDungeon(int id, JsonObject catalogue, JsonObject draft)
        {
            string key = id.ToString();
            var before = Dungeon(id);
            var desired = Merge(before, draft);
            desired = (JsonObject)JsonNode.Parse(desired.ToJsonString())!;
            ValidateDungeon(desired);
            var previous = DungeonOverrideContent.Overrides(_authored)?[key] as JsonObject;
            var patch = previous == null ? new JsonObject() : (JsonObject)previous.DeepClone();
            bool changed = false;
            foreach (string field in before.Select(p => p.Key).Union(desired.Select(p => p.Key), StringComparer.Ordinal))
            {
                bool had = before.TryGetPropertyValue(field, out var oldValue);
                bool has = desired.TryGetPropertyValue(field, out var newValue);
                if (had == has && JsonNode.DeepEquals(oldValue, newValue)) continue;
                if (!DungeonOverrideContent.IsSupportedField(field))
                    throw new InvalidDataException(Words.T("dungeon.unsupportedField", field));
                changed = true;
                bool baseHas = catalogue.TryGetPropertyValue(field, out var baseValue);
                if (baseHas == has && JsonNode.DeepEquals(baseValue, newValue)) patch.Remove(field);
                else patch[field] = has ? newValue?.DeepClone() : null;
            }
            if (!changed) { _authoredSnapshot.EnsureUnchanged(); return; }
            var next = (JsonObject)_authored.DeepClone();
            var overrides = DungeonOverrideContent.Overrides(next);
            if (overrides == null)
            {
                overrides = new JsonObject();
                next[DungeonOverrideContent.Property] = overrides;
            }
            if (patch.Count == 0) overrides.Remove(key);
            else overrides[key] = patch;
            Write(_authoredPath, next, _authoredSnapshot);
            _authored = next;
        }

        public void SaveExit(int? index, JsonObject draft)
        {
            _baseSnapshot.EnsureUnchanged();
            _authoredSnapshot.EnsureUnchanged();
            var rows = (JsonArray)_exits["exits"]!;
            if (index.HasValue && (index < 0 || index >= rows.Count)) throw new InvalidOperationException(Words.T("dungeon.staleExit"));
            var original = index.HasValue ? rows[index.Value] as JsonObject : null;
            if (index.HasValue && original == null) throw new InvalidDataException(Words.T("dungeon.badExitList"));
            var row = Merge(original, draft, removeNulls: false);
            row = (JsonObject)JsonNode.Parse(row.ToJsonString())!;
            ValidateExit(row);
            long boss = Number(row, "bossRoom"), room = Number(row, "room");
            long dungeonId = Number(row, "dungeon");
            if (original == null || Number(original, "dungeon") != dungeonId || Number(original, "bossRoom") != boss)
            {
                JsonObject? dungeon = dungeonId <= int.MaxValue && DungeonIds.Contains((int)dungeonId)
                    ? Dungeon((int)dungeonId) : null;
                if (dungeon?["rooms"] is not JsonArray rooms ||
                    !rooms.Any(n => n is JsonValue v && v.TryGetValue<long>(out long map) && map == boss))
                    throw new InvalidDataException(Words.T("dungeon.routeMismatch"));
            }
            for (int i = 0; i < rows.Count; i++)
            {
                if (i == index || rows[i] is not JsonObject other) continue;
                if (Number(other, "dungeon") == dungeonId)
                    throw new InvalidDataException(Words.T("dungeon.multipleExits", dungeonId));
                // Existing collisions exist in shipped content; do not introduce new ones.
                if (Number(other, "bossRoom") == boss && (original == null || Number(original, "bossRoom") != boss))
                    throw new InvalidDataException(Words.T("dungeon.duplicateBoss"));
                if (Number(other, "room") == room && (original == null || Number(original, "room") != room))
                    throw new InvalidDataException(Words.T("dungeon.duplicateRoom"));
            }
            var next = (JsonObject)_exits.DeepClone();
            var nextRows = (JsonArray)next["exits"]!;
            if (index.HasValue) nextRows[index.Value] = row; else nextRows.Add(row);
            Write(_exitsPath, next, _exitsSnapshot);
            _exits = next;
        }

        public void RemoveExit(int index)
        {
            var next = (JsonObject)_exits.DeepClone();
            var rows = (JsonArray)next["exits"]!;
            if (index < 0 || index >= rows.Count) throw new InvalidOperationException(Words.T("dungeon.staleExit"));
            rows.RemoveAt(index);
            Write(_exitsPath, next, _exitsSnapshot);
            _exits = next;
        }

        private static JsonObject Merge(JsonObject? original, JsonObject draft, bool removeNulls = true)
        {
            var merged = original == null ? new JsonObject() : (JsonObject)original.DeepClone();
            foreach (var pair in draft)
            {
                if (pair.Value == null)
                {
                    if (removeNulls)
                    {
                        if (merged.TryGetPropertyValue(pair.Key, out var existing) && existing != null)
                            merged.Remove(pair.Key);
                    }
                    else merged[pair.Key] = null;
                }
                else if (pair.Value is JsonObject child && merged[pair.Key] is JsonObject old)
                    merged[pair.Key] = Merge(old, child, removeNulls);
                else merged[pair.Key] = pair.Value.DeepClone();
            }
            return merged;
        }

        private static void Write(string path, JsonObject root, ContentFileSnapshot snapshot)
        {
            snapshot.EnsureUnchanged();
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, ContentJsonFormatting.Prepare(path,
                    Encoding.UTF8.GetBytes(root.ToJsonString(Formatting) + Environment.NewLine)));
                snapshot.EnsureUnchanged();
                File.Move(temp, path, true);
                snapshot.Refresh();
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static long Number(JsonObject row, string key)
            => row[key] is JsonValue value && value.TryGetValue<long>(out long n) ? n : 0;

        private static void Integer(JsonObject row, string key, long min, long max, bool required = false)
        {
            if (!row.ContainsKey(key) && !required) return;
            if (row[key] is not JsonValue v || !v.TryGetValue<long>(out long n) || n < min || n > max)
                throw new InvalidDataException(Words.T("dungeon.invalidNumber", key, min, max));
        }

        private static void ArrayOfIntegers(JsonObject row, string key, bool required, long max)
        {
            if (!row.ContainsKey(key) && !required) return;
            if (row[key] is not JsonArray a || (required && a.Count == 0) ||
                a.Any(n => n is not JsonValue v || !v.TryGetValue<long>(out long x) || x <= 0 || x > max))
                throw new InvalidDataException(Words.T("dungeon.arrayIds", key));
        }

        private static void ValidateDungeon(JsonObject row)
        {
            if (row["name"] is not JsonValue name || !name.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text))
                throw new InvalidDataException(Words.T("dungeon.nameRequired"));
            foreach (var key in new[] { "minLevel", "optimalLevel", "difficulty", "keyring", "autoGroup", "door", "bossAlone" })
                Integer(row, key, 0, int.MaxValue);
            foreach (var key in new[] { "entrance", "exit" }) Integer(row, key, 0, long.MaxValue);
            ArrayOfIntegers(row, "rooms", true, long.MaxValue);
            var rooms = (JsonArray)row["rooms"]!;
            if (rooms.Select(n => n!.GetValue<long>()).Distinct().Count() != rooms.Count)
                throw new InvalidDataException(Words.T("dungeon.duplicateRooms"));
            ArrayOfIntegers(row, "bosses", false, int.MaxValue);
            ArrayOfIntegers(row, "empty", false, long.MaxValue);
            if (row.ContainsKey("required") && (row["required"] is not JsonArray required ||
                required.Any(pair => pair is not JsonArray a || a.Count < 1 || a.Count > 2 ||
                    a.Any(n => n is not JsonValue v || !v.TryGetValue<int>(out int x) || x <= 0))))
                throw new InvalidDataException(Words.T("dungeon.requiredPairs"));
            foreach (var key in new[] { "quarry", "roster", "alone", "next", "hub", "lingering", "colours" })
                if (row.ContainsKey(key) && row[key] is not JsonObject)
                    throw new InvalidDataException(Words.T("dungeon.expectedObject", key));
            foreach (var key in new[] { "quarry", "roster", "alone" })
                if (row[key] is JsonObject groups)
                    foreach (var pair in groups)
                    {
                        if (!long.TryParse(pair.Key, out long map) || map <= 0 ||
                            pair.Value is not JsonArray monsters || monsters.Any(n =>
                                n is not JsonValue v || !v.TryGetValue<int>(out int monster) || monster <= 0))
                            throw new InvalidDataException(Words.T("dungeon.roomMonsters", key));
                    }
            if (row["next"] is JsonObject next)
                foreach (var pair in next)
                    if (!long.TryParse(pair.Key, out long map) || map <= 0 ||
                        pair.Value is not JsonValue value || !value.TryGetValue<long>(out long destination) || destination <= 0)
                        throw new InvalidDataException(Words.T("dungeon.nextRooms"));
            if (row["hub"] is JsonObject hub)
            {
                Integer(hub, "room", 1, long.MaxValue, true);
                Integer(hub, "then", 1, long.MaxValue, true);
                Integer(hub, "thenCell", 0, 559);
                if (hub["rooms"] is not JsonObject hubRooms || hubRooms.Count == 0)
                    throw new InvalidDataException(Words.T("dungeon.hubRooms"));
                foreach (var pair in hubRooms)
                    if (!long.TryParse(pair.Key, out long map) || map <= 0 ||
                        pair.Value is not JsonValue value || !value.TryGetValue<int>(out int cell) || cell < 0 || cell >= 560)
                        throw new InvalidDataException(Words.T("dungeon.hubRooms"));
            }
            if (row["lingering"] is JsonObject lingering)
            {
                Integer(lingering, "warning", 0, int.MaxValue);
                ArrayOfIntegers(lingering, "rooms", true, long.MaxValue);
                if (lingering["steps"] is not JsonArray steps)
                    throw new InvalidDataException(Words.T("dungeon.lingeringSteps"));
                foreach (var step in steps)
                {
                    if (step is not JsonObject item) throw new InvalidDataException(Words.T("dungeon.lingeringSteps"));
                    Integer(item, "seconds", 1, int.MaxValue, true);
                    Integer(item, "item", 1, int.MaxValue, true);
                }
            }
            if (row["colours"] is JsonObject colours)
            {
                Integer(colours, "all", 0, long.MaxValue);
                if (colours["royals"] is not JsonObject royals || royals.Count == 0)
                    throw new InvalidDataException(Words.T("dungeon.royals"));
                foreach (var pair in royals)
                    if (!int.TryParse(pair.Key, out int monster) || monster <= 0 ||
                        pair.Value is not JsonValue value || !value.TryGetValue<long>(out long map) || map <= 0)
                        throw new InvalidDataException(Words.T("dungeon.royals"));
            }
        }

        private static void ValidateExit(JsonObject row)
        {
            Integer(row, "dungeon", 1, int.MaxValue, true);
            Integer(row, "bossRoom", 1, long.MaxValue, true);
            Integer(row, "room", 1, long.MaxValue, true);
            Integer(row, "cell", 0, 559, true);
            Integer(row, "npc", 0, int.MaxValue);
            ArrayOfIntegers(row, "replies", false, long.MaxValue);
            if (row["replies"] is JsonArray replies && replies.Count > 0 && Number(row, "npc") == 0)
                throw new InvalidDataException(Words.T("dungeon.replyNeedsNpc"));
        }
    }
}
