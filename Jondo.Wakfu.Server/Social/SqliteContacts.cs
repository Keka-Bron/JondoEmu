using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Social;

/// <param name="Name">The character by which it was met.</param>
public sealed record KeptContact(long AccountId, string Name, bool Ignored)
{
    public string Note { get; init; } = "";
}

/// <summary>Whom each account keeps among its friends, or does not want to hear.</summary>
public interface IWakfuContacts
{
    IReadOnlyList<KeptContact> Of(long accountId);

    void Keep(long accountId, KeptContact contact);

    void Drop(long accountId, long contact);

    /// <summary>What an account has written of one of its contacts.</summary>
    void Note(long accountId, long contact, string note);
}

public sealed class SqliteContacts : IWakfuContacts
{
    private readonly string _connection;

    public SqliteContacts(string connectionString)
    {
        _connection = connectionString;
        Run("CREATE TABLE IF NOT EXISTS WakfuContacts (Account INTEGER NOT NULL, Contact INTEGER NOT NULL, Name TEXT NOT NULL, Ignored INTEGER NOT NULL, PRIMARY KEY (Account, Contact))");
        Run("CREATE TABLE IF NOT EXISTS WakfuContactNotes (Account INTEGER NOT NULL, Contact INTEGER NOT NULL, Text TEXT NOT NULL, PRIMARY KEY (Account, Contact))");
    }

    public IReadOnlyList<KeptContact> Of(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Contact, Name, Ignored, (SELECT Text FROM WakfuContactNotes AS notes WHERE notes.Account = WakfuContacts.Account AND notes.Contact = WakfuContacts.Contact) FROM WakfuContacts WHERE Account = $account ORDER BY Name";
        command.Parameters.AddWithValue("$account", accountId);
        using SqliteDataReader row = command.ExecuteReader();
        List<KeptContact> contacts = [];
        while (row.Read())
            contacts.Add(new(row.GetInt64(0), row.GetString(1), row.GetBoolean(2)) { Note = row.IsDBNull(3) ? "" : row.GetString(3) });
        return contacts;
    }

    public void Keep(long accountId, KeptContact contact) =>
        Run("INSERT OR REPLACE INTO WakfuContacts VALUES ($account, $contact, $name, $ignored)",
            ("$account", accountId), ("$contact", contact.AccountId), ("$name", contact.Name), ("$ignored", contact.Ignored));

    public void Note(long accountId, long contact, string note) =>
        Run("INSERT OR REPLACE INTO WakfuContactNotes VALUES ($account, $contact, $note)", ("$account", accountId), ("$contact", contact), ("$note", note));

    public void Drop(long accountId, long contact) =>
        Run("DELETE FROM WakfuContacts WHERE Account = $account AND Contact = $contact", ("$account", accountId), ("$contact", contact));

    private void Run(string text, params (string Name, object Value)[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
