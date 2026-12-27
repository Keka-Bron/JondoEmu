using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class RelativeMapTests
{
    private static MapInfo Map(long id, int x = 0, int y = 0, long flags = 0)
        => new() { MapId = id, PosX = x, PosY = y, Flags = flags };

    [Fact]
    public void Cycles_by_positive_id_including_arenas_and_wraps_only_at_the_end()
    {
        var maps = new[]
        {
            Map(long.MaxValue, flags: MapManager.RaidArenaFlags), Map(0), Map(100),
            Map(-4), Map(20, flags: MapManager.ArenaFlags), Map(50, -1), Map(30, 0, -1)
        }.ToDictionary(m => m.MapId);
        var index = new MapLookup.RelativeIndex(maps);

        void Check(long from, long to, int position, bool wrapped)
        {
            var match = MapLookup.NextRelative(from, maps, index);
            Assert.NotNull(match);
            Assert.Same(maps[to], match.Map);
            Assert.Equal((3, position, wrapped), (match.Candidates, match.Position, match.Wrapped));
        }

        Check(20, 100, 2, false);
        Check(100, long.MaxValue, 3, false);
        Check(long.MaxValue, 20, 1, true);
        foreach (long id in new long[] { -4, 0, 30, 50, 999 })
            Assert.Null(MapLookup.NextRelative(id, maps, index));
    }

    [Fact]
    public void A_replacement_table_does_not_inherit_the_original_cycle()
    {
        var maps = new[] { Map(1), Map(2), Map(3, -1) }.ToDictionary(m => m.MapId);
        var index = new MapLookup.RelativeIndex(maps);
        var other = new[] { Map(1), Map(2, -1), Map(3) }.ToDictionary(m => m.MapId);
        Assert.Same(other[3], MapLookup.NextRelative(1, other, index)!.Map);
        Assert.Null(MapLookup.NextRelative(2, other, index));

        maps.Add(4, Map(4));
        Assert.Same(maps[4], MapLookup.NextRelative(2, maps, index)!.Map);
        maps.Remove(2);
        Assert.Same(maps[4], MapLookup.NextRelative(1, maps, index)!.Map);
    }
}
