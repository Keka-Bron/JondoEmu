using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What an item that is a pet, or a mount, has of its own. The dates are in milliseconds since 1970.</summary>
/// <param name="Kind">Its row in the table of pets, or of mounts.</param>
public sealed record PetSheet(int Kind)
{
    public string Name { get; init; } = "";

    /// <summary>The dye it has on, by its item; 0 is none.</summary>
    public int Dye { get; init; }

    /// <summary>The cosmetic it wears; 0 is none.</summary>
    public int Worn { get; init; }
    public int Health { get; init; }
    public int Experience { get; init; }
    public long LastMeal { get; init; }

    /// <summary>When it was told to be hungry last.</summary>
    public long LastHungry { get; init; }

    /// <summary>What it was put to sleep with, and when; 0 is that it is awake.</summary>
    public int AsleepWith { get; init; }
    public long AsleepSince { get; init; }

    internal void Write(WireWriter writer) => writer.Int(Kind).Text(Name).Int(Dye).Int(Worn).Int(Health).Int(Experience)
        .Moment(LastMeal).Moment(LastHungry).Int(AsleepWith).Moment(AsleepSince);

    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Kind).Text(2, Name).Number(3, Dye).Number(4, Worn).Number(5, Health)
        .Number(6, Experience).Moment(7, LastMeal).Moment(8, LastHungry).Number(9, AsleepWith).Moment(10, AsleepSince);

    /// <summary>What everybody may see of the pet and the mount of a character: first a byte says whether it has one.</summary>
    internal static void WriteSeen(WireWriter writer, PetSheet? pet)
    {
        writer.Bool(pet is not null);
        if (pet is not null)
            writer.Int(pet.Kind).Int(pet.Dye).Int(pet.Worn).Int(pet.AsleepWith).Int(pet.Health).Int(0); // and no other look
    }
}

/// <summary>The pet and the mount somebody goes with now.</summary>
public sealed record PetsSeen(long CharacterId, PetSheet? Pet, PetSheet? Mount) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter part = new WireWriter().Byte((int)CharacterForm.Pets).Long(CharacterId);
        PetSheet.WriteSeen(part, Pet);
        PetSheet.WriteSeen(part, Mount);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }
}

/// <summary>What is different in a pet: only the parts that changed are sent.</summary>
/// <param name="Hungry">The player is told that it wants to eat.</param>
public sealed record PetChanged(long CharacterId, long Uid, PetSheet Before, PetSheet Now, bool Hungry = false) : IToClient
{
    private const byte Name = 0, Health = 1, Experience = 2, LastMeal = 3, LastHungry = 4, Dye = 5, Worn = 6, AsleepSince = 7, AsleepWith = 8;

    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Long(Uid).Short(Hungry ? 1 : 0);
        if (Before.Name != Now.Name)
            writer.Byte(Name).Block(Encoding.UTF8.GetBytes(Now.Name));
        Number(Health, Before.Health, Now.Health);
        Number(Experience, Before.Experience, Now.Experience);
        Date(LastMeal, Before.LastMeal, Now.LastMeal);
        Date(LastHungry, Before.LastHungry, Now.LastHungry);
        Number(Dye, Before.Dye, Now.Dye);
        Number(Worn, Before.Worn, Now.Worn);
        // Its client wants the item before the date.
        Number(AsleepWith, Before.AsleepWith, Now.AsleepWith);
        Date(AsleepSince, Before.AsleepSince, Now.AsleepSince);

        void Number(byte part, int before, int now)
        {
            if (before != now)
                writer.Byte(part).Int(now);
        }

        void Date(byte part, long before, long now)
        {
            if (before != now)
                writer.Byte(part).Moment(now);
        }
    }
}

/// <summary>To give a pet something of the bags.</summary>
public sealed record PetFeedRequest(long Pet, long Food, int Quantity)
{
    public static PetFeedRequest Read(WireReader body) => new(body.Long(), body.Long(), body.Int());
}

public sealed record PetNameRequest(long Pet, string Name)
{
    public static PetNameRequest Read(WireReader body) => new(body.Long(), Encoding.UTF8.GetString(body.Rest()));
}

/// <summary>To put on a pet a dye or a cosmetic, by its item; 0 takes it off.</summary>
public sealed record PetLookRequest(long Pet, int Item)
{
    public static PetLookRequest Read(WireReader body) => new(body.Long(), body.Int());
}

/// <summary>Why somebody cannot get on its mount, by the client's numbers.</summary>
public enum RideResult { Fine = 0, MountDead = 1, YouDead = 2, MountAsleep = 3, NotHere = 4, Busy = 5, TooSoon = 6, Failed = 7 }

public sealed record RideBegins(long CharacterId, RideResult Result = RideResult.Fine) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int((int)Result);
}

public sealed record RideEnds(long CharacterId) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId);
}
