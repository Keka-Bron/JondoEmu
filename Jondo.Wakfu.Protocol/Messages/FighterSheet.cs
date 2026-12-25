using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The client's own numbers for what a fighter can do.</summary>
public enum Characteristic : byte
{
    Health = 1,
    ActionPoints = 2,
    MovementPoints = 3,
    WakfuPoints = 4,
    Initiative = 35,
    Armor = 97,
}

/// <summary>How much somebody has of something now, and how much it can have.</summary>
public readonly record struct Gauge(Characteristic What, int Now, int Most);

/// <summary>Somebody as a fight knows it.</summary>
public sealed record FighterSheet(long Id, int Kind, long OwnerId, int Breed, Cell Cell, int Direction, long World, int FightId)
{
    public IReadOnlyList<Gauge> Gauges { get; init; } = [];
    public bool Dead { get; init; }
    public int Level { get; init; }

    private const int NoObstacle = -1;

    /// <param name="slot">Its number among the bodies in the way on the ground of the fight.</param>
    public byte[] Pack(int slot = NoObstacle)
    {
        var writer = new WireWriter().Byte((int)CharacterForm.Fighter);
        Cell.Write(writer);
        writer.Long(World).Byte(Direction).Bool(false);  // and not out of its own bag
        Cell.Write(writer);
        writer.Long(World);
        writer.Int(FightId).Bool(false).Bool(Dead).Bool(false).Bool(false).Byte(slot).Bool(false); // nobody's summon
        WriteGauges(writer, Gauges);
        writer.Bool(false);                              // properties in the fight
        writer.Short(Breed);
        writer.Bool(false);                              // the client does not play it by itself
        if (Kind == ActorKind.Monster)
            writer.Short(Level).Short(0);                // and no states
        else
            WriteGauges(writer, []);
        writer.Long(Id).Byte(Kind).Long(OwnerId);
        writer.Bool(false);                              // hero of another player
        writer.Short(0);                                 // level lowered to
        return writer.ToArray();
    }

    public static void WriteGauges(WireWriter writer, IReadOnlyList<Gauge> gauges)
    {
        writer.Short(gauges.Count);
        foreach (Gauge gauge in gauges)
            writer.Byte((int)gauge.What).Int(gauge.Now).Int(0).Int(gauge.Most).Int(0); // least, most and percentage over it
    }
}
