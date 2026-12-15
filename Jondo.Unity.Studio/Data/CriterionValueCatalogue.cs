using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Client;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Studio.Data
{
    internal sealed record CriterionValue(long Id, string Name)
    {
        public override string ToString() => Name.Length == 0 ? Id.ToString() : $"{Id}  {Name}";
    }

    internal sealed class CriterionValueCatalogue
    {
        private readonly Func<string, IReadOnlyList<CriterionValue>> _read;
        private readonly Dictionary<string, IReadOnlyList<CriterionValue>> _choices = new();
        private readonly Dictionary<string, Dictionary<long, CriterionValue>> _byId = new();

        internal CriterionValueCatalogue(ClientText? text, Action<string> report)
        {
            Dictionary<long, string>? translations = null;
            string Say(long id)
            {
                string name = text?.Of(id) ?? "";
                if (name.Length > 0 || id == 0) return name;
                if (translations == null)
                {
                    translations = new Dictionary<long, string>();
                    using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT Key, Text FROM Translations";
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                        if (!reader.IsDBNull(0) && !reader.IsDBNull(1) && long.TryParse(reader.GetString(0), out long key))
                            translations[key] = reader.GetString(1);
                }
                return translations.GetValueOrDefault(id, "");
            }

            List<CriterionValue> Table(string table, string nameField = "NameId")
            {
                using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT Id, {nameField} FROM {table}";
                var keys = new List<(long Id, long Name)>();
                using (var reader = command.ExecuteReader())
                    while (reader.Read())
                        keys.Add((reader.GetInt64(0), reader.IsDBNull(1) ? 0 : reader.GetInt64(1)));
                return keys.Select(key => new CriterionValue(key.Id, Say(key.Name))).ToList();
            }

            List<CriterionValue> JsonNames(string path, string collection, string field = "name")
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var entries = document.RootElement.GetProperty(collection);
                return entries.EnumerateObject().Select(entry => new CriterionValue(long.Parse(entry.Name),
                    Say(entry.Value.ValueKind == JsonValueKind.Number ? entry.Value.GetInt64()
                        : entry.Value.GetProperty(field).GetInt64()))).ToList();
            }

            List<CriterionValue> Objectives()
            {
                using var document = JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
                var root = document.RootElement;
                var types = root.GetProperty("objectiveTypes");
                var steps = root.GetProperty("steps");
                return root.GetProperty("objectives").EnumerateObject().Select(entry =>
                {
                    var objective = entry.Value;
                    string name = types.TryGetProperty(objective.GetProperty("type").GetRawText(), out var type)
                        ? Say(type.GetInt64()) : "";
                    if (objective.TryGetProperty("params", out var parameters))
                    {
                        var args = parameters.EnumerateArray().ToArray();
                        for (int i = args.Length - 1; i >= 0; i--)
                            name = name.Replace("#" + (i + 1), args[i].GetRawText(), StringComparison.Ordinal);
                    }
                    if (steps.TryGetProperty(objective.GetProperty("step").GetRawText(), out var step))
                    {
                        string stepName = Say(step.GetProperty("name").GetInt64());
                        if (stepName.Length > 0) name += " (" + stepName + ")";
                    }
                    return new CriterionValue(long.Parse(entry.Name), name);
                }).ToList();
            }

            _read = domain =>
            {
                try
                {
                    return domain switch
                    {
                        "quest" => JsonNames(Paths.QuestsJson, "quests"),
                        "step" => JsonNames(Paths.QuestsJson, "steps"),
                        "objective" => Objectives(),
                        "item" => Table("ItemTemplates"),
                        "monster" => Table("MonsterTemplates"),
                        "spell" => Table("SpellTemplates"),
                        "job" => Table("Jobs"),
                        "subarea" => Table("SubAreaTemplates", "json_extract(Data, '$.nameId')"),
                        "area" => JsonNames(Path.Combine(Paths.Root, "datos", "areas_3.6.10.10.json"), "areas"),
                        "emote" => JsonNames(Paths.EmotesJson, "emotes"),
                        "alteration" => JsonNames(Paths.AlterationsJson, "alterations", "nameId"),
                        "achievement" => JsonNames(Paths.AchievementsJson, "achievements"),
                        "achievementObjective" => JsonNames(Paths.AchievementsJson, "objectives"),
                        "map" => Maps(),
                        "breed" => new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 20 }
                            .Select(id => new CriterionValue(id, Words.T("criterion.breed." + id))).ToList(),
                        _ => Array.Empty<CriterionValue>(),
                    };
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                    or SqliteException or KeyNotFoundException or InvalidOperationException or FormatException)
                {
                    report(Words.T("criterion.catalogueError", domain, ex.Message));
                    return Array.Empty<CriterionValue>();
                }
            };

            List<CriterionValue> Maps()
            {
                using var maps = new MapCatalogue(text, report);
                return maps.All().Select(map => new CriterionValue(map.MapId, map.ToString())).ToList();
            }
        }

        internal CriterionValueCatalogue(Func<string, IReadOnlyList<CriterionValue>> read) => _read = read;

        internal IReadOnlyList<CriterionValue> Choices(string code)
        {
            string? domain = Domain(code);
            if (domain == null) return Array.Empty<CriterionValue>();
            if (!_choices.TryGetValue(domain, out var choices))
            {
                choices = _read(domain).OrderBy(value => value.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                _choices[domain] = choices;
                _byId[domain] = choices.ToDictionary(value => value.Id);
            }
            return choices;
        }

        internal string DescribeValue(string code, string raw)
        {
            var args = raw.Split(',');
            int index = ValueIndex(code);
            string? domain = Domain(code);
            if (domain == null || index >= args.Length || !long.TryParse(args[index].Trim(), out long id)) return raw;
            Choices(code);
            if (_byId[domain].TryGetValue(id, out var value) && value.Name.Length > 0)
                args[index] = $"{args[index].Trim()} ({value.Name})";
            return string.Join(",", args);
        }

        internal static string Select(string code, string raw, long id)
        {
            var args = raw.Split(',').ToList();
            int index = ValueIndex(code);
            while (args.Count <= index) args.Add("");
            args[index] = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(",", args);
        }

        internal static int ValueIndex(string code) => code is "DD" or "DH" or "DM" ? 1 : 0;

        internal static string SearchText(string code, string? raw)
        {
            var args = (raw ?? "").Split(',');
            int index = ValueIndex(code);
            return index < args.Length ? args[index].Trim() : "";
        }

        private static string? Domain(string code) => code switch
        {
            "Qa" or "Qf" or "Qc" or "QF" => "quest",
            "Qs" => "step",
            "Qo" => "objective",
            "PO" or "DD" or "DH" or "DM" or "EC" or "EI" => "item",
            "PT" => "spell",
            "PJ" or "Pj" => "job",
            "PE" => "emote",
            "HA" => "alteration",
            "OA" => "achievement",
            "OO" => "achievementObjective",
            "Pm" => "map",
            "PB" => "subarea",
            "Po" => "area",
            "PG" => "breed",
            "EM" or "Ef" or "Ss" => "monster",
            _ => null,
        };
    }
}
