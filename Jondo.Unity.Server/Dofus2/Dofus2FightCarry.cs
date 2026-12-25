using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>Whom it carries, and who carries it: a carried fighter stands wherever its carrier does.</summary>
    public Dofus2Fighter? Carrying { get; set; }
    public Dofus2Fighter? CarriedBy { get; set; }

    /// <summary>The spell it was picked up with: what that spell set on it goes when it is let go.</summary>
    public int CarrySpell { get; set; }

    /// <summary>Always the fight's own type, carried or not: the client counts nobody else as a tackler on the path it
    /// draws (TackleUtil.getTacklerOnCell), and writes the carrier into it (FightEntitiesFrame).</summary>
    public FightEntityDispositionInformations Disposition =>
        new() { CellId = Cell, Direction = (uint)Direction, CarryingCharacterId = CarriedBy?.Id ?? 0 };
}

/// <summary>Fighters who carry another one (Karcham), throw it (Chamrak), or lose it on the way.</summary>
internal sealed partial class Dofus2Fight
{
    private const int Carries = 50, Throws = 51, Drops = 52;

    /// <summary>The states of whoever carries (Portador) and of whoever is carried (Transportado).</summary>
    private const int Carrier = 3, Carried = 8;

    /// <summary>The states of the ones too heavy to be lifted (Pesado).</summary>
    private static readonly int[] Heavy = [7, 63];

    private static bool InCarry(Dofus2Fighter fighter) => fighter.Carrying is not null || fighter.CarriedBy is not null;

    private void Carry(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, List<NetworkMessage> messages)
    {
        if (caster == target || InCarry(caster) || InCarry(target) || target.Image || Fixed(target) || Heavy.Any(s => Holds(target, s))) return;
        messages.Add(new GameActionFightCarryCharacterMessage { ActionId = Carries, SourceId = caster.Id, TargetId = target.Id, CellId = target.Cell });
        caster.Carrying = target;
        target.CarriedBy = caster;
        target.CarrySpell = spell.SpellId;
        foreach (var (fighter, state) in new[] { (caster, Carrier), (target, Carried) })
            Set(caster, fighter, spell.SpellId, new Dofus2EffectRow(950, 0, 0, state, -1, 0, 'P', 0, 0, 0), null, 0, 950, 0, messages);
    }

    private void Throw(Dofus2Fighter caster, int cell, List<NetworkMessage> messages)
    {
        if (caster.Carrying is not { } load || !Free(cell)) return;
        messages.Add(new GameActionFightThrowCharacterMessage { ActionId = Throws, SourceId = caster.Id, TargetId = load.Id, CellId = cell });
        LetGo(load, cell, messages);
    }

    /// <summary>A carried fighter gets off its carrier onto a cell.</summary>
    private void Drop(Dofus2Fighter load, int cell, List<NetworkMessage> messages)
    {
        if (load.CarriedBy is not { } carrier) return;
        messages.Add(new GameActionFightDropCharacterMessage { ActionId = Drops, SourceId = carrier.Id, TargetId = load.Id, CellId = cell });
        LetGo(load, cell, messages);
    }

    private void LetGo(Dofus2Fighter load, int cell, List<NetworkMessage> messages)
    {
        var carrier = load.CarriedBy!;
        Unlink(load);
        load.Cell = cell;
        if (load.Alive) _moved.Add(load);
        foreach (var buff in carrier.Buffs.Where(b => b.State == Carrier).ToList()) Dispel(carrier, carrier, buff, messages);
        foreach (var buff in load.Buffs.Where(b => b.State == Carried || b.SpellId == load.CarrySpell).ToList()) Dispel(carrier, load, buff, messages);
    }

    private static void Unlink(Dofus2Fighter fighter)
    {
        if (fighter.CarriedBy is { } carrier)
        {
            int cell = fighter.Cell;
            carrier.Carrying = null;
            fighter.CarriedBy = null;
            fighter.Cell = cell;
        }
        if (fighter.Carrying is { } load) Unlink(load);
    }

    /// <summary>
    /// Before a death is told: the client takes a dead carrier's load off the map with it, and does not take a dead
    /// load off its carrier, so both are let go first.
    /// </summary>
    private void PartWith(Dofus2Fighter dying, List<NetworkMessage> messages)
    {
        if (dying.Carrying is { } load)
        {
            var (x, y) = Dofus2Maps.Point(dying.Cell);
            int beside = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }.Select(d => Dofus2Maps.CellAt(x + d.Item1, y + d.Item2))
                .Where(c => c >= 0 && Free(c)).DefaultIfEmpty(dying.Cell).First();
            Drop(load, beside, messages);
        }
        if (dying.CarriedBy is not null)
        {
            int cell = dying.Cell;
            Drop(dying, -1, messages);
            dying.Cell = cell;
        }
    }
}
