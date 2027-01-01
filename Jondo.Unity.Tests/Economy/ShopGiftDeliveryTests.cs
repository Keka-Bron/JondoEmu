using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

[Collection("forgemagic")]
public sealed class ShopGiftDeliveryTests
{
    private const long Account = 8_900_002_301;
    private const int Rune = 1523;
    private static long Create(long account, string name) => DatabaseManager.CreateCharacter(account, 1, name,
        8, 0, 1, [-1, -1, -1, -1, -1], 191105026, 1, 0, 0, Array.Empty<(int, int)>());
    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        return connection;
    }
    private static int Count(long character)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(Quantity),0) FROM CharacterItems WHERE CharacterId=$character AND Gid=$gid;";
        command.Parameters.AddWithValue("$character", character);
        command.Parameters.AddWithValue("$gid", Rune);
        return Convert.ToInt32(command.ExecuteScalar());
    }
    private static void Cleanup(long account, params long[] characters)
    {
        foreach (var gift in Gifts.Of(account)) Gifts.Take(account, gift.Id);
        using var connection = Open();
        using var clean = connection.CreateCommand();
        clean.CommandText = "DELETE FROM AccountGiftClaims WHERE AccountId=$account;";
        clean.Parameters.AddWithValue("$account", account);
        clean.ExecuteNonQuery();
        foreach (long character in characters) if (character > 0) DatabaseManager.DeleteCharacter(character, account);
    }

    [Fact]
    public void Receipt_failure_rolls_back_inserted_items_and_keeps_the_gift_pending()
    {
        long character = Create(Account, "Shop-Atomic");
        Assert.True(character > 0);
        int gift = Gifts.Grant(Account, Rune, 3, "Purchased", "");
        Assert.True(gift > 0);
        try
        {
            using (var connection = Open())
            using (var trigger = connection.CreateCommand())
            {
                trigger.CommandText = $"""
                    CREATE TRIGGER reject_shop_test_claim BEFORE INSERT ON AccountGiftClaims
                    WHEN NEW.AccountId={Account}
                    BEGIN SELECT RAISE(ABORT,'forced claim receipt failure'); END;
                    """;
                trigger.ExecuteNonQuery();
            }
            Assert.Null(Gifts.Claim(Account, gift, character));
            Assert.Equal(gift, Assert.Single(Gifts.Of(Account)).Id);
            Assert.Equal(0, Count(character));
            using (var connection = Open())
            using (var drop = connection.CreateCommand())
            {
                drop.CommandText = "DROP TRIGGER reject_shop_test_claim;";
                drop.ExecuteNonQuery();
            }
            var completed = Assert.IsType<Gifts.Delivery>(Gifts.Claim(Account, gift, character));
            Assert.False(completed.Replayed);
            Assert.Equal(3, Count(character));
            Assert.Empty(Gifts.Of(Account));
            Assert.True(Assert.IsType<Gifts.Delivery>(Gifts.Claim(Account, gift, character)).Replayed);
            Assert.Equal(3, Count(character));
        }
        finally
        {
            using (var connection = Open())
            using (var drop = connection.CreateCommand())
            {
                drop.CommandText = "DROP TRIGGER IF EXISTS reject_shop_test_claim;";
                drop.ExecuteNonQuery();
            }
            Cleanup(Account, character);
        }
    }

    [Fact]
    public async Task Simultaneous_claims_deliver_once_and_reuse_the_same_item_identifiers()
    {
        long character = Create(Account, "Shop-Replay");
        int gift = Gifts.Grant(Account, Rune, 4, "Purchased", "");
        try
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 6)
                .Select(_ => Task.Run(() => Gifts.Claim(Account, gift, character))));
            Assert.All(results, result => Assert.NotNull(result));
            Assert.Single(results, r => !r!.Replayed);
            Assert.Single(results.Select(r => Assert.Single(r!.Items).Uid).Distinct());
            Assert.Equal(4, Count(character));
            Assert.Empty(Gifts.Of(Account));
        }
        finally { Cleanup(Account, character); }
    }

    [Fact]
    public async Task A_broken_socket_after_commit_cannot_lose_or_duplicate_a_purchased_gift()
    {
        long character = Create(Account, "Shop-Disconnected");
        int gift = Gifts.Grant(Account, Rune, 3, "Purchased", "");
        var session = new GameSession(new GameCodec(), _ => throw new IOException("test disconnected client"));
        session.BindAccount(Account, 1);
        session.State.CharacterId = character;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        try
        {
            await Assert.ThrowsAsync<IOException>(() => GiftHandler.ClaimAsync(session, gift, character));
            Assert.Empty(Gifts.Of(Account));
            Assert.Equal(3, Count(character));
            using (SessionContext.Push(session))
                Assert.Equal(3, Equipment.All(session).Where(i => i.Template == Rune).Sum(i => i.Quantity));
            var retry = Assert.IsType<Gifts.Delivery>(Gifts.Claim(Account, gift, character));
            Assert.True(retry.Replayed);
            Assert.Equal(3, Count(character));
        }
        finally
        {
            SessionRegistry.Unregister(session);
            Cleanup(Account, character);
        }
    }

    [Fact]
    public async Task A_gift_for_an_online_hero_updates_that_owner_and_waits_safely_when_busy()
    {
        long master = Create(Account, "Shop-Master"), hero = Create(Account, "Shop-Hero");
        int gift = Gifts.Grant(Account, Rune, 2, "Purchased", "");
        await using var pipe = await ClientPipe.OpenAsync(Account, master, 191105026);
        var companion = GameSession.SinSocket();
        companion.BindAccount(Account, 1);
        companion.State.CharacterId = hero;
        companion.EnterWorld();
        Assert.True(SessionRegistry.Register(companion));
        try
        {
            await companion.UnoCadaVez.WaitAsync();
            try
            {
                await GiftHandler.ClaimAsync(pipe.Session, gift, hero);
                Assert.Contains((await pipe.NextEvent<GameActionItemListEvent>()).Actions,
                    action => action.ItemUids.Contains(gift));
                // Only the purchased one: an account of that number may be owed a veteran's reward as well.
                Assert.Equal(gift, Assert.Single(Gifts.Of(Account), g => g.Gid == Rune).Id);
                Assert.Equal(0, Count(hero));
            }
            finally { companion.UnoCadaVez.Release(); }
            await GiftHandler.ClaimAsync(pipe.Session, gift, hero);
            Assert.Equal(gift, (await pipe.NextEvent<GameActionItemConsumedEvent>()).ActionId);
            using (SessionContext.Push(companion))
                Assert.Equal(2, Equipment.All(companion).Where(i => i.Template == Rune).Sum(i => i.Quantity));
            using (SessionContext.Push(pipe.Session))
                Assert.DoesNotContain(Equipment.All(pipe.Session), i => i.Template == Rune);
            Assert.Equal(2, Count(hero));
            Assert.Equal(0, Count(master));
        }
        finally
        {
            SessionRegistry.Unregister(companion);
            Cleanup(Account, master, hero);
        }
    }


    [Theory]
    [InlineData(62)]
    [InlineData(180)]
    [InlineData(182)]
    [InlineData(365)]
    public void Official_binding_replaces_only_binding_markers_and_uses_the_purchase_date(int days)
    {
        var bought = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        string effects = Forgemagic.Serialize(new[]
        {
            new Equipment.ItemEffect(123, 80, 0, 0),
            new Equipment.ItemEffect(ItemBinding.Character, 0, 0, 0),
            new Equipment.ItemEffect(ItemBinding.Account, 0, 0, 0),
            new Equipment.ItemEffect(ItemBinding.ExchangeableOn, 180, 0, 0)
        });
        var result = Equipment.ParseEffects(Gifts.ApplyBinding(effects, bought, days, false));
        Assert.Contains(result, e => e.Effect == 123 && e.Value == 80);
        Assert.Contains(result, e => e.Effect == ItemBinding.Character);
        Assert.DoesNotContain(result, e => e.Effect == ItemBinding.Account);
        Assert.Equal(bought.AddDays(days).ToUnixTimeSeconds(),
            Assert.Single(result, e => e.Effect == ItemBinding.ExchangeableOn).Value);
        var permanent = Equipment.ParseEffects(Gifts.ApplyBinding(effects, bought, null, true));
        Assert.Single(permanent, e => e.Effect == ItemBinding.Account);
        Assert.DoesNotContain(permanent, e => e.Effect == ItemBinding.ExchangeableOn);
        string dated = Gifts.ApplyBinding(effects, bought, 62, false);
        Assert.Equal(dated, Gifts.ApplyBinding(dated, bought.AddDays(100), null, false));
    }

    [Fact]
    public void A_late_claim_and_its_retry_keep_the_original_orders_binding_date()
    {
        long character = Create(Account, "Shop-Binding");
        int gift = Gifts.Grant(Account, Rune, 1, "Purchased", "");
        var bought = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        try
        {
            using (var connection = Open())
            using (var update = connection.CreateCommand())
            {
                update.CommandText = "UPDATE AccountGifts SET Created=$time,BindingDays=62 WHERE Id=$gift AND AccountId=$account;";
                update.Parameters.AddWithValue("$time", bought.ToUnixTimeSeconds());
                update.Parameters.AddWithValue("$gift", gift);
                update.Parameters.AddWithValue("$account", Account);
                update.ExecuteNonQuery();
            }
            var delivered = Assert.IsType<Gifts.Delivery>(Gifts.Claim(Account, gift, character));
            var item = Assert.Single(delivered.Items);
            Assert.Equal(bought.AddDays(62).ToUnixTimeSeconds(),
                Assert.Single(Equipment.ParseEffects(item.Effects), e => e.Effect == ItemBinding.ExchangeableOn).Value);
            var replay = Assert.IsType<Gifts.Delivery>(Gifts.Claim(Account, gift, character));
            Assert.True(replay.Replayed);
            Assert.Equal(item, Assert.Single(replay.Items));
        }
        finally { Cleanup(Account, character); }
    }

    [Fact]
    public void Foreign_characters_and_missing_item_templates_do_not_consume_gifts()
    {
        long own = Create(Account, "Shop-Owner"), foreign = Create(Account + 1, "Shop-Other");
        int gift = Gifts.Grant(Account, Rune, 2, "Purchased", "");
        int missing = Gifts.Grant(Account, int.MaxValue, 1, "Unavailable", "");
        try
        {
            Assert.Null(Gifts.Claim(Account, gift, foreign));
            Assert.Null(Gifts.Claim(Account + 1, gift, foreign));
            Assert.Null(Gifts.Claim(Account, missing, own));
            Assert.Equal(2, Gifts.Of(Account).Count);
            Assert.Equal(0, Count(own));
            Assert.Equal(0, Count(foreign));
        }
        finally
        {
            Cleanup(Account, own);
            Cleanup(Account + 1, foreign);
        }
    }
}
