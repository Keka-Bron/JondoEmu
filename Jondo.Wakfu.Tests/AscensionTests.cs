using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Pets;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Shop;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Tests;

public sealed class AscensionTests
{
    [Fact]
    public void Seed_is_optional_and_only_listed_in_services_and_search()
    {
        var seed = PreviewCatalog.Seed;
        Assert.Equal(10000, seed.Ogrines);
        Assert.DoesNotContain(PreviewCatalog.Offers, o => o.Id == seed.Id);
        var services = JsonSerializer.SerializeToElement(new { category_id = "3" });
        var others = JsonSerializer.SerializeToElement(new { category_id = "8" });
        var search = JsonSerializer.SerializeToElement(new { text = "ascension" });
        Assert.DoesNotContain(seed.Id, PreviewCatalog.Read("catalog-pages:get", services)!);
        Assert.Contains(seed.Id, PreviewCatalog.Read("catalog-pages:get", services, ascension:true)!);
        Assert.DoesNotContain(seed.Id, PreviewCatalog.Read("catalog-pages:get", others, ascension:true)!);
        Assert.DoesNotContain(seed.Id, PreviewCatalog.Read("articles:search", search)!);
        Assert.Contains(seed.Id, PreviewCatalog.Read("articles:search", search, ascension:true)!);
    }

    [Fact]
    public void Redemption_rolls_back_with_inventory_failure_and_never_credits_another_account()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE ShopSeeds (Account INTEGER, Ticket TEXT, UsedBy INTEGER);
            INSERT INTO ShopSeeds VALUES(1,'first',NULL),(1,'second',NULL);
            CREATE TABLE ShopSeedClaims(Account INTEGER, Ticket TEXT);
            INSERT INTO ShopSeedClaims SELECT Account,Ticket FROM ShopSeeds;
            CREATE TABLE WakfuCharacters (Id INTEGER, AccountId INTEGER, Experience INTEGER);
            INSERT INTO WakfuCharacters VALUES(11,1,100),(12,1,100),(21,2,100);
            """;
        cmd.ExecuteNonQuery();
        bool Try(long id, long xp, bool commit = true)
        {
            using var tx = db.BeginTransaction();
            bool consumed = ShopWallet.ConsumeSeed(db, tx, 1, id, xp);
            if (consumed && commit)
                tx.Commit();
            return consumed;
        }
        Assert.False(Try(21,100));
        Assert.False(Try(11,120));
        Assert.True(Try(11,100,false));
        Assert.Equal(2, ShopWallet.ClaimedSeeds(db, 1));
        Assert.Equal(0, ShopWallet.ClaimedSeeds(db, 2));
        Assert.True(Try(11,100));
        Assert.Equal(1, ShopWallet.ClaimedSeeds(db, 1));
        Assert.False(Try(11,Experience.Of(WakfuRules.MostLevel)));
        Assert.True(Try(12,100));
        Assert.Equal(0, ShopWallet.ClaimedSeeds(db, 1));
        Assert.False(Try(12,100));
        cmd.CommandText = "SELECT Experience FROM WakfuCharacters WHERE Id=11";
        Assert.Equal(Experience.Of(WakfuRules.MostLevel), (long)cmd.ExecuteScalar()!);
        cmd.CommandText = "SELECT COUNT(DISTINCT UsedBy) FROM ShopSeeds";
        Assert.Equal(2L, (long)cmd.ExecuteScalar()!);
    }

    [Fact]
    public void Cosmetics_only_change_the_display_of_equipped_animals()
    {
        if (MapTests.Client is not { } client) return;
        using var store = new CharacterStore();
        var bags = new Belongings(7, store.Storage.Items, new ItemBook(client));
        long Add(int kind)
        {
            bags.Add(kind, 1, out _);
            return bags.In(bags.Bags.Single().Uid).Single(i => i.Kind == kind).Uid;
        }
        var character = new WakfuCharacter(7, 1, "Alizane", 1, [], default);
        var builds = new CharacterBuilds(character, store.Storage.Builds, bags);
        builds.Save(builds.Current with
        {
            Worn = new Dictionary<int, long> { [(int)WornAt.Mount] = Add(18682), [(int)WornAt.Pet] = Add(12128) }
        });
        var dressed = PetHandler.Visible(builds, [new(22,12128,28635), new(24,18682,32937)]);
        Assert.Equal(28635, dressed.Pet?.Worn);
        Assert.Equal(32937, dressed.Mount?.Worn);
        Assert.Equal(0, PetHandler.Visible(builds).Pet?.Worn);
        Assert.Equal(0, PetHandler.Visible(builds).Mount?.Worn);
    }

    [Fact]
    public void Account_binding_survives_equip_and_cannot_merge_with_a_tradable_copy()
    {
        var ordinary = new OwnedItem(1,1,31837);
        var bound = ordinary with { AccountBound = true, Locked = true };
        var equipped = bound with { Bag = OwnedItem.Worn, Locked = false };
        Assert.True(equipped.Locked);
        Assert.Equal(2, equipped.LockCode);
        Assert.False(ordinary.Is(bound));
    }
}
