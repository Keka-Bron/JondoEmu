using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// A group as seeded, before map vetoes, rare substitutions or grade adjustments.
/// Dreams draws from these definitions, never from the groups standing on the maps.
/// </summary>
internal sealed record MapMob(int Id, long MapId, long MobId, int CellId, int Level,
                              ImmutableArray<MapMob.Member> Members, bool CanSpawn)
{
    internal readonly record struct Member(int Id, int Grade, int Level);

    internal static List<MapMob> Read(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        // The order matters: a rare monster can be reserved by an earlier group.
        command.CommandText = "SELECT Id, MapId, MobId, CellId, MembersJson FROM MapMobs ORDER BY MapId, MobId;";
        using var reader = command.ExecuteReader();
        var groups = new List<MapMob>();
        while (reader.Read())
        {
            if (reader.IsDBNull(4)) continue;
            var group = Parse(reader.GetInt32(0), reader.GetInt64(1), reader.GetInt64(2),
                              reader.IsDBNull(3) ? 0 : reader.GetInt32(3), reader.GetFieldValue<byte[]>(4));
            if (group != null) groups.Add(group);
        }
        return groups;
    }

    internal static MapMob? Parse(int id, long mapId, long mobId, int cellId, byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return null;
            var members = ImmutableArray.CreateBuilder<Member>(root.GetArrayLength());
            int highest = 0;
            bool complete = true, validMembers = true;
            foreach (var m in root.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object) return null;
                // Spawning requires every field. Dreams takes the maximum even from
                // a member without an id, skips that id and defaults missing grades.
                int level = 0;
                if (!m.TryGetProperty("level"u8, out var l) || !l.TryGetInt32(out level)) complete = false;
                highest = Math.Max(highest, level);
                // A wrong JSON type used to invalidate the entire member list,
                // independently of the level calculation.
                if (!validMembers) continue;
                if (!TryField(m, "id"u8, out int monster, ref validMembers))
                {
                    complete = false;
                    continue;
                }
                if (!TryField(m, "grade"u8, out int grade, ref validMembers)) complete = false;
                members.Add(new Member(monster, grade, level));
            }
            return new MapMob(id, mapId, mobId, cellId, highest,
                              validMembers ? members.DrainToImmutable() : [], complete && validMembers);
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static bool TryField(JsonElement member, ReadOnlySpan<byte> key, out int value, ref bool validMembers)
    {
        value = 0;
        if (!member.TryGetProperty(key, out var field)) return false;
        if (field.ValueKind == JsonValueKind.Number) return field.TryGetInt32(out value);
        validMembers = false;
        return false;
    }
}
