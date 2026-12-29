using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

// 3.6 world event 250, reward table 233. One best result per team, one
// payout per character (their best team) and week, scoped to the world.
internal static class GargandiasWeek
{
    internal static bool Active => Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal);
    internal readonly record struct Prize(int Orichor, long Xp, int Ornament = 0, int Title = 0);
    internal static Prize Reward(long rank, long teams) => rank switch
    {
        _ when rank < 1 || rank > teams => default,
        1 => new(100, 200000000, 170, 494),
        2 => new(100, 200000000, 169),
        3 => new(100, 200000000, 168),
        <= 10 => new(100, 150000000),
        <= 100 => new(75, 50000000),
        _ when rank * 2 <= teams => new(20, 10000000),
        _ => new(10, 0)
    };

    // Spell 31351 grades 4, 5, 6 (effect 3105). Wave 1 starts the first phase.
    internal static long Score(long damage, int wave) => damage + (wave switch
    {
        >= 4 => 600000L, 3 => 300000L, 2 => 100000L, _ => 0L
    });

    internal static void Finish(FightInstance fight, bool won)
    {
        if (!won || fight.RoleplayMapId != Gargandias.GraogarmRoom || !Active ||
            !fight.Todos.Any(x => x.MonsterId == Gargandias.Titan)) return;
        var ids = fight.Azul.Where(x => x.Id > 0 && !x.IsMonster && !x.EsInvocado && !x.IsCompanion && !x.IsBot)
                            .Select(x => x.Id).Distinct().OrderBy(x => x).ToArray();
        if (ids.Length is < 1 or > 4) return;
        var score = Score(ids.Sum(id => (long)fight.StatisticsOf(id).TotalDamage), fight.WaveNumber);
        var now = DateTimeOffset.UtcNow;
        if (score <= 0 || !Gargandias.IsOpen(now)) return;
        try
        {
            using var db = Open();
            Record(db, Gargandias.WeekKey(now), ids, score);
        }
        catch (SqliteException e) { Console.WriteLine($"[Gargandias] Recording score: {e.Message}"); }
    }

    private static SqliteConnection Open()
    {
        var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        return db;
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction tx, string sql,
        params (string Name, object Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    internal static void Record(SqliteConnection db, long week, long[] ids, long score)
    {
        using var tx = db.BeginTransaction();
        using var schema = Command(db, tx, @"
            CREATE TABLE IF NOT EXISTS TitanTeams(World INTEGER, Week INTEGER, Team TEXT, Score INTEGER,
                PRIMARY KEY(World, Week, Team));
            CREATE TABLE IF NOT EXISTS TitanMembers(World INTEGER, Week INTEGER, Team TEXT, Player INTEGER,
                PRIMARY KEY(Player, Week, World, Team));
            CREATE TABLE IF NOT EXISTS TitanPrizes(Player INTEGER, Week INTEGER, Place INTEGER, Ornament INTEGER,
                PRIMARY KEY(Player, Week));");
        schema.ExecuteNonQuery();
        int? world = null;
        string team = string.Join(",", ids.OrderBy(x => x));
        foreach (long id in ids)
        {
            using var who = Command(db, tx, "SELECT ServerId FROM Characters WHERE Id=$id", ("$id", id));
            if (who.ExecuteScalar() is not long server || (world.HasValue && world != server)) return;
            world = checked((int)server);
            using var member = Command(db, tx, "INSERT OR IGNORE INTO TitanMembers VALUES($s,$w,$t,$id)",
                ("$s", server), ("$w", week), ("$t", team), ("$id", id));
            member.ExecuteNonQuery();
        }
        if (world == null) return;
        using var run = Command(db, tx, @"INSERT INTO TitanTeams VALUES($s,$w,$t,$score)
            ON CONFLICT(World,Week,Team) DO UPDATE SET Score=MAX(Score,excluded.Score)",
            ("$s", world.Value), ("$w", week), ("$t", team), ("$score", score));
        run.ExecuteNonQuery();
        tx.Commit();
    }

    // Before loading the character, so inventory and stats are read from the
    // same committed result. A failed insert rolls back the entire award.
    internal static void Collect(long id)
    {
        if (!Active) return;
        try
        {
            using var db = Open();
            using var exists = db.CreateCommand();
            exists.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='TitanMembers'";
            if (exists.ExecuteScalar() == null) return;
            long week = Gargandias.WeekKey(DateTimeOffset.UtcNow);
            foreach (var row in Pending(db, id, week))
                Pay(db, id, row.Week, row.Place, row.Count, DatabaseManager.NextItemUid());
        }
        catch (SqliteException e) { Console.WriteLine($"[Gargandias] Deferred prize for {id}: {e.Message}"); }
    }

    internal static List<(long Week, long Place, long Count)> Pending(SqliteConnection db, long id, long week)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = @"
            WITH Best AS (
                SELECT m.World,m.Week,MAX(t.Score) AS Points FROM TitanMembers m
                JOIN TitanTeams t USING(World,Week,Team)
                WHERE m.Player=$id AND m.Week<$w AND NOT EXISTS
                  (SELECT 1 FROM TitanPrizes p WHERE p.Player=$id AND p.Week=m.Week)
                GROUP BY m.World,m.Week)
            SELECT b.Week,1+SUM(t.Score>b.Points),COUNT(*) FROM Best b
              JOIN TitanTeams t USING(World,Week) GROUP BY b.World,b.Week ORDER BY b.Week";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$w", week);
        using var rows = cmd.ExecuteReader();
        var result = new List<(long, long, long)>();
        while (rows.Read()) result.Add((rows.GetInt64(0), rows.GetInt64(1), rows.GetInt64(2)));
        return result;
    }

    internal static void Pay(SqliteConnection db, long id, long week, long place, long count, long uid)
    {
        var prize = Reward(place, count);
        if (prize.Orichor == 0) return;
        using var tx = db.BeginTransaction();
        using var claim = Command(db, tx, "INSERT OR IGNORE INTO TitanPrizes VALUES($id,$w,$r,$o)",
            ("$id", id), ("$w", week), ("$r", place), ("$o", prize.Ornament));
        if (claim.ExecuteNonQuery() != 1) return;
        using var read = Command(db, tx, "SELECT Level,Experience FROM Characters WHERE Id=$id", ("$id", id));
        long xp;
        int old;
        using (var row = read.ExecuteReader())
        {
            if (!row.Read()) return;
            old = row.GetInt32(0);
            xp = checked(row.GetInt64(1) + prize.Xp);
        }
        int level = Math.Max(old, ExperienceTable.LevelForXp(xp));
        int points = Math.Max(0, Math.Min(CharacteristicRules.MaxLevelWithStats, level) - old) * 5;
        using var give = Command(db, tx, @"
            UPDATE Characters SET Level=$l,Experience=$xp,RemainingPoints=RemainingPoints+$points WHERE Id=$id;
            INSERT INTO CharacterItems(CharacterId,Uid,Gid,Quantity,Position,Effects) VALUES($id,$uid,15206,$qty,63,'[]');",
            ("$id", id), ("$l", level), ("$xp", xp), ("$points", points), ("$uid", uid), ("$qty", prize.Orichor));
        give.ExecuteNonQuery();
        if (prize.Title != 0)
        {
            using var title = Command(db, tx, "INSERT OR IGNORE INTO CharacterTitles(CharacterId,TitleId) VALUES($id,$t)",
                ("$id", id), ("$t", prize.Title));
            title.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
