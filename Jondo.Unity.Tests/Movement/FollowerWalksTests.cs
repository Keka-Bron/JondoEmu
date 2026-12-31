using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Movement;

/// <summary>Whoever follows a player and is sent elsewhere on the way goes on from where the client has it.</summary>
public sealed class FollowerWalksTests
{
    private const long Follower = 5, Master = 4, Map = 1;
    private const int Lag = 8;

    private readonly HandClock _clock = new();
    private readonly FollowerWalks _walks;
    private int _shown;

    public FollowerWalksTests() => _walks = new FollowerWalks(_clock);

    /// <summary>Straight steps, all alike.</summary>
    private static List<int> Path(int cells, int from = 300)
    {
        var path = new List<int> { from };
        while (path.Count < cells)
        {
            var (x, y) = MapGeometry.CellToPoint(path[^1]);
            path.Add(MapGeometry.PointToCell(x + 1, y));
        }
        return path;
    }

    private Task Go(IReadOnlyList<int> path, int end, Gait? gait = null)
        => _walks.SetOffAsync(Follower, Master, Map, end, path, gait ?? Gait.Of(path.Count, mounted: false), () => { _shown++; return Task.CompletedTask; });

    [Fact]
    public async Task On_the_way_it_is_on_the_cell_it_steps_on_next_and_sets_off_from_it_when_it_gets_there()
    {
        var first = Path(8);
        await Go(first, first[0]);
        Assert.Equal(1, _shown);
        int step = Gait.Running.Straight + Lag;

        _clock.Advance(TimeSpan.FromMilliseconds(2 * step + 40));
        var (cell, wait) = _walks.Next(Follower, Map, first[^1]);
        Assert.Equal(first[3], cell);
        Assert.Equal(step - 40, wait.TotalMilliseconds, 1);

        var back = Path(4).ToArray().Reverse().ToList();
        Assert.Equal(first[3], back[0]);
        var second = Go(back, first[^1]);
        Assert.False(second.IsCompleted);
        Assert.Equal(1, _shown);
        _clock.Advance(TimeSpan.FromMilliseconds(step - 40));
        await second;
        Assert.Equal(2, _shown);
        Assert.Equal(3 * step, _walks.ArrivesIn(Follower, Map, back[^1]).TotalMilliseconds, 2);
    }

    [Fact]
    public async Task Of_two_changes_of_mind_before_it_gets_there_only_the_last_is_told()
    {
        var first = Path(8);
        await Go(first, first[0]);
        _clock.Advance(TimeSpan.FromMilliseconds(20));
        var second = Go([first[1], first[0]], first[^1]);
        Assert.Equal((first[1], true), (_walks.Next(Follower, Map, first[0]).Cell, !second.IsCompleted));
        var third = Go(first[1..5], first[0]);
        _clock.Advance(TimeSpan.FromMilliseconds(Gait.Running.Straight + Lag));
        await Task.WhenAll(second, third);
        Assert.Equal(2, _shown);
    }

    [Fact]
    public async Task One_that_stands_or_was_put_elsewhere_sets_off_at_once()
    {
        var path = Path(6);
        await Go(path, path[0]);
        _clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal((path[^1], TimeSpan.Zero), _walks.Next(Follower, Map, path[^1]));

        var again = Path(6);
        await Go(again, path[^1]);
        // Its position says another cell or another map: that walk is over.
        Assert.Equal((77, TimeSpan.Zero), _walks.Next(Follower, Map, 77));
        Assert.Equal((again[^1], TimeSpan.Zero), _walks.Next(Follower, Map + 1, again[^1]));
        _walks.Forget(Follower);
        Assert.Equal((again[^1], TimeSpan.Zero), _walks.Next(Follower, Map, again[^1]));
        Assert.Equal(TimeSpan.Zero, _walks.ArrivesIn(Follower, Map, again[^1]));
    }

    /// <summary>A machine that draws slowly takes longer at every cell, with its own character as with those that follow it.</summary>
    [Fact]
    public async Task How_long_the_players_own_walk_takes_says_how_long_the_followers_does()
    {
        var path = Path(8);
        _walks.PlayerSetsOff(Master, Map, path, Gait.Running);
        _clock.Advance(TimeSpan.FromMilliseconds(4 * (Gait.Running.Straight + 30)));
        _walks.PlayerIsAt(Master, Map, path[4]);

        await Go(path, path[0]);
        Assert.Equal(7 * (Gait.Running.Straight + 30), _walks.ArrivesIn(Follower, Map, path[^1]).TotalMilliseconds, 1);
    }

    [Fact]
    public void Short_ways_are_walked_long_ones_run_and_faster_on_any_mount()
    {
        Assert.Equal(Gait.Walking, Gait.Of(3, mounted: false));
        Assert.Equal(Gait.Walking, Gait.Of(3, mounted: true));
        Assert.Equal(Gait.Running, Gait.Of(3, mounted: false, havenBag: true));
        Assert.Equal(Gait.Running, Gait.Of(4, mounted: false));
        Assert.Equal(Gait.Riding, Gait.Of(4, mounted: true));
        Assert.Equal(Gait.Walking, Gait.Of(20, mounted: true, slowly: true));

        var (x, y) = MapGeometry.CellToPoint(300);
        Assert.Equal(204, Gait.Running.Step(300, MapGeometry.PointToCell(x + 1, y + 1)));
        Assert.Equal(120, Gait.Running.Step(300, MapGeometry.PointToCell(x + 1, y - 1)));
        Assert.Equal(136, Gait.Running.Step(300, MapGeometry.PointToCell(x, y + 1)));
    }
}
