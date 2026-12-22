using System.Linq;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The 2.07 client's line of sight.</summary>
public sealed class Dofus2SightTests
{
    private static int Cell(int x, int y) => Dofus2Maps.CellAt(14 + x, y);

    [Fact]
    public void An_open_map_is_seen_whole_whatever_the_line()
    {
        // From 31 cells on, the client's own rounding ends a few lines beside their target.
        foreach (int from in new[] { 0, 13, 272, 300, 546, 559 })
            Assert.All(Enumerable.Range(0, 560).Where(to => Dofus2Maps.Distance(from, to) <= 30), to => Assert.True(Dofus2Sight.Clear(from, to, _ => true, _ => false), $"{from} to {to}"));
    }

    [Fact]
    public void Somebody_in_between_hides_what_is_behind_but_never_themselves()
    {
        int me = Cell(0, 0), near = Cell(2, 0), far = Cell(4, 0);
        Assert.True(Dofus2Sight.Clear(me, near, _ => true, c => c == near));
        Assert.False(Dofus2Sight.Clear(me, far, _ => true, c => c == near));
        Assert.True(Dofus2Sight.Clear(me, Cell(0, 4), _ => true, c => c == near));
    }

    [Fact]
    public void An_opaque_cell_hides_itself_too()
    {
        int me = Cell(0, 0), wall = Cell(2, 0);
        Assert.False(Dofus2Sight.Clear(me, wall, c => c != wall, _ => false));
        Assert.False(Dofus2Sight.Clear(me, Cell(3, 0), c => c != wall, _ => false));
        Assert.True(Dofus2Sight.Clear(me, Cell(1, 0), c => c != wall, _ => false));
    }

    [Fact]
    public void A_diagonal_goes_through_the_corners()
    {
        var beside = new[] { Cell(1, 0), Cell(0, 1), Cell(2, 1), Cell(1, 2) };
        Assert.True(Dofus2Sight.Clear(Cell(0, 0), Cell(2, 2), _ => true, beside.Contains));
        Assert.False(Dofus2Sight.Clear(Cell(0, 0), Cell(2, 2), _ => true, c => c == Cell(1, 1)));
    }
}
