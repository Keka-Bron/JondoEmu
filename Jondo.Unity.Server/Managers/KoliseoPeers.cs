using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

// Public standings only. An imported row is never a local session, even
// when both independent databases assigned the same character number.
internal static class KoliseoPeers
{
    internal static List<Ladders.KoliseoLine> Merge(List<Ladders.KoliseoLine> local, IEnumerable<int> worlds,
        IReadOnlyDictionary<int,string> peers, int mode, int breed, int band, DateTimeOffset now)
    {
        if (peers == null || peers.Count == 0) return local;
        var seen = worlds.ToHashSet();
        var rows = new List<Ladders.KoliseoLine>(local);
        foreach (var (world, path) in peers)
        {
            if (world <= 0 || !seen.Add(world) || string.IsNullOrWhiteSpace(path)
                || !Path.IsPathFullyQualified(path) || !File.Exists(path)) continue;
            try
            {
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 1
                }.ToString());
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = @"SELECT c.Id,c.Breed,c.Sex,c.Name,c.Level,r.SeasonWins,r.SeasonFights,r.League,r.Rating
                    FROM Characters c JOIN KoliseoRatings r ON r.CharacterId=c.Id
                    JOIN KoliseoSeasons s ON r.Season=s.Id
                    WHERE c.ServerId=$world AND r.Mode=$mode AND r.PlacementLeft<=0 AND r.League<>$none
                    AND s.Id=(SELECT MAX(Id) FROM KoliseoSeasons) AND s.StartedAt>$start AND s.StartedAt<=$now
                    AND ($breed<=0 OR c.Breed=$breed)";
                cmd.Parameters.AddWithValue("$world", world);
                cmd.Parameters.AddWithValue("$mode", mode);
                cmd.Parameters.AddWithValue("$none", KoliseoLeagues.None);
                cmd.Parameters.AddWithValue("$start", (now - KoliseoLadder.SeasonLength).ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$breed", breed);
                using var reader = cmd.ExecuteReader();
                var batch = new List<Ladders.KoliseoLine>();
                while (reader.Read())
                {
                    int level = reader.GetInt32(4);
                    if (band > 0 && !Ladders.InBand(level, band)) continue;
                    var person = new Ladders.Person(reader.GetInt64(0), world, reader.GetInt32(1),
                        reader.GetInt32(2), reader.GetString(3), level);
                    batch.Add(new(0, person, Ladders.WinRate(reader.GetInt32(5), reader.GetInt32(6)),
                        reader.GetInt32(7), reader.GetInt32(8)) { Remote = true });
                }
                rows.AddRange(batch);
            }
            catch (Exception e) when (e is SqliteException or IOException or InvalidCastException or OverflowException or InvalidOperationException)
            {
                Console.WriteLine($"[Koliseo] Skipping unavailable world {world}: {e.GetType().Name}");
            }
        }
        if (rows.Count == local.Count) return local;
        return rows.OrderByDescending(row => row.Rating).ThenBy(row => row.Who.Id).ThenBy(row => row.Who.Server)
            .Select((row, i) => row with { Rank = i + 1 }).ToList();
    }
}
