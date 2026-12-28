using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>Translation keys for the replies recognized by their wording, for one world load.</summary>
internal sealed class NpcReplyTexts
{
    private readonly Dictionary<string, HashSet<long>> _keys = new();

    internal static NpcReplyTexts Load() =>
        Load([.. DungeonDoor.SearchTerms, Bankers.ConsultWording, Bankers.RefusalWording]);

    internal static NpcReplyTexts Load(params string[] terms)
    {
        try
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            return Read(connection, terms);
        }
        catch (SqliteException ex)
        {
            Console.WriteLine($"[NPCs] Could not read the reply texts: {ex.Message}");
            return new NpcReplyTexts();
        }
    }

    // A caller can combine and subtract sets without changing the lookup.
    internal HashSet<long> Keys(params string[] terms)
    {
        var result = new HashSet<long>();
        foreach (string term in terms)
            if (_keys.TryGetValue(term, out var keys)) result.UnionWith(keys);
        return result;
    }

    internal static NpcReplyTexts Read(SqliteConnection connection, params string[] terms)
    {
        var texts = new NpcReplyTexts();
        if (terms.Length == 0) return texts;

        using var command = connection.CreateCommand();
        var unique = terms.Distinct().ToArray();
        var patterns = new string[unique.Length];
        var targets = new HashSet<long>[unique.Length];
        for (int i = 0; i < unique.Length; i++)
        {
            patterns[i] = $"({i}, $p{i})";
            command.Parameters.AddWithValue($"$p{i}", unique[i] + "%");
            targets[i] = new HashSet<long>();
            texts._keys.Add(unique[i], targets[i]);
        }

        // CROSS JOIN keeps Translations on the outside: one scan, not one per wording.
        // Reject unrelated prefixes cheaply, then let SQLite itself handle punctuation,
        // ASCII case folding and the wildcards in the resume replies. A shorter pattern
        // or an early wildcard must not be excluded by the prefix check.
        bool literalPrefixes = terms.All(t => t.Length >= 3 && !t.AsSpan(0, 3).ContainsAny('%', '_'));
        const string prefix = """
            substr(t.Text, 1, 3) COLLATE NOCASE IN (SELECT substr(pattern, 1, 3) FROM patterns) AND
            """;
        command.CommandText = $"""
            WITH patterns(id, pattern) AS (VALUES {string.Join(", ", patterns)})
            SELECT t.Key, p.id FROM Translations t CROSS JOIN patterns p
            WHERE {(literalPrefixes ? prefix : "")} t.Text LIKE p.pattern;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
            if (!reader.IsDBNull(0) && long.TryParse(reader.GetString(0), out long key))
                targets[reader.GetInt32(1)].Add(key);
        return texts;
    }
}
