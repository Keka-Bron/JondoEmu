using System.Text.Json;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>Client-authored lineage appearances and the choice made at character creation.</summary>
internal static class BreedLineages
{
    internal sealed record Lineage(int Id, int Breed, int Hook, int Index, EntityLook Look);
    private static readonly Lazy<IReadOnlyDictionary<int, Lineage>> Catalog = new(Load);

    internal static CharacterLineagesEvent? Snapshot(int breed, int selected)
    {
        var choices = Catalog.Value.Values.Where(value => value.Breed == breed).OrderBy(value => value.Id).ToArray();
        if (choices.Length == 0) return null;
        // Lineage experience is independent of character level. Older saves never
        // tracked it: start at level one rather than fabricating six level-six lineages.
        return new(choices.ToDictionary(value => value.Id, _ => new CharacterLineage(0, null, 1)),
            Resolve(breed, selected)?.Id ?? choices[0].Id);
    }

    internal static Lineage? Resolve(int breed, int lineageId)
        => lineageId > 0 ? Catalog.Value.GetValueOrDefault(lineageId) is { } lineage && lineage.Breed == breed
            ? lineage : null
            : Catalog.Value.Values.Where(value => value.Breed == breed).OrderBy(value => value.Id).FirstOrDefault();

    internal static void EnsureTable(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS CharacterLineages (CharacterId INTEGER PRIMARY KEY, LineageId INTEGER NOT NULL);";
        command.ExecuteNonQuery();
    }

    internal static int Read(SqliteConnection connection, long characterId)
    {
        using var command = connection.CreateCommand();
        // Older database fixtures, like older characters, have no persisted selection.
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='CharacterLineages';";
        if (Convert.ToInt64(command.ExecuteScalar()) == 0) return 0;
        command.CommandText = "SELECT LineageId FROM CharacterLineages WHERE CharacterId=$id;";
        command.Parameters.AddWithValue("$id", characterId);
        return command.ExecuteScalar() is long value ? checked((int)value) : 0;
    }

    internal static void Save(SqliteConnection connection, long characterId, int lineageId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO CharacterLineages (CharacterId, LineageId) VALUES ($id, $lineage) " +
            "ON CONFLICT(CharacterId) DO UPDATE SET LineageId=excluded.LineageId;";
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$lineage", lineageId);
        command.ExecuteNonQuery();
    }

    internal static EntityLook Attach(EntityLook body, int breed, int lineageId)
    {
#if JONDO_MODERN_PROTOCOL
        if (Resolve(breed, lineageId) is { } lineage)
            return body with { SubEntities = [.. body.SubEntities,
                new(lineage.Look, lineage.Index, null, lineage.Hook)] };
#endif
        return body;
    }

    private static IReadOnlyDictionary<int, Lineage> Load()
    {
        string path = Paths.Resolve("breed_lineages.json");
        if (!File.Exists(path)) return new Dictionary<int, Lineage>();
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.EnumerateObject().Select(row => Parse(int.Parse(row.Name), row.Value))
            .ToDictionary(value => value.Id);
    }

    internal static Lineage Parse(int id, JsonElement row)
    {
        var match = Regex.Match(row.GetProperty("sub_entity_look").GetString() ?? "",
            @"^(\d+)@(\d+)=\{(\d+)\|(\d+)\}$");
        var color = Regex.Match(row.GetProperty("indexed_colors").GetString() ?? "", @"^(\d+)=#([a-fA-F0-9]{6})$");
        if (!match.Success || !color.Success) throw new InvalidDataException($"Unsupported lineage appearance {id}.");
        int packedColor = (int.Parse(color.Groups[1].Value) << 24) | Convert.ToInt32(color.Groups[2].Value, 16);
        return new(id, row.GetProperty("breed_id").GetInt32(), int.Parse(match.Groups[1].Value),
            int.Parse(match.Groups[2].Value), new([packedColor], 3, int.Parse(match.Groups[3].Value), [],
                [int.Parse(match.Groups[4].Value)], []));
    }
}
