using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Network;

/// <summary>Placement visuals from resolved fight state. Recipients are chosen by the fight handler.</summary>
internal static class CombatMarks
{
    /// <summary>
    /// The rows of the client's MarksDataRoot the marks without an effect value of their own are drawn
    /// with. The 3.8 client draws nothing for row 0: a glyph's row is its third parameter, a portal is
    /// row 18 (row 17 is the same drawing in red), and a wall has no row known to be its own, so it takes
    /// 144, the plain red cell. INFERRED: the wall's row is chosen by the red the 3.6 client draws.
    /// </summary>
    private const int PortalMarkData = 18, WallMarkData = 144;

    private static GameActionFightEvent Place(int action, long author, int id, FightMarkType kind, int spell,
        int level, int cell, IReadOnlyList<FightMarkedCell> cells, int param1 = 0, int param2 = 0,
        int param3 = 0, bool active = true, int? markData = null)
        => new(author, action, new FightActionCaseMarkCells(new(new(cells, id, level, spell, cell,
            active, author, kind, Team.Challenger, param1, param2, param3, markData ?? param3)))); // Team is the captured default, independent of audience.

    private static FightMarkedCell[] Footprint(Glifo glyph)
        => glyph.Casillas.Select(cell => new FightMarkedCell(cell, glyph.Color)).ToArray();

    internal static GameActionFightEvent Wall(Glifo wall, int cell)
        => Place(FightProtocol.PlacedGlyph, wall.Dueno, wall.Id, FightMarkType.Wall, wall.Hechizo,
            wall.Grado, cell, [new(cell, wall.Color)], markData: WallMarkData);

    internal static GameActionFightEvent Portal(Portal portal)
        => Place(FightProtocol.PlacedGlyph, portal.Owner, portal.Id, FightMarkType.Portal, portal.LayingSpell,
            portal.Grade, portal.Cell, [new(portal.Cell, FightProtocol.PortalColour)],
            param1: portal.DiceNum, param2: portal.DiceSide, active: portal.Active,
            markData: PortalMarkData);

    internal static GameActionFightEvent Glyph(Glifo glyph, int cell, int spell, int grade)
        // The engine uses Glifo for both glyphs and Huppermage runes (effect 2022), but the
        // client has a distinct Rune mark type. Treating runes as ordinary glyphs lets them
        // fire correctly server-side while hiding their damage from the client's rune preview.
        => Place(FightProtocol.PlacedGlyph, glyph.Dueno, glyph.Id,
            glyph.Tipo == 2022 ? FightMarkType.Rune : FightMarkType.Glyph, spell, grade,
            cell, Footprint(glyph), param1: glyph.Hechizo, param2: 1, param3: glyph.Color);

    internal static GameActionFightEvent Trap(Glifo trap, int cell, int spell, int grade)
    {
        FightMarkedCell[] cells = trap.ZoneSize > 0 && trap.ZoneShape is 'C' or 'X'
            ? [new(cell, trap.Color, trap.ZoneSize, trap.ZoneShape == 'X' ? FightMarkCellsType.CellsCross : FightMarkCellsType.CellsCircle)]
            : Footprint(trap);
        return Place(FightProtocol.PlacedTrap, trap.Dueno, trap.Id, FightMarkType.Trap, spell, grade, cell,
            cells, param1: trap.Hechizo, param2: 3, param3: trap.Color);
    }

    /// <summary>A mark that casts nothing and only shows: a prison glyph (4040) or a preview mark (4074).</summary>
    internal static bool IsShownOnly(Glifo mark)
        => mark.Tipo is EffectSupport.PrisonGlyph or EffectSupport.PreviewMark;

    /// <summary>
    /// The mark kind the client draws a preview mark (4074) as, when this build's protocol has
    /// one: FightMarkType.Preview is a member of the 3.8 protocol only.
    /// </summary>
    private static readonly FightMarkType? PreviewKind
        = Enum.TryParse<FightMarkType>("Preview", out var kind) ? kind : null;

    /// <summary>
    /// A shown-only mark, laid as its effect (4040 or 4074) with its footprint and its value as
    /// a glyph's are; null when this build's protocol has no kind for it. A prison's params are
    /// its walking and spell rules, which the client keeps in each cell's CellMarkData (see
    /// FightPrisons): sent as 0, every prison was barred both ways on the client's side.
    /// INFERRED: the action and the params are not measured; the rules ride as a portal's dice do.
    /// </summary>
    internal static GameActionFightEvent? Shown(Glifo mark)
    {
        bool prison = mark.Tipo == EffectSupport.PrisonGlyph;
        FightMarkType? kind = prison ? FightMarkType.PrisonGlyph : PreviewKind;
        if (kind is not { } markKind) return null;
        int cell = mark.Centro >= 0 ? mark.Centro : mark.Casillas.FirstOrDefault();
        return Place(mark.Tipo, mark.Dueno, mark.Id, markKind, mark.HechizoQueLoPuso, mark.GradoQueLoPuso,
            cell, Footprint(mark), param1: prison ? mark.PrisonWalking : 0, param2: prison ? mark.PrisonSpells : 0,
            param3: mark.Color);
    }

    internal static GameActionFightEvent Aura(Glifo glyph, int grade)
    {
        bool lance = glyph.HechizoQueLoPuso == ForgelanceCombat.LanceAura;
        FightMarkedCell[] cells = lance && glyph.Grado == 2 ? Footprint(glyph)
            : !lance && glyph.Hechizo == 23847 ? [new(glyph.Centro, glyph.Color, ZoneSize: 2)] : [];
        return Place(1091, glyph.Dueno, glyph.Id, FightMarkType.Glyph, glyph.HechizoQueLoPuso, grade,
            glyph.Centro, cells, param1: glyph.Hechizo, param2: lance ? glyph.Grado : 1, param3: glyph.Color);
    }
}
