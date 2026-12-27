using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>A glyph, or something like it, that somebody has left on the ground of a fight.</summary>
internal sealed class Zone(long uid, GroundArea row, Cell cell, Fighter caster, int level, int facing, SpellRun run)
{
    public long Uid { get; } = uid;
    public GroundArea Row { get; } = row;
    /// <summary>Where it is: with whoever has it around, when somebody does.</summary>
    public Cell Cell => Carrier?.Cell ?? cell;
    public Fighter? Carrier { get; init; }
    public Fighter Caster { get; } = caster;
    public int Level { get; } = level;
    public SpellRun Run { get; } = run;

    private readonly HashSet<(int X, int Y)> _cells = [.. EffectArea.Cells(row.Shape, row.Size, cell, facing)];

    public bool Covers(Cell at) => CoversFrom(Cell, at);

    /// <summary>Whether it would reach a cell from another one.</summary>
    public bool CoversFrom(Cell middle, Cell at) => _cells.Contains((at.X - middle.X + cell.X, at.Y - middle.Y + cell.Y));

    /// <summary>The client's number for its kind.</summary>
    public int Type => Row.Kind switch
    {
        "GLYPH" => 0, "HOUR" => 1, "BEACON" => 2, "TRAP" => 3, "AURA" => 4, "BATTLEGROUND_BORDER" => 5, "SIMPLE" => 6, "WALL" => 7, "WARP" => 8, "BOMB" => 9,
        "ENUTROF_DEPOSIT" => 12, "LOOT_AREA" => 13, "SIMPLE_WITH_REM" => 14, "FAKE_FIGHTER" => 15, "BARREL" => 16, "BOMB_COMBO" => 18, "GATE" => 19, "ARTIFACT" => 20,
        _ => -1,
    };

    /// <summary>Whether what it does goes around itself, and not around whoever has set it off.</summary>
    public bool ActsWhereItIs => Row.Kind is "TRAP" or "BEACON" or "BOMB" or "BARREL";

    /// <summary>Whether it is the one that acts, and not whoever has put it, as with a clock, an aura or a deposit.</summary>
    public bool ActsByItself => Row.Kind is not ("HOUR" or "AURA" or "ENUTROF_DEPOSIT");

    /// <summary>A portal: whoever stands on it can go on from any other of its side.</summary>
    public bool IsGate => Row.Kind == "GATE";

    /// <summary>Whether nobody can be where it is, as if somebody were.</summary>
    public bool Blocks => Row.Kind is "WALL" or "FAKE_FIGHTER";

    /// <summary>What stands for it where an effect asks for a target: there are states that are put on the ground.</summary>
    public Fighter Body { get; } = new(
        new Challenger(uid, ActorKind.Ground, 0, level, new World.Place(0, cell.X, cell.Y, cell.Altitude)) { Health = 1 }, caster.Team, cell);

    /// <summary>How many times more it acts; below zero there is no end.</summary>
    public int Times { get; set; } = row.Times;
}
