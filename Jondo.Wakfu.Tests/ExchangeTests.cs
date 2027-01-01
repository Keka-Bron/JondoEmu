using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Tests;

public sealed class ExchangeTests : IDisposable
{
    private readonly CharacterStore _store = new();
    private const int Straw = 4278;
    public void Dispose() => _store.Dispose();

    private static long Add(Belongings bags, int kind, int count)
    {
        bags.Add(kind, count, out int left);
        Assert.Equal(0, left);
        return bags.In(bags.Bags.First().Uid).First(i => i.Kind == kind).Uid;
    }

    private static void Fill(Belongings bags, ItemBook book)
    {
        int kind = book.Items.Values.First(i => i.Stack == 1 && i.CanBeTraded && !i.IsForAccountQuests && !i.IsForQuests).Id;
        Add(bags, kind, bags.FreePlaces);
        Assert.Equal(0, bags.FreePlaces);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Full_bags_use_existing_stacks_or_a_slot_freed_by_the_same_trade(bool stack, bool swap)
    {
        if (MapTests.Client is not { } folder)
            return;
        var store = _store.Storage.Items;
        var book = new ItemBook(folder);
        var a = new Belongings(1, store, book);
        var b = new Belongings(2, store, book);
        long straw = Add(a, Straw, 10);
        if (stack)
            Add(b, Straw, 2);
        Fill(b, book);
        var other = b.In(b.Bags.First().Uid).Last();
        store.Pay(22, 100);
        bool done = Belongings.Exchange(new(a, 11, 0, new Dictionary<long, int> { [straw] = 4 }),
            new(b, 22, 40, swap ? new Dictionary<long, int> { [other.Uid] = 1 } : new Dictionary<long, int>()), out _, out _);
        Assert.Equal(stack || swap, done);
        Assert.Equal(done ? 6 : 10, a.Count(Straw));
        Assert.Equal((stack ? 2 : 0) + (done ? 4 : 0), b.Count(Straw));
        Assert.Equal(done ? (40L, 60L) : (0L, 100L), (store.Kamas(11), store.Kamas(22)));
        Assert.Equal(a.Count(Straw), new Belongings(1, store, book).Count(Straw));
        Assert.Equal(b.Count(Straw), new Belongings(2, store, book).Count(Straw));
        Assert.Equal(swap, a.Find(other.Uid) != null);
        Assert.Equal(!swap, b.Find(other.Uid) != null);
        Assert.Equal(0, b.FreePlaces);
    }

    /// <summary>
    /// A fight pays into the bags of everybody from the thread of whoever ends it, while each of them may be looking at its own or moving things: nobody is to find them changed
    /// halfway, and nothing is to be lost or come twice. Two who hand things to each other at once do not wait for ever either.
    /// </summary>
    [Fact]
    public async Task Bags_bear_that_several_threads_use_them_at_once()
    {
        if (MapTests.Client is not { } client)
            return;
        const int times = 400;
        var book = new ItemBook(client);
        var store = _store.Storage.Items;
        var a = new Belongings(1, store, book);
        var b = new Belongings(2, store, book);
        Add(a, Straw, 50);
        Add(b, Straw, 50);
        int put = 100, taken = 0;
        long[] PileOf(Belongings bags) => [.. bags.In(bags.Bags.First().Uid).Take(1).Select(item => item.Uid)];
        void Put(int many)
        {
            a.Add(Straw, many, out int left);
            Interlocked.Add(ref put, many - left);
        }

        void Many(Action<int> what)
        {
            for (int time = 0; time < times; time++)
                what(time);
        }

        Task all = Task.WhenAll(
            Task.Run(() => Many(_ => Assert.Empty(a.Take(Straw, 1_000_000) ?? []))),                     // it looks over them all
            Task.Run(() => Many(_ => { _ = a.Sheets.Count; _ = a.QuestItems.Count; _ = a.Equipment.Count(); })),
            Task.Run(() => Many(_ => Put(2))),
            Task.Run(() => Many(_ => Put(1))),
            Task.Run(() => Many(_ => Interlocked.Add(ref taken, a.Take(Straw, 1) is null ? 0 : 1))),
            Task.Run(() => Many(_ => a.Hand(b, PileOf(a), 0))),
            Task.Run(() => Many(_ => b.Hand(a, PileOf(b), 0))));
        await all.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(put - taken, a.Count(Straw) + b.Count(Straw));
        Assert.Equal((a.Count(Straw), b.Count(Straw)), (new Belongings(1, store, book).Count(Straw), new Belongings(2, store, book).Count(Straw)));
    }

    /// <summary>The client keeps one change for each number, so that the last of two would undo the first.</summary>
    [Fact]
    public void Two_stacks_of_a_kind_come_with_a_single_change_for_each()
    {
        if (MapTests.Client is not { } folder)
            return;
        var store = _store.Storage.Items;
        var book = new ItemBook(folder);
        var (a, b) = (new Belongings(1, store, book), new Belongings(2, store, book));
        int stack = book.Items[Straw].Stack;
        Add(a, Straw, stack + 10);
        OwnedItem[] own = [.. a.In(a.Bags.First().Uid).Where(i => i.Kind == Straw).OrderBy(i => i.Quantity)];
        Assert.True(Belongings.Exchange(new(a, 11, 0, own.ToDictionary(i => i.Uid, i => i.Quantity)), new(b, 22, 0, new Dictionary<long, int>()), out _, out var news));
        Assert.True(news.Count > news.DistinctBy(each => each.Uid).Count());
        var told = InventoryChanges.Joined(news);
        Assert.Equal(b.In(b.Bags.First().Uid).Select(i => (i.Uid, i.Quantity)).Order(), told.Cast<ItemPut>().Select(each => (each.Uid, each.Item.Quantity)).Order());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_changed_stack_or_a_short_second_purse_rolls_back_both_payments(bool changed)
    {
        if (MapTests.Client is not { } folder)
            return;
        var store = _store.Storage.Items;
        var book = new ItemBook(folder);
        var a = new Belongings(1, store, book);
        var b = new Belongings(2, store, book);
        long straw = Add(a, Straw, 10);
        store.Pay(11, 30);
        store.Pay(22, changed ? 100 : 5);
        if (changed)
            new Belongings(1, store, book).Remove(straw, 1);
        Assert.False(Belongings.Exchange(new(a, 11, 30, new Dictionary<long, int> { [straw] = 4 }),
            new(b, 22, 40, new Dictionary<long, int>()), out _, out _));
        Assert.Equal(30, store.Kamas(11));
        Assert.Equal(changed ? 100 : 5, store.Kamas(22));
        Assert.Equal(10, a.Count(Straw));
        Assert.Equal(0, b.Count(Straw));
        Assert.Equal(changed ? 9 : 10, new Belongings(1, store, book).Count(Straw));
        Assert.Equal(0, new Belongings(2, store, book).Count(Straw));
    }
}
