using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("lobbies")]
public sealed class MercenaryTests : IDisposable
{
    public MercenaryTests() => Matchmaking.Clear();
    public void Dispose() => Matchmaking.Clear();

    [Theory]
    [InlineData(0,0)]
    [InlineData(1,34284)]
    [InlineData(20,34284)]
    [InlineData(21,34285)]
    [InlineData(180,34292)]
    [InlineData(181,34293)]
    [InlineData(199,34293)]
    [InlineData(200,34294)]
    [InlineData(201,0)]
    public void ChestFollowsDungeonLevel(int level, int chest)
        => Assert.Equal(chest, MercenaryRewards.Chest(level));

    [Fact]
    public void OnlyTheRandomMemberGetsOneRun()
    {
        var now = DateTime.UtcNow;
        Assert.True(Matchmaking.Join(new() { LeaderId=1, Members=[1], Dungeons=[11,12], RandomSearch=true, Since=now }));
        Assert.True(Matchmaking.Join(new() { LeaderId=2, Members=[2,3,4], Dungeons=[12], Since=now.AddSeconds(1) }));
        var match = Matchmaking.TryMatch(4,now.AddSeconds(2));
        Assert.Equal(12, match.DungeonId);
        Assert.True(match.RandomFor(1));
        Assert.False(match.RandomFor(2));
        Matchmaking.Made(10,12,match.Members.ToDictionary(id=>id,id=>(1L,1)));
        Matchmaking.MarkMercenary(10,1);
        Assert.False(Matchmaking.Mercenary(10,2,12));
        Assert.False(Matchmaking.Mercenary(10,1,11,true));
        Assert.True(Matchmaking.Mercenary(10,1,12,true));
        Assert.False(Matchmaking.Mercenary(10,1,12,true));
        Matchmaking.MarkMercenary(10,1);
        Matchmaking.Left(10,1,now);
        Assert.False(Matchmaking.Mercenary(10,1,12));
    }

    [Theory]
    [InlineData("2026-07-07T05:00:00Z")]
    [InlineData("2026-12-29T06:00:00Z")]
    public void ThreePerCharacterBeforeTuesdaySevenInParis(string reset)
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        var next = DateTimeOffset.Parse(reset);
        var before = next.AddSeconds(-1);
        for (int i=0;i<3;i++) Assert.True(MercenaryRewards.SpendSlot(db,1,before));
        Assert.False(MercenaryRewards.SpendSlot(db,1,before));
        Assert.True(MercenaryRewards.SpendSlot(db,2,before));
        Assert.True(MercenaryRewards.SpendSlot(db,1,next));
        Assert.False(MercenaryRewards.SpendSlot(db,1,before));
    }

    [Fact]
    public void SubsetIsStableAndNeverIncludesOtherRewards()
    {
        var options = Enumerable.Range(1,12).Select(i=>new TravelData.ChoiceOption(i,0,0,4,$"{i},1")).ToList();
        options.Add(new(13,0,0,4,"0,1"));
        options.Add(new(14,0,0,4,"1,5"));
        options.Add(new(15,0,0,1,"23,1"));
        var data = new TravelData.Choice(109,1,options);
        var first = MercenaryRewards.Offer(34294,27,1,data)!;
        Assert.Equal(3,first.Options.Distinct().Count());
        Assert.All(first.Options,o=>Assert.InRange(o.Id,1,12));
        Assert.Equal(first.Options,MercenaryRewards.Offer(34294,27,1,data)!.Options);
        Assert.Null(MercenaryRewards.Offer(34293,27,1,data));
        Assert.Null(MercenaryRewards.Offer(34294,27,1,data with { Options=options.Take(2).ToList() }));
    }
}
