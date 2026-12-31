using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

/// <summary>
/// Selling at a marketplace with the bank and the haven bag switched on: the counts the window
/// gets, which place a lot leaves, and that nothing is lost when a step of the sale fails.
/// </summary>
[Collection("MapManager")]
public sealed class MarketplaceStorageTests
{
    private const long Map = 54530069;
    private const string Mark = "[[123,7,0,0]]", Bound = "[[982,0,0,0]]";
    private static readonly ObjectStorage[] Both = [ObjectStorage.Bank, ObjectStorage.HavenBag];

    /// <summary>A resource and the marketplace that takes it in lots of up to a thousand.</summary>
    private static (Marketplaces.House House, int Gid) Resource()
    {
        if (SkillManager.Count == 0) SkillManager.Initialize();
        if (RecipeManager.Count == 0) RecipeManager.Initialize();
        Marketplaces.Initialize();
        MarketplaceListings.Initialize();
        var houses = Marketplaces.All.Where(h => h.LotIndex(1000) >= 0).OrderBy(h => h.Id).ToList();
        return Enumerable.Range(1, 600).SelectMany(RecipeManager.ForSkill).SelectMany(r => r.Ingredients).Select(i => i.ItemId)
            .Distinct().Order().Where(gid => !InvisibleItems.Conceal(gid, 0))
            .Select(gid => (House: houses.FirstOrDefault(h => Forgemagic.TemplateOf(gid) is { } t && h.Accepts(t.Type)
                                                              && (h.MaxItemLevel == 0 || t.Level <= h.MaxItemLevel)), gid))
            .First(x => x.House != null)!;
    }

    private sealed class Seller : IAsyncDisposable
    {
        public required ClientPipe Pipe { get; init; }
        public required GameEntryService Entry { get; init; }
        public required Marketplaces.House House { get; init; }
        public required int Gid { get; init; }
        public GameSession Session => Pipe.Session;
        public long Id => Session.CharacterId;
        public AccountOnServer Owner => AccountOnServer.Of(Session);

        public static async Task<Seller> OpenAsync(long account, long id)
        {
            var (house, gid) = Resource();
            var pipe = await ClientPipe.OpenAsync(account, id, Map, "Seller");
            Run("DELETE FROM Characters WHERE Id=$a", id);
            Run("INSERT INTO Characters (Id, AccountId, Name, Breed, Sex, ServerId) VALUES ($a, $b, 'Seller' || $a, 8, 0, $c)",
                id, account, pipe.Session.ServerId);
            var seller = new Seller { Pipe = pipe, Entry = new(pipe.Session, new GameEntryBackend()), House = house, Gid = gid };
            seller.Clean();
            pipe.Session.State.CharacterLevel = 200;
            pipe.Session.State.Kamas = 10_000;
            pipe.Session.State.Marketplace = new() { House = house.Id, Selling = true };
            return seller;
        }

        public async Task HoldAsync(int bag, int bank, int chest, string effects = "")
        {
            if (bag > 0) Assert.NotNull(TradeHandler.Receive(Session, Gid, bag, effects));
            if (bank > 0) Assert.True(await Bank.AddItemAsync(Owner, Gid, bank, effects));
            if (chest == 0) return;
            // Put there past the bag's own stack, which is left as it was.
            long uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, Id, Gid, chest, Equipment.Bag, effects));
            Assert.NotNull(StorageStacks.Put(StorageStacks.HavenBag(Id), Id, uid, chest));
        }

        public (int Bag, int Bank, int Chest) Holds
            => (DatabaseManager.LoadInventory(Id).Where(i => i.ItemId == Gid).Sum(i => i.Quantity),
                Bank.ItemsOf(Owner).Where(i => i.Gid == Gid).Sum(i => i.Quantity),
                HavenBagStore.ChestOf(Id).Where(i => i.Gid == Gid).Sum(i => i.Quantity));

        /// <summary>What the bag of the running game says, which must be what is written.</summary>
        public int InMemory => Equipment.All(Session).Where(i => i.Template == Gid && i.Position == Equipment.Bag).Sum(i => i.Quantity);

        public IReadOnlyList<MarketplaceListings.Listing> OnSale => MarketplaceListings.OfAccount(House.Id, Session.AccountId);

        public async Task<IReadOnlyList<ObjectItem>> SwitchAsync(params ObjectStorage[] on)
        {
            await Pipe.DispatchAsync(new InventorySourceSelectionRequest(on, InventorySourceContext.BidHouse), Entry);
            return ItemsOf(await Pipe.Until<InventoryContentEvent>());
        }

        public IReadOnlyList<ObjectItem> ItemsOf(InventoryContentEvent told)
            => told.Objects.Select(o => o.Item).Where(i => i.Gid == Gid).ToList();

        public Task SellAsync(int uid, int lot, long price = 1000)
            => Pipe.DispatchAsync(new ExchangeObjectMovePricedRequest(price, uid, lot), Entry);

        /// <summary>From here to the end of the block, the table refuses what is written about this account.</summary>
        public IDisposable Refusing(string table, string when)
        {
            Run($"CREATE TRIGGER Refuses{Id} BEFORE {when} BEGIN SELECT RAISE(ABORT, 'refused by the test'); END");
            return new Undo(() => Run($"DROP TRIGGER IF EXISTS Refuses{Id}"));
        }

        private sealed class Undo(Action action) : IDisposable { public void Dispose() => action(); }

        private void Clean()
        {
            Run($"DROP TRIGGER IF EXISTS Refuses{Id}");
            Run("DELETE FROM CharacterItems WHERE CharacterId=$a", Id);
            Run("DELETE FROM BankItems WHERE AccountId=$a", Session.AccountId);
            Run("DELETE FROM StorageItems WHERE Storage LIKE 'havenbag:' || $a || ':%'", Session.AccountId);
            MarketplaceListings.EraseAccount(Session.AccountId);
        }

        public async ValueTask DisposeAsync()
        {
            Clean();
            Run("DELETE FROM Characters WHERE Id=$a", Id);
            await Pipe.DisposeAsync();
        }

        private static void Run(string sql, params object[] values)
        {
            Bank.EnsureTables();
            StorageStacks.EnsureTables();
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + (char)('a' + i), values[i]);
            command.ExecuteNonQuery();
        }
    }

    [Fact]
    public async Task The_switches_count_what_each_place_holds_until_the_marketplace_closes()
    {
        await using var him = await Seller.OpenAsync(8_810_300_101, 8_810_300_101);
        await him.HoldAsync(3, 5, 7);

        var all = Assert.Single(await him.SwitchAsync(Both));
        Assert.Equal(15, all.Quantity);
        Assert.Equal([new(3, ObjectStorage.Inventory), new(5, ObjectStorage.Bank), new(7, ObjectStorage.HavenBag)], all.StorageQuantities);
        Assert.Equal(10, Assert.Single(await him.SwitchAsync(ObjectStorage.HavenBag)).Quantity);
        Assert.Equal(3, Assert.Single(await him.SwitchAsync()).Quantity);

        await him.SwitchAsync(Both);
        await him.Pipe.DispatchAsync(new DialogLeaveRequest(), him.Entry);
        await him.Pipe.Until<ExchangeLeaveEvent>();
        Assert.Equal(3, Assert.Single(him.ItemsOf(await him.Pipe.Until<InventoryContentEvent>())).Quantity);
        Assert.Equal((3, 5, 7), him.Holds);
    }

    [Theory]
    [InlineData(1, 3, 50, 2000)]
    [InlineData(10, 0, 44, 2000)]
    [InlineData(100, 0, 0, 1954)]
    [InlineData(1000, 0, 0, 1054)]
    public async Task A_lot_leaves_the_bag_then_the_bank_then_the_haven_bag(int lot, int bag, int bank, int chest)
    {
        await using var him = await Seller.OpenAsync(8_810_300_110 + lot, 8_810_300_110 + lot);
        await him.HoldAsync(4, 50, 2000, Mark);
        int uid = Assert.Single(await him.SwitchAsync(Both)).Uid;

        await him.SellAsync(uid, lot);

        var listed = await him.Pipe.Until<ExchangeBidHouseItemAddedEvent>();
        Assert.Equal((him.Gid, lot, 1000L), (listed.Item!.Gid, listed.Item.Quantity, listed.Price));
        // The card goes by the bag's stack: on with all that is left while there is one, closed after.
        if (bag == 0) Assert.Equal(uid, (await him.Pipe.Until<ObjectDeletedEvent>()).ObjectUid);
        else
        {
            var left = await him.Pipe.Until<ObjectQuantityEvent>();
            Assert.Equal((uid, 2054 - lot), (left.Object.ObjectUid, left.Object.Quantity));
        }
        var told = Assert.Single(him.ItemsOf(await him.Pipe.Until<InventoryContentEvent>()));
        Assert.Equal(2054 - lot, told.Quantity);
        Assert.Equal(new[] { (bag, ObjectStorage.Inventory), (bank, ObjectStorage.Bank), (chest, ObjectStorage.HavenBag) }.Where(s => s.Item1 > 0),
                     told.StorageQuantities.Select(q => (q.Quantity, q.Storage)));
        Assert.Equal((bag, bank, chest), him.Holds);
        Assert.Equal(bag, him.InMemory);
        Assert.Equal(lot, Assert.Single(him.OnSale).Quantity);
        Assert.Equal(10_000 - him.House.Tax(1000), him.Session.State.Kamas);
    }

    [Fact]
    public async Task Lot_after_lot_sells_an_item_the_bag_has_none_of_until_it_is_gone()
    {
        await using var him = await Seller.OpenAsync(8_810_300_102, 8_810_300_102);
        await him.HoldAsync(0, 15, 15);
        int uid = Assert.Single(await him.SwitchAsync(Both)).Uid;
        for (int sold = 1; sold <= 3; sold++)
        {
            await him.SellAsync(uid, 10);
            await him.Pipe.Until<ExchangeBidHouseItemAddedEvent>();
            // The bank's stack has not run out with the first lot: the card stays open on it.
            if (sold == 1) Assert.Equal(new(uid, 20), (await him.Pipe.Until<ObjectQuantityEvent>()).Object);
            var left = him.ItemsOf(await him.Pipe.Until<InventoryContentEvent>());
            Assert.Equal(30 - 10 * sold, left.Sum(i => i.Quantity));
            Assert.Equal(sold, him.OnSale.Count);
            uid = left.FirstOrDefault()?.Uid ?? 0;
        }
        Assert.Equal((0, 0, 0), him.Holds);
        Assert.Equal(0, him.InMemory);
    }

    [Fact]
    public async Task With_the_switches_off_the_bank_is_not_sold_from()
    {
        await using var him = await Seller.OpenAsync(8_810_300_103, 8_810_300_103);
        await him.HoldAsync(4, 50, 50);
        int uid = Assert.Single(await him.SwitchAsync()).Uid;
        await him.SellAsync(uid, 10);
        Assert.Empty(him.OnSale);
        Assert.Equal((4, 50, 50), him.Holds);
    }

    /// <summary>Refused for its effects, its size, its price or its tax, a lot moves nothing from anywhere.</summary>
    [Fact]
    public async Task A_refused_sale_leaves_everything_where_it_was()
    {
        await using var him = await Seller.OpenAsync(8_810_300_104, 8_810_300_104);
        await him.HoldAsync(0, 50, 50, Bound);
        int bound = Assert.Single(await him.SwitchAsync(Both)).Uid;
        await him.SellAsync(bound, 10);
        Assert.Empty(him.OnSale);
        Assert.Equal((0, 50, 50), him.Holds);

        await him.HoldAsync(1, 20, 20);
        int free = Assert.Single(await him.SwitchAsync(Both), i => i.Quantity == 41).Uid;
        await him.SellAsync(free, 7);
        await him.SellAsync(free, 100);
        await him.SellAsync(free, 10, 0);
        him.Session.State.Kamas = 0;
        await him.SellAsync(free, 10);
        Assert.Empty(him.OnSale);
        Assert.Equal((1, 70, 70), him.Holds);
        Assert.Equal(1, him.InMemory);
    }

    [Fact]
    public async Task A_lot_that_cannot_be_written_on_sale_is_in_the_bag()
    {
        await using var him = await Seller.OpenAsync(8_810_300_105, 8_810_300_105);
        await him.HoldAsync(4, 50, 60);
        int uid = Assert.Single(await him.SwitchAsync(Both)).Uid;
        using (him.Refusing("MarketplaceListings", $"INSERT ON MarketplaceListings WHEN NEW.SellerAccountId = {him.Session.AccountId}"))
            await him.SellAsync(uid, 100);

        Assert.Empty(him.OnSale);
        Assert.Equal((100, 0, 14), him.Holds);
        Assert.Equal(100, him.InMemory);
        Assert.Equal(10_000, him.Session.State.Kamas);
        Assert.Equal(114, Assert.Single(him.ItemsOf(await him.Pipe.Until<InventoryContentEvent>())).Quantity);

        // And it sells once it can be.
        await him.SellAsync(Assert.Single(await him.SwitchAsync(Both)).Uid, 100);
        Assert.Equal(100, Assert.Single(him.OnSale).Quantity);
        Assert.Equal((0, 0, 14), him.Holds);
    }

    [Fact]
    public async Task A_haven_bag_that_gives_nothing_sells_nothing_and_loses_nothing()
    {
        await using var him = await Seller.OpenAsync(8_810_300_106, 8_810_300_106);
        await him.HoldAsync(4, 50, 60);
        int uid = Assert.Single(await him.SwitchAsync(Both)).Uid;
        using (him.Refusing("StorageItems", $"UPDATE ON StorageItems WHEN NEW.Storage LIKE 'havenbag:{him.Session.AccountId}:%'"))
            try { await him.SellAsync(uid, 100); } catch (SqliteException) { }

        Assert.Empty(him.OnSale);
        Assert.Equal((54, 0, 60), him.Holds);
        Assert.Equal(54, him.InMemory);
        Assert.Equal(10_000, him.Session.State.Kamas);
    }

    [Fact]
    public async Task A_lot_taken_back_comes_to_the_bag_and_the_window_counts_it()
    {
        await using var him = await Seller.OpenAsync(8_810_300_107, 8_810_300_107);
        await him.HoldAsync(0, 30, 0);
        await him.SellAsync(Assert.Single(await him.SwitchAsync(Both)).Uid, 10);
        await him.Pipe.Until<InventoryContentEvent>();

        await him.Pipe.DispatchAsync(new ExchangeObjectMoveRequest(-1, Assert.Single(him.OnSale).Id), him.Entry);

        var told = Assert.Single(him.ItemsOf(await him.Pipe.Until<InventoryContentEvent>()));
        Assert.Equal([new(10, ObjectStorage.Inventory), new(20, ObjectStorage.Bank)], told.StorageQuantities);
        Assert.Equal((10, 20, 0), him.Holds);
    }
}
