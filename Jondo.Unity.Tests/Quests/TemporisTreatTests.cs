using System;
using System.Linq;
using Xunit;
using Season = Jondo.Unity.Server.Managers.OsatopiaSeason;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisTreatTests
{
    private static Season.Specimen Example(bool kroma) =>
        new(8,kroma ? 28860 : 28710,kroma ? [4511,4958] : [4511],
            "{7020}",[26833,26834,26835],[50,60,70,80,90,100,100]);

    [Theory]
    [InlineData(0,50)]
    [InlineData(1,60)]
    [InlineData(2,70)]
    [InlineData(3,80)]
    [InlineData(4,90)]
    [InlineData(5,100)]
    [InlineData(6,100)]
    public void ExactNumberOfWinningRolls(int tier,int chance)
    {
        var item = Example(tier==6);
        Assert.Equal(chance,Enumerable.Range(0,100).Count(r =>
            Season.RollCapture(item,tier,r)==item.Item));
    }

    [Theory]
    [InlineData(29338,28342,1,false)]
    [InlineData(29339,28343,2,false)]
    [InlineData(29340,28344,3,false)]
    [InlineData(29341,28345,4,false)]
    [InlineData(29109,27991,5,false)]
    [InlineData(29377,28482,5,false)]
    [InlineData(29337,28323,6,true)]
    public void OnlyTheMatchingItemCanGrantItsSpell(int item,int spell,int tier,bool kroma)
    {
        Season.Treat row = new(item,spell,tier,kroma);
        Assert.True(Season.ValidTreat(row));
        Assert.False(Season.ValidTreat(row with {Tier=tier-1}));
        Assert.False(Season.ValidTreat(row with {Kroma=!kroma}));
        Assert.False(Season.ValidTreat(row with {Spell=spell+1}));
    }

    [Fact]
    public void ConfiguredSeasonKeepsItsEntireCombatSlotTableAfterInitialization()
    {
        if (Environment.GetEnvironmentVariable("JONDO_OSATOPIA_CATALOGUE") is not {Length:>0} path)
        {
            Assert.Null(Season.TreatSpell(28342));
            return;
        }
        using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        if (!doc.RootElement.TryGetProperty("treats",out var foods))
        {
            Assert.Null(Season.TreatSpell(28342));
            return;
        }
        Assert.True(Season.Enabled);
        Assert.Equal(7,foods.GetArrayLength());
        foreach (var row in foods.EnumerateArray())
            Assert.Equal(row.GetProperty("item").GetInt32(),Season.TreatSpell(row.GetProperty("spell").GetInt32())?.Item);
    }

    [Fact]
    public void WornItemsSeeTheEighthSeasonOnlyOnItsOwnRealm()
    {
        Assert.Equal(5L,Season.ItemSeason("SC",true));
        Assert.Equal(7L,Season.ItemSeason("ST",true));
        Assert.Null(Season.ItemSeason("SC",false));
        Assert.Null(Season.ItemSeason("ST",false));
        Assert.Null(Season.ItemSeason("PX",true));
        Assert.Null(Season.ItemSeason("PC",true));
    }

    [Fact]
    public void KromaMustBeUsedOnALivingOrdinaryAltered()
    {
        var k = new Season.Treat(29337,28323,6,true);
        Assert.True(Season.ValidTarget(k,true,false));
        Assert.False(Season.ValidTarget(k,false,false));
        Assert.False(Season.ValidTarget(k,true,true));
        Assert.Equal(0,Season.RollCapture(Example(false),6,50));
        Assert.Equal(28860,Season.RollCapture(Example(true),6,99));
        Assert.Throws<ArgumentOutOfRangeException>(()=>Season.RollCapture(Example(true),7,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>Season.RollCapture(Example(true),2,100));
    }
}
