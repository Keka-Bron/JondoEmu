using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Ladders;

public sealed partial class SqliteFeats
{
    internal const long Target = Protocol.Messages.SystemConfiguration.OgrestTarget;

    private static void RecordScores(Microsoft.Data.Sqlite.SqliteConnection db, long[] party, long score, DateTimeOffset now)
    {
        int day = GameCalendar.Day(now).DayNumber;
        foreach (long id in party)
        {
            using var save = Command(db, """
                INSERT INTO WakfuOgrest VALUES($0,$1,$2)
                ON CONFLICT(Day,Character) DO UPDATE SET Score=MAX(Score,excluded.Score)
                """, day, id, score);
            save.ExecuteNonQuery();
        }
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
