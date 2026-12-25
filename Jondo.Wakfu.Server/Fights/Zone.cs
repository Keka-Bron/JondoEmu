using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>A glyph, or something like it, that somebody has left on the ground of a fight.</summary>
internal sealed class Zone(long uid, GroundArea row, Cell cell, Fighter caster, int level, int facing, SpellRun run)
{
    public long Uid { get; } = uid;
    public GroundArea Row { get; } = row;
    public Cell Cell { get; } = cell;
    public Fighter Caster { get; } = caster;
    public int Level { get; } = level;
    public SpellRun Run { get; } = run;

    private readonly HashSet<(int X, int Y)> _cells = [.. EffectArea.Cells(row.Shape, row.Size, cell, facing)];

    public bool Covers(Cell at) => _cells.Contains((at.X, at.Y));

    /// <summary>What stands for it where an effect asks for a target: there are states that are put on the ground.</summary>
    public Fighter Body { get; } = new(
        new Challenger(uid, ActorKind.Ground, 0, level, new World.Place(0, cell.X, cell.Y, cell.Altitude)) { Health = 1 }, caster.Team, cell);

    /// <summary>How many times more it acts; below zero there is no end.</summary>
    public int Times { get; set; } = row.Times;
}
