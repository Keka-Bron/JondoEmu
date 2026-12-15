using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class DungeonBossTranslationIndexTests
{
    [Fact]
    public void Expedition_boss_name_lookup_uses_primary_key_instead_of_scanning_all_translations()
    {
        Assert.True(File.Exists(Paths.WorldDb), "The isolated test world database must exist.");
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();

        using var explain = connection.CreateCommand();
        explain.CommandText = "EXPLAIN QUERY PLAN " + DungeonManager.ExpeditionBossNameLookupSql;
        explain.Parameters.AddWithValue("$id", 42);
        var steps = new List<string>();
        using (var reader = explain.ExecuteReader())
            while (reader.Read())
                steps.Add(reader.GetString(3));

        Assert.Contains(steps, step =>
            step.Contains("SEARCH t", StringComparison.OrdinalIgnoreCase) &&
            step.Contains("INDEX", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(steps, step =>
            step.Contains("SCAN t", StringComparison.OrdinalIgnoreCase));

        using var lookup = connection.CreateCommand();
        lookup.CommandText = DungeonManager.ExpeditionBossNameLookupSql;
        lookup.Parameters.AddWithValue("$id", 42);
        Assert.False(string.IsNullOrWhiteSpace(lookup.ExecuteScalar() as string));
    }
}
