using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotFormationTests
{
    [Fact]
    public void Four_followers_do_not_stack_on_the_human_or_on_one_another()
    {
        const int leaderCell = 300;
        var floor = new HashSet<int> { leaderCell };
        foreach (int cell in MapGeometry.GetNeighbors(leaderCell)) floor.Add(cell);
        foreach (int neighbor in floor.ToArray())
            foreach (int cell in MapGeometry.GetNeighbors(neighbor)) floor.Add(cell);
        var members = new long[] { 10, 20, 30, 40, 50 };
        var chosen = members.Skip(1).Select(id =>
            PlayerbotPartyFormation.CellFor(id, 10, leaderCell, leaderCell, members,
                floor, new HashSet<int> { leaderCell })).ToArray();
        Assert.All(chosen, cell => Assert.True(cell >= 0 && cell != leaderCell && floor.Contains(cell)));
        Assert.Equal(chosen.Length, chosen.Distinct().Count());
        Assert.Equal(chosen, members.Skip(1).Select(id =>
            PlayerbotPartyFormation.CellFor(id, 10, leaderCell, leaderCell, members,
                floor, new HashSet<int> { leaderCell })).ToArray());
    }

    [Fact]
    public void No_walkable_cells_around_leader_means_no_stack_or_impossible_walk()
    {
        Assert.Equal(-1, PlayerbotPartyFormation.CellFor(20, 10, 300, 300,
            new long[] { 10, 20 }, new HashSet<int> { 300 }, new HashSet<int> { 300 }));
    }

    [Fact]
    public void Occupied_ideal_position_uses_a_different_real_cell()
    {
        const int leaderCell = 300;
        var floor = MapGeometry.GetNeighbors(leaderCell).ToHashSet();
        floor.Add(leaderCell);
        var members = new long[] { 10, 20, 30 };
        int first = PlayerbotPartyFormation.CellFor(20, 10, leaderCell, leaderCell, members,
            floor, new HashSet<int> { leaderCell });
        int shifted = PlayerbotPartyFormation.CellFor(20, 10, leaderCell, leaderCell, members,
            floor, new HashSet<int> { leaderCell, first });
        Assert.NotEqual(first, shifted);
        Assert.Contains(shifted, floor);
    }
}
