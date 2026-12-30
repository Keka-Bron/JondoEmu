using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>A room of a haven bag, with the gem that opens it and the one that lets more things in it; 0 is none.</summary>
/// <param name="Locked">Its gem cannot be taken out.</param>
public sealed record HavenRoom(int Gem, long GemUid, int Second = 0, long SecondUid = 0, bool Locked = false)
{
    public static readonly HavenRoom Closed = new(0, 0);
}

/// <summary>One of those that a bag has rights of its own for.</summary>
public sealed record HavenGuest(long Character, string Name, byte Rooms);

/// <summary>
/// In which rooms of a haven bag the others may be, by what their gems make of them: a bit for each kind of gem. Its client looks first for
/// somebody by its number, then for its guild and at last for everybody (fzH.a), and lets it walk nowhere else.
/// </summary>
public sealed record HavenRights(byte Everybody, byte? Guild, IReadOnlyList<HavenGuest> People)
{
    /// <summary>Ours: until its owner says something, whoever comes in may be in all of them. The client only knows of what has been said.</summary>
    public static readonly HavenRights Open = new(byte.MaxValue, null, []);

    private const byte All = 0, OfGuild = 1;

    /// <param name="kind">The kind of the gem that makes the room.</param>
    public bool Allow(long character, bool sameGuild, int kind)
    {
        byte rooms = People.FirstOrDefault(each => each.Character == character) is { } own ? own.Rooms : sameGuild && Guild is { } guild ? guild : Everybody;
        return (rooms & (1 << kind)) != 0;
    }

    public void Write(WireWriter writer, bool locked)
    {
        writer.Bool(locked).Short(Guild is null ? 1 : 2).Byte(All).Byte(Everybody);
        if (Guild is { } guild)
            writer.Byte(OfGuild).Byte(guild);
        writer.Short(People.Count);
        foreach (HavenGuest each in People)
            writer.Long(each.Character).Text(each.Name).Byte(each.Rooms);
    }

    public static HavenRights Read(WireReader body)
    {
        body.Bool();                                     // whether it is shut, which has a message of its own
        byte everybody = 0;
        byte? guild = null;
        for (int left = body.Short(); left > 0; left--)
        {
            byte group = body.Byte(), rooms = body.Byte();
            if (group == OfGuild)
                guild = rooms;
            else
                everybody = rooms;
        }

        List<HavenGuest> people = [];
        for (int left = body.Short(); left > 0; left--)
            people.Add(new HavenGuest(body.Long(), body.Text(), body.Byte()));
        return new HavenRights(everybody, guild, people);
    }
}

/// <summary>The owner of a bag has shut the window of who may be in which rooms.</summary>
public sealed record HavenRightsRequest(HavenRights Rights)
{
    public static HavenRightsRequest Read(WireReader body) => new(HavenRights.Read(new WireReader(body.Block())));
}

/// <summary>Who may be in the rooms of the bag that the player is in has changed.</summary>
/// <param name="Owner">The character it is of (brn.Xi).</param>
public sealed record HavenRightsNow(long Owner, HavenRights Rights, bool Locked) : IToClient
{
    public void Write(WireWriter writer)
    {
        var rights = new WireWriter();
        Rights.Write(rights, Locked);
        writer.Long(Owner).Block(rights.ToArray());
    }
}

/// <summary>A haven bag, as its owner and whoever is in it have it.</summary>
/// <param name="Rooms">All nine, in order.</param>
public sealed record HavenBagSheet(long Account, long Owner, string Name, IReadOnlyList<HavenRoom> Rooms)
{
    public long Guild { get; init; }

    /// <summary>Nobody else may come in.</summary>
    public bool Locked { get; init; }

    /// <summary>In which rooms those who come in may be.</summary>
    public HavenRights Rights { get; init; } = HavenRights.Open;

    /// <summary>It stays where it is when its owner leaves the game.</summary>
    public bool Stays { get; init; }

    /// <summary>One of the ways a bag can look inside, by the client's own numbers; 0 is the first.</summary>
    public int Look { get; init; }

    /// <summary>What its orchestrion plays: a tune of one of the client's lists. With none, the music of the bag.</summary>
    public HavenTune? Tune { get; init; }

    internal void Write(WireWriter writer)
    {
        writer.Long(Account).Long(Owner).Text(Name).Long(Guild).Short(Tune?.List ?? 0).Long(Tune?.Id ?? 0);
        writer.Byte(Rooms.Count);
        for (int place = 0; place < Rooms.Count; place++)
        {
            HavenRoom room = Rooms[place];
            writer.Byte(place).Short(0).Byte(0);         // nothing in it, and the kind of what opens it: gems
            writer.Bool(room.Locked);
            Gem(room.Gem, room.GemUid);
            Gem(room.Second, room.SecondUid);
        }

        writer.Int(Look).Bool(false);                    // and no shop
        Rights.Write(writer, Locked);
        writer.Bool(Stays);

        void Gem(int item, long uid) => writer.Int(item == 0 ? -1 : item).Long(item == 0 ? -1 : uid);
    }
}

/// <summary>A haven bag where its owner has gone into it: the client draws it by its look and says whose it is.</summary>
public sealed record HavenBagSpot(long Id, int X, int Y, short Altitude, HavenBagSheet Bag)
{
    public byte[] Pack() => new WireWriter().Long(Id).Int(X).Int(Y).Short(Altitude).Bool(Bag.Locked).Bool(false) // and no shop
        .Long(Bag.Account).Long(Bag.Owner).ShortText(Bag.Name).Long(Bag.Guild).Int(Bag.Look).Byte(0).Byte(0).ToArray(); // with nothing on show
}

/// <summary>A tune, by the list of the client that it is in.</summary>
public sealed record HavenTune(short List, long Id);

/// <summary>What the orchestrion of the bag the player is in plays from now on.</summary>
/// <param name="Tune">Null for the music of the bag.</param>
public sealed record HavenBagTune(HavenTune? Tune) : IToClient
{
    public void Write(WireWriter writer) => writer.Short(Tune?.List ?? 0).Long(Tune?.Id ?? 0);
}

/// <summary>The bag the player is in has changed.</summary>
public sealed record HavenBagNow(HavenBagSheet Bag) : IToClient
{
    public void Write(WireWriter writer) => Bag.Write(writer);
}

/// <summary>The player goes into a haven bag; its own is already in its client.</summary>
/// <param name="Other">The bag, when it is of somebody else.</param>
public sealed record HavenBagEntered(bool Stays, HavenBagSheet? Other) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(true).Bool(Other is null).Int(0);
        if (Other is null)
            writer.Bool(Stays).Bool(true);
        else
            Other.Write(writer);
    }
}

/// <summary>The player cannot go into a haven bag now.</summary>
public sealed record HavenBagRefused(bool Own) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(false).Bool(Own).Int(0);
}

public sealed record HavenBagLeft : IToClient
{
    public void Write(WireWriter writer)
    {
    }
}

/// <summary>A gem of the bags is now in a room.</summary>
public sealed record HavenGemPut(long Gem, int Room) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Gem).Byte(Room);
}

/// <summary>A gem of a room is now in the bags.</summary>
public sealed record HavenGemTaken(long Bag, int Place, int Room, bool First) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Bag).Byte(Place).Byte(Room).Bool(First);
}

/// <summary>Two rooms have changed gems.</summary>
public sealed record HavenGemsSwapped(bool First, bool OtherFirst, int Room, int Other) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(First).Bool(OtherFirst).Byte(Room).Byte(Other);
}

public sealed record HavenGemTakeRequest(long Bag, int Place, int Room, bool First)
{
    public static HavenGemTakeRequest Read(WireReader body) => new(body.Long(), body.Byte(), body.Byte(), body.Bool());
}

public sealed record HavenGemSwapRequest(bool First, bool OtherFirst, int Room, int Other)
{
    public static HavenGemSwapRequest Read(WireReader body) => new(body.Bool(), body.Bool(), body.Byte(), body.Byte());
}
