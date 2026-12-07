using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Movement;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class BrakmarPrisonArrivalTests
{
    private const long JailMap=216663046, Mechanism=216530950;
    [Fact]
    public void Crossing_from_the_mechanism_room_lands_on_the_main_walkway()
    {
        MapManager.Initialize();
        MeasuredArrivals.Forget();
        Assert.True(MeasuredArrivals.TryGet(JailMap,Mechanism,out int cell,out int facing));
        Assert.Equal(333,cell);Assert.Equal(4,facing);
        Assert.True(MapManager.IsCellWalkable(JailMap,cell));
        Assert.Contains(cell,MapManager.GetFightWalkable(JailMap)!);
        Assert.False(MeasuredArrivals.TryGet(JailMap,216664070,out _,out _));
        Assert.False(MeasuredArrivals.TryGet(JailMap,out _,out _));
    }

    [Fact]
    public void Crossing_to_the_mechanism_room_lands_on_the_main_walkway()
    {
        MapManager.Initialize();
        MeasuredArrivals.Forget();
        Assert.True(MeasuredArrivals.TryGet(Mechanism,JailMap,out int cell,out int facing));
        Assert.Equal(465,cell);Assert.Equal(0,facing);
        Assert.True(MapManager.IsCellWalkable(Mechanism,cell));
        Assert.Contains(cell,MapManager.GetFightWalkable(Mechanism)!);
        Assert.False(MeasuredArrivals.TryGet(Mechanism,216530948,out _,out _));
    }

    [Theory]
    [InlineData(201)]
    [InlineData(202)]
    [InlineData(215)]
    [InlineData(216)]
    [InlineData(229)]
    [InlineData(230)]
    [InlineData(243)]
    public void Mechanism_cage_recovery_is_exact_and_never_applies_to_prisoners(int saved)
    {
        MeasuredArrivals.Forget();
        Assert.True(MeasuredArrivals.TryRecover(Mechanism,saved,false,out int cell));
        Assert.Equal(465,cell);
        Assert.False(MeasuredArrivals.TryRecover(Mechanism,saved,true,out cell));
        Assert.Equal(saved,cell);
        Assert.False(MeasuredArrivals.TryRecover(JailMap,saved,false,out cell));
        Assert.Equal(saved,cell);
        Assert.False(MeasuredArrivals.TryRecover(Mechanism,465,false,out cell));
    }

    [Theory]
    [InlineData(473)]
    [InlineData(487)]
    public void Only_known_stranded_visitors_recover_and_never_prisoners(int saved)
    {
        MeasuredArrivals.Forget();
        Assert.True(MeasuredArrivals.TryRecover(JailMap,saved,false,out int cell));
        Assert.Equal(333,cell);
        Assert.False(MeasuredArrivals.TryRecover(JailMap,saved,true,out cell));
        Assert.Equal(saved,cell);
        Assert.False(MeasuredArrivals.TryRecover(Mechanism,saved,false,out cell));
        Assert.Equal(saved,cell);
        Assert.False(MeasuredArrivals.TryRecover(JailMap,333,false,out cell));
        Assert.Equal(333,cell);
    }
}
