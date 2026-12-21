using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Economy;

[CollectionDefinition("Action 11 shops", DisableParallelization = true)]
public sealed class Action11ShopCollection { }

[Collection("Action 11 shops")]
public sealed class Action11ShopTests
{
    private const int Tokageko = 6831, Badge = 27504, Hat = 27423;
    private const long TokagekoMap = 191105026;

    [Fact]
    public async Task Jykel_sells_clone_boxes_for_divine_truks_only_after_the_introduction_quest()
    {
        Load();
        QuestEngine.Load();
        const long map = 88604676, character = 8_900_116_670;
        const int npc = 6670, quest = 2442, box = 26265;
        Clear(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, map);
            using var context = SessionContext.Push(pipe.Session);
            QuestEngine.LoadFrom(character);
            bool Meets(string rule) => PlayerCriteria.Met(rule, map);
            Assert.Empty(NpcShops.CatalogueFor(npc, Meets));
            Assert.False(NpcShops.CanBuy(npc, box, Meets));
            Assert.Contains(Npcs.OnMap(map), spawn => spawn.NpcId == npc);
            QuestEngine.Log!.Restore(quest, QuestEngine.Book!.Of(quest)!.Steps[^1].Id, null, true);
            var catalogue = await Open(pipe, npc, map);
            Assert.Equal(16, catalogue.Objects.Count);
            Assert.Equal(6, ShopPrice(catalogue, box));
            Assert.Equal(3, ShopPrice(catalogue, 26280));
            Assert.Equal(SoulCapture.DivineTruk, catalogue.TokenId);
            Give(character, SoulCapture.DivineTruk, 6);
            QuestEngine.Log.Restore(quest, QuestEngine.Book.Of(quest)!.Steps[0].Id, null, false);
            await Buy(pipe, box);
            Assert.Equal(6, Equipment.HowMany(pipe.Session, SoulCapture.DivineTruk));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, box));
            QuestEngine.Log.Restore(quest, QuestEngine.Book.Of(quest)!.Steps[^1].Id, null, true);
            await Open(pipe, npc, map);
            await Buy(pipe, box);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, SoulCapture.DivineTruk));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, box));
            Assert.False(ItemBinding.BlocksTransfer(Equipment.All(pipe.Session).Single(item => item.Template == box).Effects,
                DateTimeOffset.UtcNow));
        }
        finally
        {
            Clear(character);
        }
    }

    [Fact]
    public async Task Tokageko_grants_one_item_debits_badges_and_persists_the_exchange_date()
    {
        Load();
        const long character = 8_900_113_831;
        Clear(character);
        await using var pipe = await ClientPipe.OpenAsync(character, character, TokagekoMap);
        using var session = SessionContext.Push(pipe.Session);
        pipe.Session.State.Kamas = 50_000;
        var shop = Assert.IsType<TokenShops.Shop>(TokenShops.Of(Tokageko));
        Assert.Equal(Badge, shop.TokenGid);
        var catalogue = NpcShops.CatalogueOf(Tokageko);
        Assert.Equal(18, catalogue.Count);
        Assert.Equal(new[] { (10L, 13), (15L, 2), (20L, 1), (30L, 1), (60L, 1) },
            catalogue.GroupBy(gid => TokenShops.PriceOf(shop, gid)).OrderBy(g => g.Key)
                .Select(g => (g.Key, g.Count())));

        var catalogueMessage = await Open(pipe, Tokageko, TokagekoMap);
        Assert.Equal(Badge, catalogueMessage.TokenId);
        Assert.Equal(TokenShops.PriceOf(shop, Hat), ShopPrice(catalogueMessage, Hat));
        await Buy(pipe, Hat);
        Assert.Empty(DatabaseManager.LoadInventory(character));
        Assert.Equal(50_000, pipe.Session.State.Kamas);

        int cost = (int)TokenShops.PriceOf(shop, Hat);
        long stack = Give(character, Badge, cost - 1);
        await Buy(pipe, Hat);
        Assert.Equal(cost - 1, Assert.Single(DatabaseManager.LoadInventory(character)).Quantity);
        using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
        {
            db.Open();
            using var update = db.CreateCommand();
            update.CommandText = "UPDATE CharacterItems SET Quantity = $n WHERE CharacterId = $id AND Uid = $uid;";
            update.Parameters.AddWithValue("$id", character);
            update.Parameters.AddWithValue("$uid", stack);
            update.Parameters.AddWithValue("$n", cost);
            Assert.Equal(1, update.ExecuteNonQuery());
        }
        Equipment.Remove(pipe.Session, stack, cost - 1);
        Equipment.Add(pipe.Session, stack, Badge, cost, Equipment.Bag, "[]");

        var before = DateTimeOffset.UtcNow;
        await Buy(pipe, Hat);
        var bought = Assert.Single(DatabaseManager.LoadInventory(character));
        var notice = await pipe.NextEvent<Game.TextInformationEvent>();
        Assert.Equal(364, notice.MessageId);
        Assert.Equal(new[] { Hat.ToString(), bought.Uid.ToString(), "1", cost.ToString(), Badge.ToString(), "0" }, notice.Parameters);
        Assert.Equal(new Game.ObjectUidWithQuantity(checked((int)stack), 0), (await pipe.NextEvent<Game.ObjectQuantityEvent>()).Object);
        await AssertPurchaseFinished(pipe, bought.Uid, 50_000);
        Assert.Equal(Hat, bought.ItemId);
        Assert.Equal(1, bought.Quantity);
        Assert.Equal(50_000, pipe.Session.State.Kamas);
        Assert.Equal(0, Equipment.HowMany(pipe.Session, Badge));
        var effects = Equipment.ParseEffects(bought.RawEffects);
        var expiry = Assert.Single(effects, e => e.Effect is 981 or 982 or 983);
        Assert.Equal(983, expiry.Effect);
        Assert.InRange(expiry.Value, before.AddDays(180).ToUnixTimeSeconds(),
            DateTimeOffset.UtcNow.AddDays(180).ToUnixTimeSeconds());
        Assert.Equal(EffectFields.AsDate, EffectFields.Shape(expiry.Effect, expiry.Value, 0, 0).Field);
        Assert.True(ItemBinding.BlocksTransfer(effects, before));
        Assert.False(ItemBinding.BlocksTransfer(effects, DateTimeOffset.FromUnixTimeSeconds(expiry.Value)));
        Assert.Null(TradeHandler.Give(pipe.Session, bought.Uid, 1));
    }

    [Fact]
    public async Task Niki_shows_and_charges_kamas_and_rejects_a_purchase_until_the_quest_is_complete()
    {
        Load();
        const int seller = 5994, sauce = 23823, quest = 2205;
        const long map = 211295232, character = 8_900_115_994;
        Clear(character);
        QuestEngine.Load();
        await using var pipe = await ClientPipe.OpenAsync(character, character, map);
        using var session = SessionContext.Push(pipe.Session);
        QuestEngine.LoadFrom(character);
        pipe.Session.State.Kamas = 1999;
        Assert.Null(TokenShops.Of(seller));
        var catalogue = await Open(pipe, seller, map);
        Assert.Equal(0, catalogue.TokenId);
        Assert.DoesNotContain(catalogue.Objects, item => item.ObjectGid == sauce);
        await Buy(pipe, sauce);
        Assert.Empty(DatabaseManager.LoadInventory(character));

        QuestEngine.Log!.Restore(quest, QuestEngine.Book!.Of(quest)!.Steps[^1].Id, null, true);
        Assert.Equal(2000, ShopPrice(await Open(pipe, seller, map), sauce));
        await Buy(pipe, sauce);
        Assert.Empty(DatabaseManager.LoadInventory(character));
        pipe.Session.State.Kamas = 2500;
        await Buy(pipe, sauce, 0);
        Assert.Empty(DatabaseManager.LoadInventory(character));
        await Buy(pipe, sauce);
        var bought = Assert.Single(DatabaseManager.LoadInventory(character));
        Assert.Equal(sauce, bought.ItemId);
        var notice = await pipe.NextEvent<Game.TextInformationEvent>();
        Assert.Equal(252, notice.MessageId);
        Assert.Equal(new[] { sauce.ToString(), bought.Uid.ToString(), "1", "2000" }, notice.Parameters);
        Assert.Equal(500, (await pipe.NextEvent<Game.KamasUpdateEvent>()).Quantity);
        await AssertPurchaseFinished(pipe, bought.Uid, 500);
        Assert.Equal(500, pipe.Session.State.Kamas);
    }

    [Fact]
    public void Veteran_thresholds_and_native_permanent_links_are_preserved()
    {
        Load();
        const int harvey = 2759, groom = 15777, waterClock = 34376, ess = 2002;
        Assert.NotNull(TokenShops.Of(harvey));
        Assert.Equal(14635, TokenShops.Of(harvey)!.TokenGid);
        Assert.DoesNotContain(6660, NpcShops.CatalogueOf(harvey));
        Assert.DoesNotContain(groom, NpcShops.CatalogueFor(harvey, _ => true, () => 1349.99));
        Assert.False(NpcShops.CanBuy(harvey, groom, _ => true));
        Assert.Contains(groom, NpcShops.CatalogueFor(harvey, _ => true, () => 1350));
        Assert.False(NpcShops.CanBuy(ess, waterClock, _ => true, quantity: 2));

        var purchased = NpcShops.PurchasedEffects(harvey, groom, DateTimeOffset.UtcNow);
        var account = Equipment.ParseEffects(purchased);
        var marker = Assert.Single(account, e => e.Effect is 981 or 982 or 983);
        Assert.True(marker.Effect == 983, $"Factory effects: {NpcShops.EffectsOf(groom)}. Purchased effects: {purchased}.");
        Assert.Equal(982, ItemEffectMessages.FromCatalogue.Effect(marker)!.Action);
        Assert.True(ItemBinding.BlocksTransfer(account, DateTimeOffset.UtcNow));
        Assert.False(ItemBinding.CharacterOnly(account));
        var character = Equipment.ParseEffects(NpcShops.PurchasedEffects(ess, 34374, DateTimeOffset.UtcNow));
        Assert.True(ItemBinding.CharacterOnly(character));
        Assert.True(ItemBinding.BlocksTransfer(character, DateTimeOffset.UtcNow));
        Assert.Equal(Enumerable.Range(26265, 15),
            NpcShops.CatalogueOf(6670).Where(id => id is >= 26265 and <= 26279).OrderBy(id => id));
    }

    [Fact]
    public void A_certificate_requires_neither_the_item_nor_the_title()
    {
        Load();
        Titles.Initialize();
        const int rhia = 2346, certificate = 32388, title = 511;
        const long map = 128452097, character = 8_900_112_346;
        Clear(character);
        var session = GameSession.SinSocket();
        session.State.CharacterId = character;
        session.State.MapId = map;
        using var context = SessionContext.Push(session);
        bool Meets(string rule) => PlayerCriteria.Met(rule, map);

        Assert.Contains(certificate, NpcShops.CatalogueFor(rhia, Meets));
        Assert.False(NpcShops.CanBuy(rhia, certificate, Meets, quantity: 2));
        long uid = Give(character, certificate, 1);
        Assert.False(NpcShops.CanBuy(rhia, certificate, Meets));
        Assert.True(DatabaseManager.DestroyCharacterItem(character, uid, 1));
        Equipment.Remove(session, uid, 1);
        Titles.Grant(character, new[] { title });
        Assert.DoesNotContain(certificate, NpcShops.CatalogueFor(rhia, Meets));
        Assert.False(NpcShops.CanBuy(rhia, certificate, Meets));
    }

    /// <summary>
    /// What an earlier run left to this test's character: the items it bought or was given, the
    /// title and the quest. A base that is kept -- not CI's fresh one -- had them still, and every
    /// run after the first failed.
    /// </summary>
    private static void Clear(long character)
    {
        DatabaseManager.EnsureProgressionTables();
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        foreach (string table in new[] { "CharacterItems", "CharacterTitles", "CharacterQuests" })
        {
            // A fresh base has no titles table until Titles makes it.
            using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $t;";
            exists.Parameters.AddWithValue("$t", table);
            if (Convert.ToInt64(exists.ExecuteScalar()) == 0) continue;
            using var command = connection.CreateCommand();
            command.CommandText = $"DELETE FROM {table} WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", character);
            command.ExecuteNonQuery();
        }
    }

    private static void Load()
    {
        Npcs.Initialize();
        NpcShops.Initialize();
        TokenShops.Initialize();
        EffectFields.Initialize();
        DatabaseManager.EnsureProgressionTables();
    }

    private static async Task<Game.ExchangeNpcShopStartedEvent> Open(ClientPipe pipe, int npc, long map)
    {
        var seller = Assert.Single(Npcs.OnMap(map), n => n.NpcId == npc);
        await NpcHandler.InteractAsync(pipe.Session, new(Npcs.TradeCosmetics, map, checked((int)seller.ContextualId)));
        var catalogue = await pipe.NextEvent<Game.ExchangeNpcShopStartedEvent>();
        Assert.Equal(seller.ContextualId, catalogue.SellerId);
        return catalogue;
    }

    private static long ShopPrice(Game.ExchangeNpcShopStartedEvent catalogue, int gid)
    {
        var item = Assert.Single(catalogue.Objects, row => row.ObjectGid == gid);
        var offer = Assert.IsType<Game.ItemMinimalInformationComplementCaseItemToSellInNpcShop>(item.ComplementCase).Value;
        Assert.Equal(-1, offer.Quantity);
        return offer.Price;
    }

    private static Task Buy(ClientPipe pipe, int gid, int quantity = 1)
        => pipe.DispatchAsync(new Game.ExchangeBuyRequest(gid, quantity), new GameEntryService(pipe.Session, new GameEntryBackend()));

    private static async Task AssertPurchaseFinished(ClientPipe pipe, long uid, long kamas)
    {
        Assert.Equal(uid, (await pipe.NextEvent<Game.ObjectAddedEvent>()).Object.Item.Uid);
        var weight = await pipe.NextEvent<Game.InventoryWeightEvent>();
        await pipe.NextEvent<Game.ExchangeBoughtEvent>();
        Assert.Equal(kamas, (await pipe.NextEvent<Game.KamasUpdateEvent>()).Quantity);
        Assert.Equal(weight, await pipe.NextEvent<Game.InventoryWeightEvent>());
    }

    private static long Give(long character, int gid, int quantity)
    {
        long uid = DatabaseManager.InsertNewCharacterItem(character, gid, quantity, Equipment.Bag, "[]");
        Assert.True(uid > 0);
        Equipment.Add(SessionContext.Current, uid, gid, quantity, Equipment.Bag, "[]");
        return uid;
    }
}
