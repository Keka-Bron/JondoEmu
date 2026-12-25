using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What players report to the moderators: a character, or a line of the chat. Kept for the staff, who read the
/// open ones and close them with ".reports".
/// </summary>
internal static class Dofus2Reports
{
    private const string Tag = "reports";
    private static readonly object Gate = new();
    private static bool _columnsReady;

    /// <summary>The longest chat line and name kept, above what the client's boxes let one write.</summary>
    internal const int LongestLine = 512, LongestName = 64;

    /// <summary>How many reports of one character may be waiting for the staff.</summary>
    internal const int MostOpen = 50;

    /// <summary>A report still open. The line and its channel are empty and -1 when it is about a character.</summary>
    public sealed record Report(long Id, DateTime AtUtc, long ReporterId, long ReportedId, string ReportedName, string Line, int Reason, int Channel);

    /// <summary>The reasons of the report window (AbuseReasons.d2o): id to text id.</summary>
    private static readonly Dictionary<int, int> ReasonTexts = [];
    private static readonly Dictionary<string, D2iFile> Texts = [];

    public static void Open(string clientFolder)
    {
        ReasonTexts.Clear();
        Texts.Clear();
        foreach (var row in D2oFile.Open(Path.Combine(clientFolder, "data", "common", "AbuseReasons.d2o")).ReadAll())
            ReasonTexts[Convert.ToInt32(row["_abuseReasonId"])] = Convert.ToInt32(row["_reasonTextId"]);
        foreach (string language in new[] { "es", "en", "fr" })
        {
            string file = Path.Combine(clientFolder, "data", "i18n", $"i18n_{language}.d2i");
            if (File.Exists(file)) Texts[language] = D2iFile.Open(file);
        }
    }

    /// <summary>The reason as the report window of the client writes it, in the language if the client has it.</summary>
    public static string ReasonOf(int reason, string language) =>
        ReasonTexts.TryGetValue(reason, out int text) && (Texts.GetValueOrDefault(language) ?? Texts.Values.FirstOrDefault())?.GetText(text) is { Length: > 0 } words
            ? words
            : reason.ToString();

    public static void Store(Dofus2Player player, CharacterReportMessage report)
    {
        long reported = Dofus2Ids.CharacterOf((int)report.ReportedId);
        Store(player, reported, DatabaseManager.GetCharacterById(reported)?.Name ?? "", "", report.Reason, -1, 0);
    }

    public static void Store(Dofus2Player player, ChatMessageReportMessage report) =>
        Store(player, DatabaseManager.CharacterIdOfName(report.SenderName), report.SenderName, report.Content, report.Reason, (int)report.Channel, report.Timestamp);

    private static string Short(string text, int most) => text.Length > most ? text[..most] : text;

    private static void Store(Dofus2Player player, long reported, string name, string line, uint reason, int channel, uint said)
    {
        (name, line) = (Short(name, LongestName), Short(line, LongestLine));
        lock (Gate)
        {
            using var connection = Connect();
            using var waiting = connection.CreateCommand();
            waiting.CommandText =
                "SELECT COUNT(*), COALESCE(SUM(ReportedId = $c AND ReportedName = $n AND Line = $l AND Reason = $w AND Said = $s), 0) " +
                "FROM Dofus2Reports WHERE ReporterId = $r AND ClosedBy = 0;";
            waiting.Parameters.AddWithValue("$r", player.Character.Id);
            waiting.Parameters.AddWithValue("$c", reported);
            waiting.Parameters.AddWithValue("$n", name);
            waiting.Parameters.AddWithValue("$l", line);
            waiting.Parameters.AddWithValue("$w", (long)reason);
            waiting.Parameters.AddWithValue("$s", (long)said);
            using (var row = waiting.ExecuteReader())
            {
                row.Read();
                if (row.GetInt64(1) > 0) return; // The same one is waiting already.
                if (row.GetInt64(0) >= MostOpen)
                {
                    Dofus2Log.Warn(Tag, $"character {player.Character.Id} has {MostOpen} reports waiting: this one is not kept");
                    return;
                }
            }
            using var insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO Dofus2Reports (At, ReporterId, ReportedId, ReportedName, Line, Reason, Channel, Said) VALUES ($t, $r, $c, $n, $l, $w, $h, $s);";
            insert.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            insert.Parameters.AddWithValue("$r", player.Character.Id);
            insert.Parameters.AddWithValue("$c", reported);
            insert.Parameters.AddWithValue("$n", name);
            insert.Parameters.AddWithValue("$l", line);
            insert.Parameters.AddWithValue("$w", (long)reason);
            insert.Parameters.AddWithValue("$h", channel);
            insert.Parameters.AddWithValue("$s", (long)said);
            insert.ExecuteNonQuery();
        }
        Dofus2Log.Info(Tag, $"character {player.Character.Id} reports {(line.Length > 0 ? "a chat line" : $"character {reported}")}, reason {reason}");
    }

    /// <summary>The reports nobody has closed, the newest first.</summary>
    public static List<Report> Pending(int most)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText =
                "SELECT Id, At, ReporterId, ReportedId, ReportedName, Line, Reason, Channel FROM Dofus2Reports WHERE ClosedBy = 0 ORDER BY Id DESC LIMIT $m;";
            select.Parameters.AddWithValue("$m", most);
            using var reader = select.ExecuteReader();
            var found = new List<Report>();
            while (reader.Read())
                found.Add(new Report(reader.GetInt64(0),
                    DateTime.Parse(reader.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind),
                    reader.GetInt64(2), reader.GetInt64(3), reader.GetString(4), reader.GetString(5), reader.GetInt32(6), reader.GetInt32(7)));
            return found;
        }
    }

    /// <summary>Marks a report as dealt with; false when it does not exist or is closed already.</summary>
    public static bool Close(long id, long staffAccount)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE Dofus2Reports SET ClosedBy = $a WHERE Id = $i AND ClosedBy = 0;";
            update.Parameters.AddWithValue("$a", staffAccount);
            update.Parameters.AddWithValue("$i", id);
            return update.ExecuteNonQuery() > 0;
        }
    }

    private static SqliteConnection Connect()
    {
        var connection = Dofus2Ledger.Open(
            "CREATE TABLE IF NOT EXISTS Dofus2Reports (Id INTEGER PRIMARY KEY AUTOINCREMENT, At TEXT NOT NULL, ReporterId INTEGER NOT NULL, " +
            "ReportedId INTEGER NOT NULL, ReportedName TEXT NOT NULL, Line TEXT NOT NULL, Reason INTEGER NOT NULL, " +
            "Channel INTEGER NOT NULL DEFAULT -1, Said INTEGER NOT NULL DEFAULT 0, ClosedBy INTEGER NOT NULL DEFAULT 0);");
        if (_columnsReady) return connection;
        using var read = connection.CreateCommand();
        read.CommandText = "SELECT group_concat(name) FROM pragma_table_info('Dofus2Reports');";
        var columns = ((string)read.ExecuteScalar()!).Split(',');
        // A table made before the staff could read it has none of these.
        foreach (string column in new[] { "Channel INTEGER NOT NULL DEFAULT -1", "Said INTEGER NOT NULL DEFAULT 0", "ClosedBy INTEGER NOT NULL DEFAULT 0" })
        {
            if (columns.Contains(column.Split(' ')[0])) continue;
            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE Dofus2Reports ADD COLUMN {column};";
            alter.ExecuteNonQuery();
        }
        _columnsReady = true;
        return connection;
    }
}
