using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("lobbies")]
public sealed class MercenaryTests : IDisposable
{
    public MercenaryTests() => Matchmaking.Clear();

    [Theory]
    [InlineData(20, 1)]
    [InlineData(21, 2)]
    [InlineData(120, 6)]
    public void Reserved_search_preserves_the_request_kind(int level, int band)
    {
        var dungeon = new DungeonManager.Dungeon { Id = 8, OptimalLevel = level };
        var random = MatchmakingHandler.ReservedSearch(dungeon, true);
        var choice = Assert.IsType<DungeonMatchmakingSearchRequestCaseRandom>(random!.Search);
        Assert.Equal((DungeonMatchmakingLevelSlice)band, Assert.Single(choice.Value.LevelSlices));
        Assert.True(MatchmakingHandler.MatchesRandomTier(dungeon, choice.Value.LevelSlices));
        var classic = MatchmakingHandler.ReservedSearch(dungeon, false);
        var named = Assert.IsType<DungeonMatchmakingSearchRequestCaseClassic>(classic!.Search);
        Assert.Equal(8, Assert.Single(named.Value.DungeonIds));
        dungeon.OptimalLevel = 0;
        Assert.Null(MatchmakingHandler.ReservedSearch(dungeon, true));
    }
    public void Dispose() => Matchmaking.Clear();

    [Fact]
    public void Random_search_icon_is_visible_once_without_modifying_gameplay_alterations()
    {
        var original = new[] { new Alterations.Active { Id = 635, FromMs = 5, Kind = Alterations.Kind.Lasting } };
        var first = AlterationSnapshotService.Visible(original, 100).ToArray();
        Assert.Equal(2, first.Length);
        Assert.Same(original[0], first[0]);
        Assert.Equal(875, first[1].Id);
        Assert.Equal(100, first[1].FromMs);
        Assert.Equal(2, AlterationSnapshotService.Visible(first, 100).Count());
        Assert.Single(AlterationSnapshotService.Visible(original, 0));
        Assert.Single(original);
    }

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
