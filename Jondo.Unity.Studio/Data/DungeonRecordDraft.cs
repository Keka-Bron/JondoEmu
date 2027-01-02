using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Data
{
    /// <summary>Editable fields of a dungeon, retaining fields that the editor cannot change.</summary>
    internal sealed class DungeonRecordDraft
    {
        private static readonly string[] Common =
        {
            "name", "minLevel", "optimalLevel", "difficulty", "entrance", "exit",
            "rooms", "bosses", "keyring", "required", "autoGroup", "quarry", "roster",
        };
        private static readonly string[] Authored =
        {
            "door", "bossAlone", "empty", "next", "hub", "alone", "lingering", "colours", "apart", "why",
        };
        private static readonly HashSet<string> Lists = new(StringComparer.Ordinal) { "rooms", "bosses", "empty", "apart" };
        private static readonly HashSet<string> Strings = new(StringComparer.Ordinal) { "name", "why" };
        private static readonly HashSet<string> Objects = new(StringComparer.Ordinal)
            { "required", "quarry", "roster", "next", "hub", "alone", "lingering", "colours" };

        private readonly JsonObject _source;
        private readonly Dictionary<string, string> _original = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        private readonly bool _authored;

        public DungeonRecordDraft(JsonObject source, bool authored)
        {
            _source = (JsonObject)source.DeepClone();
            _authored = authored;
            Fields = Common.Concat(authored ? Authored : Array.Empty<string>())
                .Concat(source.Select(pair => pair.Key)).Distinct(StringComparer.Ordinal).ToArray();
            foreach (string field in Fields)
                _original[field] = _values[field] = Format(field, source[field]);
        }

        public IReadOnlyList<string> Fields { get; }
        public bool Dirty => _values.Any(pair => pair.Value != _original[pair.Key]);
        public bool Editable(string field) => _authored || DungeonOverrideContent.IsSupportedField(field);
        public string Value(string field) => _values[field];
        public void Set(string field, string value) => _values[field] = value;

        private static string Format(string field, JsonNode? value)
        {
            if (value == null) return "";
            if (Lists.Contains(field) && value is JsonArray list)
                return string.Join(", ", list.Select(item => item?.ToJsonString() ?? "null"));
            if (value is JsonValue scalar && scalar.TryGetValue<string>(out string? text)) return text ?? "";
            return value.ToJsonString();
        }

        public JsonObject Build()
        {
            var result = (JsonObject)_source.DeepClone();
            foreach (var field in Fields.Where(field => Editable(field) && _values[field] != _original[field]))
            {
                string text = _values[field].Trim();
                if (text.Length == 0 && field != "name")
                {
                    result[field] = null;
                    continue;
                }
                if (Strings.Contains(field) || field != "required" && _source[field] is JsonValue v && v.TryGetValue<string>(out _))
                {
                    result[field] = _values[field];
                    continue;
                }
                if (Lists.Contains(field))
                {
                    var values = new JsonArray();
                    foreach (string token in text.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number))
                            throw new InvalidDataException(Words.T("dungeon.fieldInvalid", field));
                        values.Add(number);
                    }
                    result[field] = values;
                    continue;
                }
                try
                {
                    var parsed = JsonNode.Parse(text);
                    if (parsed == null || (!Objects.Contains(field) && !_source.ContainsKey(field) &&
                        parsed.GetValueKind() != JsonValueKind.Number))
                        throw new InvalidDataException(Words.T("dungeon.fieldInvalid", field));
                    if (parsed is JsonObject changed && _source[field] is JsonObject original)
                        MarkRemoved(original, changed);
                    result[field] = parsed;
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException(Words.T("dungeon.fieldInvalid", field), ex);
                }
            }
            return result;
        }

        private static void MarkRemoved(JsonObject original, JsonObject changed)
        {
            foreach (var pair in original)
            {
                if (!changed.ContainsKey(pair.Key)) changed[pair.Key] = null;
                else if (pair.Value is JsonObject oldChild && changed[pair.Key] is JsonObject newChild)
                    MarkRemoved(oldChild, newChild);
            }
        }
    }
}
