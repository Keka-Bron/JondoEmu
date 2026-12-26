using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Social;

/// <param name="Name">The character by which it was met.</param>
public sealed record KeptContact(long AccountId, string Name, bool Ignored);

/// <summary>Whom each account keeps among its friends, or does not want to hear.</summary>
public interface IWakfuContacts
{
    IReadOnlyList<KeptContact> Of(long accountId);

    void Keep(long accountId, KeptContact contact);

    void Drop(long accountId, long contact);
}

public sealed class SqliteContacts : IWakfuContacts
{
    private readonly string _connection;

    public SqliteContacts(string connectionString)
    {
        _connection = connectionString;
        Run("CREATE TABLE IF NOT EXISTS WakfuContacts (Account INTEGER NOT NULL, Contact INTEGER NOT NULL, Name TEXT NOT NULL, Ignored INTEGER NOT NULL, PRIMARY KEY (Account, Contact))");
    }

    public IReadOnlyList<KeptContact> Of(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Contact, Name, Ignored FROM WakfuContacts WHERE Account = $account ORDER BY Name";
        command.Parameters.AddWithValue("$account", accountId);
        using SqliteDataReader row = command.ExecuteReader();
        List<KeptContact> contacts = [];
        while (row.Read())
            contacts.Add(new(row.GetInt64(0), row.GetString(1), row.GetBoolean(2)));
        return contacts;
    }

    public void Keep(long accountId, KeptContact contact) =>
        Run("INSERT OR REPLACE INTO WakfuContacts VALUES ($account, $contact, $name, $ignored)",
            ("$account", accountId), ("$contact", contact.AccountId), ("$name", contact.Name), ("$ignored", contact.Ignored));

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
