using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Bots;

/// <summary>A one-time, nonmarketable catch-up outfit for managed playerbots.</summary>
internal static class PlayerbotStarterKit
{
    private static readonly object SchemaGate = new();
    private static bool _schemaReady;
    private static readonly ConcurrentDictionary<(int Level, Outfitter.Element Element, int Style), Outfitter.Plan> Plans = new();

    internal static Outfitter.Plan PlanFor(int characterLevel, Outfitter.Element element, int style = 0)
    {
        int level = Math.Clamp(characterLevel, 1, 200);
        int band = level <= 20 ? level : Math.Max(20, level / 10 * 10);
        int styleKey = (int)((uint)style % 32);
        return Plans.GetOrAdd((band, element, styleKey), static key => key.Style == 0
            ? Outfitter.Best(key.Level, key.Element, Outfitter.Craftable.Value)
            : Outfitter.Diverse(key.Level, key.Element, Outfitter.Craftable.Value, key.Style));
    }

    private static void EnsureSchema()
    {
        if (_schemaReady) return;
        lock (SchemaGate)
        {
            if (_schemaReady) return;
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS PlayerbotStarterKit(
                    CharacterId INTEGER PRIMARY KEY,
                    GrantedAtUtc TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS PlayerbotStarterKitItems(
                    ItemUid INTEGER PRIMARY KEY,
                    CharacterId INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_PlayerbotStarterKitItems_Character
                  ON PlayerbotStarterKitItems(CharacterId);
                """;
            cmd.ExecuteNonQuery();
            _schemaReady = true;
        }
    }

    internal static (bool Finished, HashSet<long> Tagged) Read(long characterId)
    {
        EnsureSchema();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var done = db.CreateCommand();
        done.CommandText = "SELECT 1 FROM PlayerbotStarterKit WHERE CharacterId=$c LIMIT 1";
        done.Parameters.AddWithValue("$c", characterId);
        bool finished = done.ExecuteScalar() != null;
        using var tags = db.CreateCommand();
        tags.CommandText = "SELECT ItemUid FROM PlayerbotStarterKitItems WHERE CharacterId=$c";
        tags.Parameters.AddWithValue("$c", characterId);
        var tagged = new HashSet<long>();
        using var rows = tags.ExecuteReader();
        while (rows.Read()) tagged.Add(rows.GetInt64(0));
        return (finished, tagged);
    }

    internal static void RecordItem(long characterId, long uid)
    {
        EnsureSchema();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO PlayerbotStarterKitItems(ItemUid,CharacterId) VALUES ($uid,$character)";
        cmd.Parameters.AddWithValue("$uid", uid);
        cmd.Parameters.AddWithValue("$character", characterId);
        cmd.ExecuteNonQuery();
    }

    internal static void Finish(long characterId)
    {
        EnsureSchema();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO PlayerbotStarterKit(CharacterId,GrantedAtUtc) VALUES ($character,$at)";
        cmd.Parameters.AddWithValue("$character", characterId);
        cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    internal static bool IsAdequatelyGeared(Outfitter.Piece? current, Outfitter.Piece target, Outfitter.Element element)
        => current != null && current.Level >= Math.Max(1, target.Level - 15)
            && Outfitter.Score(current, element) >= Outfitter.Score(target, element) * 0.8;
}
