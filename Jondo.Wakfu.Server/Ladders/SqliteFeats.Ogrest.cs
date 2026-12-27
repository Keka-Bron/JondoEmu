using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Ladders;

public sealed partial class SqliteFeats
{
    internal const long Target = 150_000_000;

    internal void OgrestVictory(long[] party, long damage, DateTimeOffset now)
    {
        if (party.Length is < 1 or > 6 || party.Any(id => id <= 0) || party.Distinct().Count() != party.Length || damage < party.Length)
            return;
        int day = GameCalendar.Day(now).DayNumber;
        using var db = Open();
        using var tx = db.BeginTransaction();
        foreach (long id in party)
        {
            using var save = Command(db, """
                INSERT INTO WakfuOgrest VALUES($0,$1,$2)
                ON CONFLICT(Day,Character) DO UPDATE SET Score=MAX(Score,excluded.Score)
                """, day, id, damage / party.Length);
            save.Transaction = tx;
            save.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // Only closed days count. A better score today cannot obscure yesterday's record.
    internal long Progrest(DateTimeOffset now)
    {
        var day = GameCalendar.Day(now);
        using var db = Open();
        using var read = Command(db, """
            SELECT COALESCE(SUM(Best),0) FROM (
                SELECT MAX(Score) AS Best FROM WakfuOgrest WHERE Day >= $0 AND Day < $1
                GROUP BY Character ORDER BY Best DESC LIMIT 500)
            """, day.DayNumber - day.Day + 1, day.DayNumber);
        return (long)read.ExecuteScalar()!;
    }

    internal bool Calm(DateTimeOffset now) => Progrest(now) >= Target;
}
