using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The moves of goods: whole or not at all, in the database and in memory, and the bags others look through.</summary>
[Collection(Dofus2CommerceCollection.Name)]
public sealed class Dofus2LedgerTests : IDisposable
{
    private const string Table = "LedgerTests";

    public Dofus2LedgerTests() => Dofus2CommerceStore.Run($"CREATE TABLE IF NOT EXISTS {Table} (Id INTEGER PRIMARY KEY);");

    public void Dispose() => Dofus2CommerceStore.Run($"DROP TABLE {Table};");

    private static void Write(int id) => Dofus2CommerceStore.Run($"INSERT INTO {Table} (Id) VALUES ($0);", id);

    private static int[] Rows() => [.. Dofus2CommerceStore.Read($"SELECT Id FROM {Table} ORDER BY Id;", r => r.GetInt32(0))];

    private static Dofus2Item Item(long uid, int quantity) => new() { Uid = uid, Gid = 1, Quantity = quantity, Position = Dofus2Items.Bag };

    [Fact]
    public void A_move_is_one_transaction_that_every_store_writes_in()
    {
        Dofus2Ledger.Together(() =>
        {
            Assert.True(Dofus2Ledger.Moving);
            var shared = Dofus2Ledger.Open();
            using (var command = shared.CreateCommand()) Assert.NotNull(command.Transaction);
            Write(1);
            // The store has let go of the connection, which goes on being the move's.
            Assert.Same(shared, Dofus2Ledger.Open());
            Dofus2Ledger.Together(() => Write(2));
            Assert.Equal([1, 2], Rows());
            // Another connection sees nothing yet.
            Assert.Empty(Task.Run(() =>
            {
                using var other = new Microsoft.Data.Sqlite.SqliteConnection(Jondo.Unity.Server.DatabaseManager.WorldConnectionString);
                other.Open();
                using var look = other.CreateCommand();
                look.CommandText = $"SELECT Id FROM {Table};";
                using var reader = look.ExecuteReader();
                return reader.Read() ? new[] { reader.GetInt32(0) } : [];
            }).Result);
        });
        Assert.False(Dofus2Ledger.Moving);
        Assert.Equal([1, 2], Rows());
    }

    [Fact]
    public void A_move_that_fails_leaves_the_database_and_the_memory_as_they_were()
    {
        var (first, second) = (Item(1, 10), Item(2, 5));
        first.Effects.Add((7, 1));
        var bag = new Dofus2Bag([first, second]);
        int price = 1;
        Assert.Throws<InvalidOperationException>(() => Dofus2Ledger.Together(() =>
        {
            Dofus2Ledger.Keep(bag);
            Dofus2Ledger.Undo(() => price = 1);
            Write(1);
            price = 9;
            first.Quantity = 3;
            first.Position = 6;
            first.Effects.Clear();
            bag.Remove(second);
            bag.Add(Item(3, 1));
            throw new InvalidOperationException("half way");
        }));
        Assert.False(Dofus2Ledger.Moving);
        Assert.Empty(Rows());
        Assert.Equal(1, price);
        Assert.Equal([first, second], bag.ToArray());
        Assert.Equal((10, Dofus2Items.Bag, (7, 1)), (first.Quantity, first.Position, first.Effects.Single()));
        Dofus2Ledger.Together(() => Write(1));
        Assert.Equal([1], Rows());
    }

    [Fact]
    public void A_part_that_fails_takes_the_whole_move_with_it_even_when_somebody_catches_it()
    {
        Assert.Throws<InvalidOperationException>(() => Dofus2Ledger.Together(() =>
        {
            Write(1);
            try { Dofus2Ledger.Together(() => { Write(2); throw new ArgumentException("inside"); }); }
            catch (ArgumentException) { }
        }));
        Assert.Empty(Rows());
    }

    [Fact]
    public async Task Stores_and_moves_of_many_threads_wait_for_each_other_and_never_lock_up()
    {
        var all = Enumerable.Range(0, 4).Select(t => Task.Run(() =>
        {
            for (int i = 0; i < 25; i++)
            {
                int id = t * 1000 + i;
                if (t % 2 == 0) Write(id);
                else Dofus2Ledger.Together(() => { Write(id); Rows(); Write(id + 500); });
            }
        }));
        await Task.WhenAll(all).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(150, Rows().Length);
    }

    [Fact]
    public async Task A_bag_can_be_looked_through_while_it_changes()
    {
        var bag = new Dofus2Bag(Enumerable.Range(1, 50).Select(i => Item(i, 1)));
        using var over = new CancellationTokenSource();
        var looking = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            while (!over.IsCancellationRequested)
            {
                Assert.True(bag.Sum(i => i.Quantity) >= 50);
                Assert.All(bag.ToList(), Assert.NotNull);
                Assert.NotNull(bag.FirstOrDefault(i => i.Uid == 50));
                Assert.True(bag.OrderBy(i => i.Uid).ToArray().Length >= 50);
            }
        })).ToArray();
        for (int i = 100; i < 3000; i++)
        {
            var item = Item(i, 1);
            bag.Add(item);
            Assert.True(bag.Remove(item));
        }
        over.Cancel();
        await Task.WhenAll(looking);
        Assert.Equal(50, bag.Count);
    }
}
