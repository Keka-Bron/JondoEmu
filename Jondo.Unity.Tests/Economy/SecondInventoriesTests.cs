using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Sessions;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

/// <summary>«Show items from the bank in the inventory» and «from Haven Bag», under the bag at a market and at a bench.</summary>
[Collection("live character registry")]
public sealed class SecondInventoriesTests
{
    private const int Hat = 2411, Ring = 8537, Fire = 16518, Wheat = 289, JewellerBench = 12, EquipmentHouse = 1262;

    private static async Task<int> StoreAsync(ClientPipe pipe, int gid, int quantity, ObjectStorage where)
    {
        pipe.Session.State.CharacterLevel = 200;   // the banker serves from a level on
        var item = Equipment.Create(pipe.Session, gid, quantity, [])!;
        long uid = where == ObjectStorage.Bank
            ? (await Bank.DepositAsync(AccountOnServer.Of(pipe.Session), pipe.Session.CharacterId, item.Uid, quantity))!.InBank.Uid
            : StorageStacks.Put(StorageStacks.HavenBag(pipe.Session.CharacterId), pipe.Session.CharacterId, item.Uid, quantity)!.InStorage.Uid;
        Equipment.Remove(pipe.Session, item.Uid, quantity);
        return checked((int)uid);
    }

    private static int Carried(ClientPipe pipe, int gid) => Equipment.All(pipe.Session).Where(i => i.Template == gid).Sum(i => i.Quantity);

    [Fact]
    public async Task A_lot_is_sold_from_the_bank_only_while_the_bank_is_shown()
    {
        const long id = 8_810_100_131;
        await using var pipe = await ClientPipe.OpenAsync(id, id, 191106052, "Second-Bag");
        using var actor = SessionContext.Push(pipe.Session);
        var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
        var owner = AccountOnServer.Of(pipe.Session);
        Marketplaces.Initialize();
        int hat = await StoreAsync(pipe, Hat, 1, ObjectStorage.Bank);
        pipe.Session.State.Kamas = 1_000;
        pipe.Session.State.Marketplace = new MarketplaceWindow { House = EquipmentHouse, Selling = true };
        try
        {
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([], InventorySourceContext.BidHouse), entry);
            Assert.DoesNotContain((await pipe.Until<InventoryContentEvent>()).Objects, o => o.Item.Gid == Hat);
            await pipe.DispatchAsync(new ExchangeObjectMovePricedRequest(400, hat, 1), entry);
            Assert.Empty(MarketplaceListings.OfAccount(EquipmentHouse, id));
            Assert.Single(Bank.ItemsOf(owner));

            await pipe.DispatchAsync(new InventorySourceSelectionRequest([ObjectStorage.Bank], InventorySourceContext.BidHouse), entry);
            var shown = Assert.Single((await pipe.Until<InventoryContentEvent>()).Objects, o => o.Item.Gid == Hat).Item;
            Assert.Equal((hat, 1), (shown.Uid, shown.Quantity));
            Assert.Equal(new ObjectStorageQuantity(1, ObjectStorage.Bank), Assert.Single(shown.StorageQuantities));

            await pipe.DispatchAsync(new ExchangeObjectMovePricedRequest(400, hat, 1), entry);
            Assert.Equal(Hat, Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, id)).Gid);
            Assert.Empty(Bank.ItemsOf(owner));
            Assert.Equal(0, Carried(pipe, Hat));
        }
        finally
        {
            Assert.True(Marketplaces.TryGet(EquipmentHouse, out var house));
            foreach (var lot in MarketplaceListings.OfAccount(EquipmentHouse, id).ToArray()) MarketplaceListings.Withdraw(house, id, lot.Id);
            foreach (var item in Bank.ItemsOf(owner)) await Bank.WithdrawAsync(owner, id, item.Uid, item.Quantity);
            foreach (var item in Equipment.All(pipe.Session).ToArray()) DatabaseManager.DestroyCharacterItem(id, item.Uid, item.Quantity);
        }
    }

    [Fact]
    public async Task A_rune_of_the_bank_goes_onto_the_item_on_the_table()
    {
        Forgemagic.Initialize();
        const int rune = 1519;
        const long id = 8_810_100_133;
        await using var pipe = await ClientPipe.OpenAsync(id, id, 54530069, "Second-Magus");
        using var actor = SessionContext.Push(pipe.Session);
        var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
        var owner = AccountOnServer.Of(pipe.Session);
        int stored = await StoreAsync(pipe, rune, 2, ObjectStorage.Bank);
        var ring = Equipment.Create(pipe.Session, Ring, 1, [])!;
        pipe.Session.State.Workshop = new WorkshopHandler.Bench { Magus = true, SkillId = 168, Item = ring.Uid };
        try
        {
            await pipe.DispatchAsync(new ExchangeSmithMagicRuneRequest(stored), entry);   // the bank is not shown
            Assert.Equal(2, Assert.Single(Bank.ItemsOf(owner)).Quantity);

            await pipe.DispatchAsync(new InventorySourceSelectionRequest([ObjectStorage.Bank], InventorySourceContext.Craft), entry);
            pipe.Session.State.Workshop = new WorkshopHandler.Bench { Magus = true, SkillId = 168, Item = ring.Uid };   // opened again: the client does not ask twice
            await pipe.DispatchAsync(new ExchangeSmithMagicRuneRequest(stored), entry);
            await pipe.Until<ExchangeCraftResultEvent>();
            Assert.Equal(1, Assert.Single(Bank.ItemsOf(owner)).Quantity);
            Assert.Equal(0, Carried(pipe, rune));
        }
        finally
        {
            foreach (var item in Bank.ItemsOf(owner)) await Bank.WithdrawAsync(owner, id, item.Uid, item.Quantity);
            foreach (var item in DatabaseManager.LoadInventory(id)) DatabaseManager.DestroyCharacterItem(id, item.Uid, item.Quantity);
        }
    }

    [Fact]
    public async Task A_bench_spends_what_the_bag_lacks_out_of_the_bank_and_the_haven_bag()
    {
        const long id = 8_810_100_132;
        await using var pipe = await ClientPipe.OpenAsync(id, id, 192937990, "Second-Bench");
        using var actor = SessionContext.Push(pipe.Session);
        var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
        var owner = AccountOnServer.Of(pipe.Session);
        var place = StorageStacks.HavenBag(id);
        if (RecipeManager.ForSkill(JewellerBench).Count == 0) RecipeManager.Initialize();
        await StoreAsync(pipe, Fire, 5, ObjectStorage.Bank);
        await StoreAsync(pipe, Wheat, 3, ObjectStorage.HavenBag);
        Equipment.Create(pipe.Session, Wheat, 1, []);
        pipe.Session.State.Workshop = new WorkshopHandler.Bench { SkillId = JewellerBench };
        try
        {
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([ObjectStorage.Bank, ObjectStorage.HavenBag], InventorySourceContext.Craft), entry);
            await pipe.DispatchAsync(new ExchangeSetCraftRecipeRequest(Ring), entry);
            await pipe.DispatchAsync(new ExchangeCraftCountRequest(2), entry);
            await pipe.DispatchAsync(new ExchangeReadyRequest(true), entry);

            Assert.Equal(CraftResult.Success, (await pipe.Until<ExchangeCraftResultEvent>()).Result);
            Assert.Equal(2, Carried(pipe, Ring));
            Assert.Equal((0, 0), (Carried(pipe, Wheat), Carried(pipe, Fire)));
            Assert.Equal(1, Assert.Single(Bank.ItemsOf(owner)).Quantity);   // five were there, four spent
            Assert.Empty(StorageStacks.ItemsOf(place));
        }
        finally
        {
            foreach (var item in Bank.ItemsOf(owner)) await Bank.WithdrawAsync(owner, id, item.Uid, item.Quantity);
            foreach (var item in StorageStacks.ItemsOf(place)) StorageStacks.Take(place, id, item.Uid, item.Quantity);
            foreach (var item in DatabaseManager.LoadInventory(id)) DatabaseManager.DestroyCharacterItem(id, item.Uid, item.Quantity);
        }
    }

    /// <summary>
    /// A window closed and opened again: the client has its buttons as they were left and does not ask
    /// a second time. And each has its own: the marketplace's, off, leave the bench's on.
    /// </summary>
    [Fact]
    public async Task Each_window_s_choice_outlives_it()
    {
        const long id = 8_810_100_134;
        await using var pipe = await ClientPipe.OpenAsync(id, id, 192937990, "Second-Window");
        using var actor = SessionContext.Push(pipe.Session);
        var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
        var owner = AccountOnServer.Of(pipe.Session);
        Marketplaces.Initialize();
        await StoreAsync(pipe, Wheat, 5, ObjectStorage.Bank);
        Equipment.Create(pipe.Session, Wheat, 2, []);
        async Task<int> ToldAsync() => (await pipe.Until<InventoryContentEvent>()).Objects.Where(o => o.Item.Gid == Wheat).Sum(o => o.Item.Quantity);
        try
        {
            // Asked before the server knows of a window: kept, and the bag alone is told.
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([ObjectStorage.Bank], InventorySourceContext.BidHouse), entry);
            Assert.Equal(2, await ToldAsync());

            await MarketplaceHandler.OpenAsync(pipe.Session, 522691, Marketplaces.Skill);
            Assert.Equal(7, await ToldAsync());
            await pipe.DispatchAsync(new DialogLeaveRequest(), entry);
            Assert.Equal(2, await ToldAsync());

            pipe.Session.State.Workshop = new WorkshopHandler.Bench { SkillId = JewellerBench };
            await WorkshopHandler.InventoryAsync(pipe.Session);
            Assert.Equal(2, await ToldAsync());
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([ObjectStorage.Bank], InventorySourceContext.Craft), entry);
            Assert.Equal(7, await ToldAsync());
            pipe.Session.State.Workshop = new WorkshopHandler.Bench { SkillId = 168, Magus = true };
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([], InventorySourceContext.Craft), entry);
            Assert.Equal(2, await ToldAsync());

            // The marketplace's off: the bench's stay as they were.
            pipe.Session.State.Workshop = null;
            pipe.Session.State.Marketplace = new MarketplaceWindow { House = EquipmentHouse };
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([], InventorySourceContext.BidHouse), entry);
            Assert.Equal(2, await ToldAsync());
            pipe.Session.State.Marketplace = null;
            pipe.Session.State.Workshop = new WorkshopHandler.Bench { SkillId = JewellerBench };
            await WorkshopHandler.InventoryAsync(pipe.Session);
            Assert.Equal(7, await ToldAsync());

            // Not where the client has no such buttons.
            pipe.Session.State.Workshop = new WorkshopHandler.Bench { Breaker = true };
            await WorkshopHandler.InventoryAsync(pipe.Session);
            Assert.Equal(2, await ToldAsync());

            pipe.Session.State.Workshop = new WorkshopHandler.Bench { SkillId = JewellerBench };
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([], InventorySourceContext.Craft), entry);
            Assert.Equal(2, await ToldAsync());
        }
        finally
        {
            foreach (var item in Bank.ItemsOf(owner)) await Bank.WithdrawAsync(owner, id, item.Uid, item.Quantity);
            foreach (var item in DatabaseManager.LoadInventory(id)) DatabaseManager.DestroyCharacterItem(id, item.Uid, item.Quantity);
        }
    }
}
