using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>A glyph, or something like it, that somebody has left on the ground of a fight.</summary>
internal sealed class Zone(long uid, GroundArea row, Cell cell, Fighter caster, int level, int facing, SpellRun run, IEnumerable<Cell>? cells = null)
{
    public long Uid { get; } = uid;
    public GroundArea Row { get; } = row;
    /// <summary>Where it is: with whoever has it around, when somebody does.</summary>
    public Cell Cell => Carrier?.Cell ?? cell;
    public Fighter? Carrier { get; init; }
    public Fighter Caster { get; } = caster;
    public int Level { get; } = level;
    public SpellRun Run { get; } = run;
    public int Facing { get; } = facing;

    /// <summary>As it is told to somebody who was not there when it was left.</summary>
    public FightGroundThing Told => new(Row.Id, Uid, Cell, Caster.Id, Level, Facing, Carrier?.Id ?? 0) { Own = Row.Kind switch
    {
        "GLYPH" => Middle(new WireWriter().Bool(Row.Values is [1, ..])).Byte(Facing).ToArray(),
        "HOUR" => new WireWriter().Byte(0).Bool(false).ToArray(),
        "WALL" or "BEACON" or "BOMB" or "BARREL" => Lives(0),
        "FAKE_FIGHTER" => Lives(1),
        _ => [],
    } };

    private WireWriter Middle(WireWriter writer)
    {
        Cell.Write(writer);
        return writer;
    }

    /// <summary>Its health, now and at most: nothing here loses any before it goes.</summary>
    private byte[] Lives(int at)
    {
        float More(int index) => Row.Values.Count > index ? Row.Values[index] : 0;
        int most = (int)Math.Clamp(More(at) + Level * More(at + 1), 1, int.MaxValue / 2);
        return new WireWriter().Int(most).Int(most).ToArray();
    }

    /// <summary>The way it was told to look, when it was told one.</summary>
    public int? Faces { get; init; }

    private readonly HashSet<(int X, int Y)> _cells = [.. cells?.Select(each => (each.X, each.Y)) ?? EffectArea.Cells(row.Shape, row.Size, cell, facing)];

    public bool Covers(Cell at) => CoversFrom(Cell, at);

    /// <summary>Whether it would reach a cell from another one.</summary>
    public bool CoversFrom(Cell middle, Cell at) => _cells.Contains((at.X - middle.X + cell.X, at.Y - middle.Y + cell.Y));

    /// <summary>Whether it reaches somebody, by any of the cells of its body, where it is or somewhere else.</summary>
    public bool Touches(Fighter who) => TouchesFrom(Cell, who, who.Cell);
    public bool Touches(Fighter who, Cell at) => TouchesFrom(Cell, who, at);
    public bool TouchesFrom(Cell middle, Fighter who) => TouchesFrom(middle, who, who.Cell);

    private bool TouchesFrom(Cell middle, Fighter who, Cell at) =>
        who.Radius == 0 ? CoversFrom(middle, at) : who.Body(at).Any(cell => CoversFrom(middle, new Cell(cell.X, cell.Y, at.Altitude)));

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

    /// <summary>What stands there as if it were somebody: a wall, or a thing with a body.</summary>
    public bool Stands => Row.Kind is "WALL" or "FAKE_FIGHTER";

    /// <summary>Whether nobody can be where it is, and whether nothing is seen through it: its own row says each one (ffs and ffl of the client).</summary>
    public bool Blocks => Says(Row.Kind == "WALL" ? 2 : 3);
    public bool Hides => Says(Row.Kind == "WALL" ? 3 : 4) && !Has(SeenThrough);

    private const int SparesFriends = 1, SeenThrough = 10;

    /// <summary>What it can do, or cannot, of its own or because something says so (ffD of the client).</summary>
    public bool Has(int property) => Row.Properties.Contains(property)
        || Body.Lasting.Exists(each => each.Effect.Action == EffectAction.AreaProperty && each.Value == property);

    public bool SparesAllies => Has(SparesFriends);

    /// <summary>By the first of its numbers the client tells apart what has a body: a microbot, and the rails between two of them.</summary>
    public bool IsMicrobot => IsThing(4);
    public bool IsRail => IsThing(6);

    private bool IsThing(int which) => Row.Kind == "FAKE_FIGHTER" && Row.Values.Count > 0 && (int)Row.Values[0] == which;

    private bool Says(int at) => Stands && (Row.Values.Count <= at || Row.Values[at] == 1);

    /// <summary>What goes along the edge of the fight: it is of nobody, it is there from the start and it never goes.</summary>
    public bool IsEdge => Row.Kind == "BATTLEGROUND_BORDER" && Caster.Id == Uid;

    /// <summary>What stands for it where an effect asks for a target: there are states that are put on the ground.</summary>
    public Fighter Body { get; } = caster.Id == uid ? caster : new(
        new Challenger(uid, ActorKind.Ground, 0, level, new World.Place(0, cell.X, cell.Y, cell.Altitude)) { Health = 1 }, caster.Team, cell);

    /// <summary>How many times more it acts; below zero there is no end.</summary>
    public int Times { get; set; } = row.Times;
}
