using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Traps and glyphs in a fight nobody is connected to. They need the client's maps and spells: without them they check nothing.</summary>
public sealed class Dofus2TrapAndGlyphTests
{
    private const int MassTrap = 79, BurningGlyph = 10;

    private static Dofus2Fighter Fighter(int id, int team, int cell) =>
        new() { Id = id, Team = team, Look = new EntityLook(), Level = 1, Cell = cell, Life = 1000, MaxLife = 1000, Ap = 12, MaxAp = 12, Mp = 6, MaxMp = 6 };

    /// <summary>A row of seven free cells in a straight line, with room around its middle, on some fight map.</summary>
    private static bool Ready(out long map, out List<int> line)
    {
        (map, line) = (0, []);
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        map = Dofus2Maps.Start.MapId;
        for (int cell = 0; cell < 560; cell++)
        {
            var (x, y) = Dofus2Maps.Point(cell);
            var cells = Enumerable.Range(0, 7).Select(i => Dofus2Maps.CellAt(x + i, y)).ToList();
            long on = map;
            if (!cells.All(c => c >= 0 && Dofus2Maps.IsWalkable(on, c))) continue;
            line = cells;
            return true;
        }
        Assert.Fail("no straight line on the starting map");
        return false;
    }

    /// <summary>Casts until it is no critical failure.</summary>
    private static async Task LayAsync(Dofus2Fight fight, Dofus2Fighter caster, int spell, int cell)
    {
        for (int i = 0; i < 50 && fight.Marks.Count == 0; i++) await fight.CastAsync(caster, Dofus2Spells.Level(spell, 1)!, cell);
    }

    private static List<uint> Keys(params int[] cells) => [.. cells.Select(c => (uint)(1 << 12 | c))];

    [Fact]
    public async Task A_walk_stops_on_the_trap_and_sets_it_off_once()
    {
        if (!Ready(out long map, out var line)) return;
        Dofus2Fighter sram = Fighter(1, 0, line[0]), foe = Fighter(2, 1, line[6]);
        var fight = Dofus2Fight.Of(map, sram, foe);
        await LayAsync(fight, sram, MassTrap, line[2]);
        var trap = Assert.Single(fight.Marks);
        Assert.True(trap.IsTrap);

        int edge = line.Last(trap.Cells.Contains), steps = 6 - line.IndexOf(edge);
        await fight.SendMoveAsync(foe, Keys(line[6], line[1]), line[1], 5);
        Assert.Equal(edge, foe.Cell);
        Assert.Equal(6 - steps, foe.Mp);
        Assert.True(foe.Life < 1000);
        Assert.Empty(fight.Marks);
    }

    [Fact]
    public async Task Whoever_stands_where_a_trap_is_laid_does_not_set_it_off()
    {
        if (!Ready(out long map, out var line)) return;
        Dofus2Fighter sram = Fighter(1, 0, line[0]), foe = Fighter(2, 1, line[4]);
        var fight = Dofus2Fight.Of(map, sram, foe);
        await LayAsync(fight, sram, MassTrap, line[3]);
        Assert.Single(fight.Marks);
        Assert.Equal(1000, foe.Life);
    }

    [Fact]
    public async Task A_glyph_burns_whoever_starts_its_turn_on_it_until_it_runs_out()
    {
        if (!Ready(out long map, out var line)) return;
        Dofus2Fighter feca = Fighter(1, 0, line[0]), on = Fighter(2, 1, line[4]);
        var fight = Dofus2Fight.Of(map, feca, on);
        await LayAsync(fight, feca, BurningGlyph, line[4]);
        var glyph = Assert.Single(fight.Marks);
        Assert.False(glyph.IsTrap);

        await fight.GlyphsAsync(on, Dofus2Fight.LayEndGlyph);
        Assert.Equal(1000, on.Life);
        await fight.GlyphsAsync(on, Dofus2Fight.LayGlyph);
        Assert.True(on.Life < 1000);

        for (int turns = glyph.Left; turns > 1; turns--) Assert.Empty(fight.CountDownMarks(feca));
        Assert.Contains(fight.CountDownMarks(feca), m => m is GameActionFightUnmarkCellsMessage);
        Assert.Empty(fight.Marks);
    }

    [Fact]
    public void The_other_side_is_not_told_where_a_trap_is()
    {
        Dofus2Fighter sram = Fighter(1, 0, 300), friend = Fighter(2, 0, 301), foe = Fighter(3, 1, 302);
        List<NetworkMessage> messages =
        [
            new GameActionFightSpellCastMessage { SourceId = 1, DestinationCellId = 310, SpellId = MassTrap, SpellLevel = 1 },
            new GameActionFightMarkCellsMessage { ActionId = 400, SourceId = 1, Mark = new GameActionMark { MarkType = 2, Cells = [] } },
        ];
        Assert.Equal(2, Dofus2Fight.SeenBy(friend, sram, messages).Length);
        var cast = Assert.IsType<GameActionFightSpellCastMessage>(Assert.Single(Dofus2Fight.SeenBy(foe, sram, messages)));
        Assert.Equal(-1, cast.DestinationCellId);
    }
}
