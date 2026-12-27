using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Data;

internal static class SqliteTurn
{
    /// <summary>
    /// Writes something and reads what the database gives back for it. It waits for its turn to write before it begins: a
    /// row that gives its number back finds out too late that another is writing, and fails instead of waiting.
    /// </summary>
    public static object? WriteAndRead(this SqliteCommand command)
    {
        using SqliteTransaction turn = command.Connection!.BeginTransaction();
        command.Transaction = turn;
        object? answer = command.ExecuteScalar();
        turn.Commit();
        return answer;
    }
}
