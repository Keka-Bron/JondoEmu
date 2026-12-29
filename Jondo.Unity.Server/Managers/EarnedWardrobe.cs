using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Protocol.Game;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

internal sealed class EarnedWardrobe
{
    internal static bool Enabled => ServerSettings.Current.EarnTitlesAndOrnaments &&
        Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal);

    internal readonly HashSet<int> Titles = new();
    internal readonly HashSet<int> Ornaments = new();

    internal TitlesAndOrnamentsEvent Filter(TitlesAndOrnamentsEvent source) => source with
    {
        Titles = source.Titles.Where(Titles.Contains).ToArray(),
        Ornaments = source.Ornaments.Where(Ornaments.Contains).ToArray()
    };

    internal static void Grant(long id, IEnumerable<int> ornaments)
    {
        if (!Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal)
            || !ornaments.Any()) return;
        try
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var tx = db.BeginTransaction();
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS CharacterOrnaments36(
                CharacterId INTEGER, Ornament INTEGER, PRIMARY KEY(CharacterId,Ornament));";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "INSERT OR IGNORE INTO CharacterOrnaments36 VALUES($id,$o)";
            cmd.Parameters.AddWithValue("$id", id);
            var p = cmd.Parameters.Add("$o", SqliteType.Integer);
            foreach (int ornament in ornaments.Where(x => x > 0))
            {
                p.Value = ornament;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        catch (SqliteException e) { Console.WriteLine($"[Wardrobe] Grant failed for {id}: {e.Message}"); }
    }

    internal static EarnedWardrobe Of(long id)
    {
        try
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            var owned = Read(db, id, DateTimeOffset.UtcNow);
            int league = KoliseoLadder.SeasonOrnament(id);
            if (league > 0)
            {
                owned.Ornaments.Add(league);
                owned.Titles.Add(KoliseoLadder.TitleFor(league));
            }
            return owned;
        }
        catch (SqliteException e)
        {
            Console.WriteLine($"[Wardrobe] Ownership unavailable for {id}: {e.Message}");
            return new();
        }
    }

    internal static EarnedWardrobe Read(SqliteConnection db, long id, DateTimeOffset now)
    {
        var owned = new EarnedWardrobe();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
        var tables = new HashSet<string>();
        using (var names = cmd.ExecuteReader()) while (names.Read()) tables.Add(names.GetString(0));
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$week", GuildStore.WeekOf(now.AddDays(-7)));
        void Add(string table, string sql, Action<int> save)
        {
            if (!tables.Contains(table)) return;
            cmd.CommandText = sql;
            using var rows = cmd.ExecuteReader();
            while (rows.Read()) if (rows.GetInt32(0) > 0) save(rows.GetInt32(0));
        }

        Add("CharacterTitles", "SELECT TitleId FROM CharacterTitles WHERE CharacterId=$id",
            value => { if (!KoliseoLadder.IsLeagueTitle(value)) owned.Titles.Add(value); });
        Add("CharacterOrnaments36", "SELECT Ornament FROM CharacterOrnaments36 WHERE CharacterId=$id",
            value => owned.Ornaments.Add(value));
        // Reconstruct unconditional rewards earned before ornament grants were recorded.
        Add("CharacterAchievements", "SELECT AchievementId FROM CharacterAchievements WHERE CharacterId=$id AND Claimed=1",
            achievement =>
            {
                if (Achievements.Book?.Of(achievement)?.Rewards is not { } rewards) return;
                foreach (var reward in rewards.Where(x => string.IsNullOrEmpty(x.Criterion)))
                {
                    owned.Titles.UnionWith(reward.Titles);
                    owned.Ornaments.UnionWith(reward.Ornaments);
                }
            });
        Add("TitanPrizes", "SELECT Ornament FROM TitanPrizes WHERE Player=$id", value => owned.Ornaments.Add(value));
        Add("RaidPodium36", "SELECT Title FROM RaidPodium36 WHERE Player=$id", value => owned.Titles.Add(value));
        Add("RaidPodium36", "SELECT Ornament FROM RaidPodium36 WHERE Player=$id AND Week=$week", value => owned.Ornaments.Add(value));
        return owned;
    }
}
