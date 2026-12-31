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
public readonly record struct Gauge(Characteristic What, int Now, int Most)
{
    public int Least { get; init; }

    /// <summary>So much more of the most there can be, in hundredths; its client works the whole out.</summary>
    public int More { get; init; }

    /// <summary>Something that is not used up: it can be of any size, and below zero.</summary>
    public static Gauge Of(int what, int value) => new((Characteristic)what, value, int.MaxValue) { Least = int.MinValue };
}

/// <summary>Somebody as a fight knows it.</summary>
public sealed record FighterSheet(long Id, int Kind, long OwnerId, int Breed, Cell Cell, int Direction, long World, int FightId)
{
    public IReadOnlyList<Gauge> Gauges { get; init; } = [];
    /// <summary>What it can always do, or never can.</summary>
    public IReadOnlyCollection<int> Properties { get; init; } = [];
    public bool Dead { get; init; }
    public int Level { get; init; }
    /// <summary>What it was called as, for somebody that was called to the fight.</summary>
    public SummonSheet? Called { get; init; }

    /// <summary>Whether the server plays it although it is of the side of a player who called it.</summary>
    public bool ActsAlone { get; init; }

    private const int NoObstacle = -1;

    /// <param name="slot">Its number among the bodies in the way on the ground of the fight.</param>
    public byte[] Pack(int slot = NoObstacle)
    {
        var writer = new WireWriter().Byte((int)CharacterForm.Fighter);
        Cell.Write(writer);
        writer.Long(World).Byte(Direction).Bool(false);  // and not out of its own bag
        Cell.Write(writer);
        writer.Long(World);
        writer.Int(FightId).Bool(false).Bool(Dead).Bool(false).Bool(false).Byte(slot).Bool(Called is not null);
        if (Called is { } called)
            writer.Raw((called with { Slot = slot }).PackForSheet());
        WriteGauges(writer, Gauges);
        writer.Bool(true).Short(Properties.Count);       // though there are none: without the list the client has nowhere to put those that come (eKz.zm)
        foreach (int property in Properties)
            writer.Byte(property).Byte(1);               // and how many times over
        writer.Short(Breed);
        writer.Bool(ActsAlone);
        if (Kind is ActorKind.Monster or ActorKind.Companion)
            writer.Short(Level).Short(0);                // and no states
        else
            WriteGauges(writer, []);
        writer.Long(Id).Byte(Kind).Long(OwnerId);
        writer.Bool(false);                              // hero of another player
        // The only level its client has of the characters of the others, lowered or not (bll.dsC): with 0 their window says "Lvl. 0".
        writer.Short(Kind is ActorKind.Monster or ActorKind.Companion ? 0 : Level);
        return writer.ToArray();
    }

    public static void WriteGauges(WireWriter writer, IReadOnlyList<Gauge> gauges)
    {
        writer.Short(gauges.Count);
        foreach (Gauge gauge in gauges)
            writer.Byte((int)gauge.What).Int(gauge.Now).Int(gauge.Least).Int(gauge.Most).Int(gauge.More);
    }
}
