using System;
using System.Linq;
using Jondo.Ascension;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public sealed class AscensionSeedTests
{
    [Fact]
    public void Optional_service_is_localized_without_changing_checkout()
    {
        var catalog = ShopCatalog.Load(Paths.ContentFile("shop/catalogue.json"));
        Assert.Same(catalog, catalog.WithSeed(false, "fr"));
        var locales = new[] { "fr", "en", "es", "de", "pt-BR" }.Select(l => catalog.WithSeed(true, l)).ToArray();
        Assert.Single(locales.Select(c => c.Fingerprint).Distinct());
        Assert.NotEqual(catalog.Fingerprint, locales[0].Fingerprint);
        Assert.Equal(5, locales.Select(c => c.Articles.First().Name).Distinct().Count());
        foreach (var c in locales)
        {
            var offer = Assert.Single(c.Articles.Where(a => a.Id == AscensionText.ArticleId));
            Assert.Contains("967", offer.CategoryIds);
            Assert.Equal(10000, offer.OgrinePrice);
            var delivery = Assert.Single(offer.Deliveries);
            Assert.True(delivery.AccountBound);
            Assert.Equal(AscensionText.Gid, delivery.Gid);
        }
    }

    [Fact]
    public void All_class_choices_are_valid_and_match_real_equipment()
    {
        SpellTable.Initialize();
        Assert.True(SpellTable.ClassBreeds.Count >= 19);
        foreach (int breed in SpellTable.ClassBreeds)
        {
            var spells = AscensionMod.Loadout(breed);
            Assert.NotEmpty(spells);
            Assert.Equal(spells.Count, spells.Select(x => x.Pair).Distinct().Count());
            Assert.All(spells, s => Assert.True(SpellTable.GradeFor(s.Spell, 200) > 0));
            var kit = AscensionMod.Rewards(breed, new Random(breed));
            Assert.True(kit.Count >= 11);
            Assert.Contains(kit, x => x.Gid == AscensionMod.Mount);
            Assert.Contains(kit, x => x.Gid == AscensionMod.Pet(AscensionMod.Element(breed)));
            Assert.Single(kit.Where(x => AscensionMod.Companions.Contains(x.Gid)));
        }
    }

    [Fact]
    public void Only_one_owned_seed_is_spent_and_old_gear_survives()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE Characters(Id, Breed, Level, Experience, RemainingPoints);
            INSERT INTO Characters VALUES(1,9,10,18000,45);
            CREATE TABLE CharacterItems(CharacterId,Uid UNIQUE,Gid,Position,Quantity,Effects);
            INSERT INTO CharacterItems VALUES(1,9,51051,63,2,''),(1,8,7,0,1,'original'),(2,7,51051,63,1,'');
            CREATE TABLE CharacterSpellChoices(CharacterId,PairId,SpellId);
            CREATE TABLE CharacterSpellBar(CharacterId,Slot,SpellId);
            CREATE TABLE CharacterSpellBarLevel(CharacterId PRIMARY KEY,Level);
            """;
        cmd.ExecuteNonQuery();
        long Read(string sql) { cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        var kit = Enumerable.Range(0,11).Select(i => new AscensionMod.Reward(100+i,1000+i,i,"bound")).ToArray();
        bool Use(long uid) => AscensionMod.Redeem(db,1,uid,9,995,999999,kit,[(12,13)]);
        Assert.False(Use(7));
        Assert.False(Use(8));
        Assert.Equal(10, Read("SELECT Level FROM Characters"));
        Assert.True(Use(9));
        Assert.False(Use(9));
        Assert.Equal(200, Read("SELECT Level FROM Characters"));
        Assert.Equal(63, Read("SELECT Position FROM CharacterItems WHERE Uid=8 AND Effects='original'"));
        Assert.Equal(1, Read("SELECT Quantity FROM CharacterItems WHERE Uid=9"));
        Assert.Equal(13, Read("SELECT SpellId FROM CharacterSpellBar WHERE Slot=0"));
    }
}
