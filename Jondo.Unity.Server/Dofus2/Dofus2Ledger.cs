using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Database;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The moves of goods: items, kamas, deeds and mounts that go from one hand to another. What a move writes is one
/// transaction of dofus2.db, and a move that fails half way leaves the database and the memory as they were. Every
/// store that takes part opens its connection here and has this gate for its own: a thread that held a store's gate
/// while it waits for the database would lock up against the move that wants that gate. Nothing is awaited inside a
/// move: it is checked and done in one go, and told afterwards.
/// </summary>
internal static class Dofus2Ledger
{
    private const string Tag = "ledger";

    private static readonly Lazy<string> Prepared = new(() =>
    {
        // Readers and the move that writes do not wait for each other, as in the other databases.
        using var connection = new SqliteConnection(Paths.Dofus2ConnectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
        pragma.ExecuteNonQuery();
        return Paths.Dofus2ConnectionString;
    }, LazyThreadSafetyMode.PublicationOnly);

    /// <summary>
    /// The database of the 2.x characters and all that is theirs, dofus2.db, shared by every installed version. What the
    /// 2.x server reads of the game itself (monsters, drops, doors) is still in world.db.
    /// </summary>
    public static string ConnectionString => Prepared.Value;

    /// <summary>The one gate of everything that moves goods. The thread that has it can take it again.</summary>
    public static readonly object Gate = new();

    /// <summary>The tables already made sure of.</summary>
    private static readonly HashSet<string> Ready = [];

    /// <summary>A move under way: its connection, how to put the memory back, and the tables it made.</summary>
    private sealed class Move(SqliteConnection connection)
    {
        public SqliteConnection Connection { get; } = connection;
        public Stack<Action> Back { get; } = new();
        public List<string> Tables { get; } = [];
        public bool Broken { get; set; }
    }

    [ThreadStatic] private static Move? _running;

    /// <summary>A connection that stays open through the "using" of the stores until its move ends.</summary>
    private sealed class SharedConnection(string text) : SqliteConnection(text)
    {
        public bool Shared { get; set; } = true;

        protected override void Dispose(bool disposing)
        {
            if (!Shared) base.Dispose(disposing);
        }
    }

    /// <summary>Whether this thread is in the middle of a move.</summary>
    public static bool Moving => _running is not null;

    /// <summary>
    /// A connection to dofus2.db: the one of the move this thread is making, or a new one. The tables are the CREATE
    /// statements of the store that asks, run the first time.
    /// </summary>
    public static SqliteConnection Open(string tables = "")
    {
        if (_running is { } move)
        {
            Prepare(move.Connection, tables, move);
            return move.Connection;
        }
        var connection = new SqliteConnection(ConnectionString).WithNames();
        try
        {
            connection.Open();
            Prepare(connection, tables, null);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Prepare(SqliteConnection connection, string tables, Move? move)
    {
        if (tables.Length == 0) return;
        lock (Gate)
        {
            if (Ready.Contains(tables)) return;
            using var create = connection.CreateCommand();
            create.CommandText = tables;
            create.ExecuteNonQuery();
            Ready.Add(tables);
            move?.Tables.Add(tables);
        }
    }

    /// <summary>
    /// Makes one move of goods. If it throws, nothing of it stays: the database rolls back, the bags and purses of the
    /// players given are put back, and so is whatever the stores asked for with <see cref="Undo"/> and
    /// <see cref="Keep"/>. A move made inside another is part of it.
    /// </summary>
    public static void Together(Action move, params Dofus2Player[] whose) => Together(() => { move(); return true; }, whose);

    public static T Together<T>(Func<T> move, params Dofus2Player[] whose)
    {
        lock (Gate)
        {
            if (_running is { } outer)
            {
                KeepPlayers(whose);
                try { return move(); }
                catch
                {
                    outer.Broken = true;
                    throw;
                }
            }

            var connection = new SharedConnection(ConnectionString);
            connection.WithNames();
            try
            {
                connection.Open();
                using var transaction = connection.BeginTransaction();
                var running = _running = new Move(connection);
                try
                {
                    KeepPlayers(whose);
                    var result = move();
                    if (running.Broken) throw new InvalidOperationException("a part of the move of goods failed");
                    transaction.Commit();
                    return result;
                }
                catch
                {
                    PutBack(running, transaction);
                    throw;
                }
                finally { _running = null; }
            }
            finally
            {
                connection.Shared = false;
                connection.Dispose();
            }
        }
    }

    private static void PutBack(Move move, SqliteTransaction transaction)
    {
        try { transaction.Rollback(); }
        catch (Exception ex) { Dofus2Log.Warn(Tag, $"The move could not be rolled back by hand: {ex.Message}"); }
        foreach (var tables in move.Tables) Ready.Remove(tables);
        while (move.Back.TryPop(out var back))
        {
            try { back(); }
            catch (Exception ex) { Dofus2Log.Warn(Tag, $"Something of a failed move stays in memory: {ex}"); }
        }
    }

    private static void KeepPlayers(Dofus2Player[] whose)
    {
        foreach (var player in whose)
        {
            Keep(player.Inventory);
            var progress = player.Progress;
            long kamas = progress.Kamas;
            Undo(() => progress.Kamas = kamas);
        }
    }

    /// <summary>What to do if the move under way fails. The last one asked for goes first; outside a move, nothing.</summary>
    public static void Undo(Action back) => _running?.Back.Push(back);

    /// <summary>These items are put back as they are now if the move under way fails.</summary>
    public static void Keep(Dofus2Bag bag)
    {
        if (_running is null) return;
        Dofus2Item[] before = [.. bag];
        Undo(() => bag.Become(before));
        foreach (var item in before) Keep(item);
    }

    /// <summary>The item is put back as it is now if the move under way fails.</summary>
    public static void Keep(Dofus2Item item)
    {
        if (_running is null) return;
        var (quantity, position, effects) = (item.Quantity, item.Position, item.Effects.ToArray());
        Undo(() =>
        {
            item.Quantity = quantity;
            item.Position = position;
            if (item.Effects.SequenceEqual(effects)) return;
            item.Effects.Clear();
            item.Effects.AddRange(effects);
        });
    }
}
