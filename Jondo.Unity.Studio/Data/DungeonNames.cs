using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Client;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Studio.Data
{
    internal sealed class DungeonNames
    {
        private readonly Dictionary<int, string> _names = new();

        internal DungeonNames(DungeonEditorData data, ClientText? text, Action<string> report)
        {
            if (text == null) return;
            var ids = data.DungeonIds.Select(id => (Id: id, Name: data.CatalogueName(id)))
                .Where(row => row.Name.Length > 0).ToArray();
            var wanted = ids.Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
            var translated = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            try
            {
                using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Key, Text FROM Translations";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
                    string original = reader.GetString(1);
                    if (!wanted.Contains(original) || !long.TryParse(reader.GetString(0), out long key)) continue;
                    string value = text.Of(key);
                    if (value.Length == 0) continue;
                    if (!translated.TryGetValue(original, out var values))
                        translated[original] = values = new HashSet<string>(StringComparer.Ordinal);
                    values.Add(value);
                }
            }
            catch (SqliteException ex)
            {
                report(ex.Message);
                return;
            }
            foreach (var row in ids)
                if (translated.TryGetValue(row.Name, out var values) && Resolve(values) is string name)
                    _names[row.Id] = name;
        }

        internal string Of(int id) => _names.TryGetValue(id, out string? name) ? name : "";

        internal static string? Resolve(IEnumerable<string> candidates)
        {
            var names = candidates.Distinct(StringComparer.Ordinal).ToArray();
            if (names.Length == 0) return null;
            const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols;
            if (names.Any(name => CultureInfo.InvariantCulture.CompareInfo.Compare(names[0], name, options) != 0))
                return null;
            return names.OrderByDescending(name => name.Normalize(NormalizationForm.FormD)
                    .Count(ch => CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark))
                .ThenBy(name => name, StringComparer.Ordinal).First();
        }
    }
}
