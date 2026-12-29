using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class DigSiteTests
{
    [Fact]
    public void Crossing_an_obstacle_cancels_the_delivery_until_another_pickup()
    {
        DigSite site = new();
        Place start = new(1001, -12, -14, -3), obstacle = new(1001, -12, -13, -3), crate = new(1001, -12, -12, -3);
        Dictionary<long, WorldElement> zones = new()
        {
            [25492] = new(25492, ElementKind.ZoneTrigger, -12, -13, -3) { Cells = [(-12, -13, -3)] },
            [25508] = new(25508, ElementKind.ZoneTrigger, -12, -12, -3) { Cells = [(-12, -12, -3)] }
        };
        site.PickUp([1, 3]);
        Assert.Equal(DigSite.Result.Dropped, site.Carry(1, [start, obstacle, crate], zones, out _));
        Assert.Equal(DigSite.Result.Walking, site.Carry(1, [start, crate], zones, out _));
        site.PickUp([1, 3]);
        Assert.Equal(DigSite.Result.Delivered, site.Carry(1, [start, crate], zones, out var credited));
        Assert.True(credited!.SetEquals([1, 3]));
        Assert.Equal(DigSite.Result.Walking, site.Carry(1, [start, crate], zones, out _));
    }

    [Fact]
    public void Reading_out_of_order_requires_starting_over()
    {
        DigSite site = new();
        Assert.True(site.Read(DigSite.Chapter(25512)));
        Assert.False(site.Read(DigSite.Chapter(25513)));
        Assert.False(site.Read(DigSite.Chapter(25514)));
        foreach (long element in new long[] { 25512, 25514, 25513, 25515 })
            Assert.True(site.Read(DigSite.Chapter(element)));
    }

    [Fact]
    public void Four_different_finds_are_needed_in_the_same_visit()
    {
        DigSite site = new();
        foreach (long element in new long[] { 25490, 25490, 25488, 25521, 25512 })
            Assert.False(site.Identify(element));
        Assert.False(new DigSite().Identify(25489));
        Assert.True(site.Identify(25489));
        Assert.False(site.Identify(25489));
    }
}
