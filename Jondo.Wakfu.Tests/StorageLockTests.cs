using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>A player's report: with some 158 simulated players about, the database was locked and people could not move.</summary>
public sealed class StorageLockTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"wakfu-lock-{Guid.NewGuid():N}.db");

    private string Connection => "Data Source=" + _file.Replace('\\', '/');

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string end in new[] { "", "-wal", "-shm" })
            File.Delete(_file + end);
    }

    private string Mode()
    {
        using var db = new SqliteConnection(Connection);
        db.Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        return (string)command.ExecuteScalar()!;
    }

    /// <summary>Somebody who reads for long keeps nobody from writing. As it was, whoever had to write waited for the reader, and in the end gave up.</summary>
    [Fact]
    public void Who_reads_keeps_nobody_from_writing()
    {
        WakfuStorage storage = WakfuStorage.In(Connection);
        Assert.Equal("wal", Mode());
        WakfuCharacter who = storage.Characters.Add(new WakfuCharacter(0, 1, "Lockfixture", 8, [], new Place(1, 0, 0, 0)))!;

        using var reader = new SqliteConnection(Connection);
        reader.Open();
        using SqliteTransaction reading = reader.BeginTransaction(deferred: true);
        using SqliteCommand all = reader.CreateCommand();
        (all.Transaction, all.CommandText) = (reading, "SELECT COUNT(*) FROM WakfuCharacters");
        Assert.Equal(1L, all.ExecuteScalar());

        Task write = Task.Run(() => storage.Characters.Save(who with { Place = new Place(1, 7, 7, 0) }));
        Assert.True(write.Wait(TimeSpan.FromSeconds(10)));
        reading.Commit();
        Assert.Equal(7, storage.Characters.Find(who.Id)!.Place.X);
    }

    /// <summary>A database of before, with its characters, changes to the log as the server starts, and keeps them.</summary>
    [Fact]
    public void A_database_of_before_goes_over_to_the_log_with_all_it_had()
    {
        long id = new SqliteCharacters(Connection).Add(new WakfuCharacter(0, 1, "Lockfixture", 8, [], new Place(1, 3, 4, 0)))!.Id;
        Assert.Equal("delete", Mode());
        SqliteConnection.ClearAllPools();
        Assert.Equal((3, 4), WakfuStorage.In(Connection).Characters.Find(id) is { } kept ? (kept.Place.X, kept.Place.Y) : default);
        Assert.Equal("wal", Mode());
    }
}
