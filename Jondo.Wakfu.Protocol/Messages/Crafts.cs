using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>A resource of the ground, at one of its steps.</summary>
public readonly record struct GroundResource(int Kind, int X, int Y, int Altitude, int Step);

/// <summary>The resources of a square of the map that comes into sight. The client forgets them with their square.</summary>
public sealed record ResourcesAppear(int SquareX, int SquareY, IReadOnlyList<GroundResource> Resources) : IToClient
{
    public void Write(WireWriter writer)
    {
        ProtoWriter all = new ProtoWriter().Number(1, SquareX).Number(2, SquareY);
        foreach (GroundResource one in Resources)
            all.Message(3, Pack(one));
        writer.Raw(all.ToArray());
    }

    /// <summary>The client draws it one below the altitude it is told (bQX.b): told that of its floor, ore sinks into its rock.</summary>
    private const int Above = 1;

    internal static ProtoWriter Pack(GroundResource one) => new ProtoWriter().Number(1, one.Kind).Number(2, one.X).Number(3, one.Y).Number(4, one.Altitude + Above)
                .Number(5, one.Step).Flag(6, false).Number(7, 0).Number(8, 0);
}

/// <summary>A resource goes to another of its steps.</summary>
public sealed record ResourceGrows(int X, int Y, int Altitude, int Step) : IToClient
{
    /// <summary>It falls, and there is nothing left of it.</summary>
    public const int Gone = 0;

    public void Write(WireWriter writer) => writer.Int(X).Int(Y).Short(Altitude).Short(Step).Long(0).Int(0);
}

/// <summary>A new one in the ground.</summary>
public sealed record ResourceAppears(GroundResource Resource) : IToClient
{
    public void Write(WireWriter writer) => writer.Raw(ResourcesAppear.Pack(Resource).ToArray());
}

/// <summary>Somebody begins, or ends, putting a seed in the ground.</summary>
/// <param name="Gesture">How it seems to do it.</param>
public sealed record PlantStarts(long CharacterId, int X, int Y, int Craft, int Gesture, int Milliseconds) : IToClient
{
    public byte State { get; init; } = Occupation.Begins;

    public void Write(WireWriter writer) => writer.Byte(State).Short(Occupation.Planting).Long(CharacterId).Int(Craft).Int(Milliseconds).Int(Gesture).Int(X).Int(Y);
}

/// <summary>How the planting of a seed has gone: only then does the client go on to the next cell the player has marked.</summary>
public sealed record PlantEnds(long Seed, bool Planted) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Seed).Int(1).Bool(Planted);
}

/// <summary>Somebody begins to dig in a cell, or to put in it something that only grows there. Unlike the seeds, all who see it are told when it begins and nobody when it ends.</summary>
public sealed record DigStarts(long CharacterId, int X, int Y, short Altitude, int Gesture, int Milliseconds) : IToClient
{
    public byte State { get; init; } = Occupation.Begins;

    public void Write(WireWriter writer) => writer.Byte(State).Short(Occupation.Digging).Long(CharacterId).Int(Milliseconds).Int(Gesture).Int(X).Int(Y).Short(Altitude);
}

/// <summary>Whether there was anything where somebody has dug: the client says so by itself.</summary>
public sealed record DigEnds(bool Found) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(Found);
}

/// <summary>What somebody is busy with, by the client's numbers.</summary>
public static class Occupation
{
    public const short Resting = 1, Planting = 2, Collecting = 3, Dead = 4, Trapping = 6, Making = 8, Sitting = 16, Emoting = 20, Digging = 26, LookingIn = 17, Drawing = 13;

    public const byte Begins = 1, Cancelled = 2, Ends = 3;
}

/// <summary>The player wants something of a resource.</summary>
public sealed record CollectRequest(int Collect, int X, int Y)
{
    public static CollectRequest Read(WireReader body)
    {
        var asked = new ProtoReader(body.Raw(body.Left));
        int At(int field) => (int)(asked.Number(field) ?? 0);
        return new(At(1), At(2), At(3));
    }
}

/// <summary>Somebody begins, or ends, getting something of a resource.</summary>
public sealed record CollectStarts(long CharacterId, int X, int Y, int Craft, int Collect, long Milliseconds) : IToClient
{
    public byte State { get; init; } = Occupation.Begins;

    public void Write(WireWriter writer) => writer.Byte(State).Short(Occupation.Collecting).Long(CharacterId)
        .Long(Milliseconds).Byte(0).Int(X).Int(Y).Byte(Craft).Int(Collect).Byte(0).Double(0).Int(0);
}

/// <summary>The player wants something of a monster of the world.</summary>
public sealed record MonsterCollectRequest(int Collect, long Monster)
{
    public static MonsterCollectRequest Read(WireReader body)
    {
        var asked = new ProtoReader(body.Raw(body.Left));
        return new((int)(asked.Number(1) ?? 0), asked.Number(2) ?? 0);
    }
}

/// <summary>Somebody begins, or ends, getting something of a monster.</summary>
public sealed record MonsterCollectStarts(long CharacterId, long Monster, int Collect, long Milliseconds) : IToClient
{
    public byte State { get; init; } = Occupation.Begins;

    public void Write(WireWriter writer) => writer.Byte(State).Short(Occupation.Trapping).Long(CharacterId).Long(Milliseconds).Long(Monster).Int(Collect);
}

/// <summary>Whether something can still be done to a monster of the world.</summary>
public sealed record MonsterOffers(long Monster, int What, bool Still) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Monster).Int(What).Bool(Still);
}

/// <summary>
/// What somebody has got by gathering. The client puts it in the bags by itself, tells of it, and makes a shortcut of a seed that it had none of:
/// nothing else has to say that those items are there.
/// </summary>
public sealed record CollectDone(int Craft, IReadOnlyList<ItemPut> Items) : IToClient
{
    private const byte Done = 5;

    public void Write(WireWriter writer)
    {
        writer.Int(0).Byte(Done).Int(0).Int(0).Byte(Craft).Byte(0).Short(0);     // of which thing and where, which it does not look at
        writer.Short(Items.Count);
        foreach (ItemPut each in Items)
            writer.Long(each.Uid).Int(each.Item.Kind).Byte(each.Item.Quantity).Long(each.Bag);
    }
}

/// <summary>A particle goes about with somebody of the world for a while.</summary>
public sealed record ActorParticle(long ActorId, int Particle, int Seconds) : IToClient
{
    /// <summary>The client counts it in milliseconds, in 32 bits: some 24 days.</summary>
    public const int Longest = int.MaxValue / 1000;

    public void Write(WireWriter writer) => writer.Long(ActorId).Int(Particle).Int(Seconds).Bool(true);
}

/// <summary>A monster of the world gets one of its properties.</summary>
public sealed record MonsterProperty(long Monster, byte Property) : IToClient
{
    /// <summary>It is a body on the ground.</summary>
    public const byte Dead = 19;

    public void Write(WireWriter writer) => writer.Long(Monster).Byte(Property);
}

/// <summary>The player has done, or left, what it was busy with.</summary>
public sealed record OccupationEndRequest(byte State, short Occupation)
{
    public const byte Done = 2, Left = 3;

    public static OccupationEndRequest Read(WireReader body) => new(body.Byte(), body.Short());
}

/// <summary>The experience of the account in its crafts, and the recipes it has learnt. It stays until the client closes.</summary>
public sealed record KnownCrafts(IReadOnlyDictionary<int, long> Experience, ILookup<int, int> Recipes) : IToClient
{
    /// <summary>Whether it works for others, and from which level of each craft.</summary>
    public bool WorksForOthers { get; init; }
    public IReadOnlyDictionary<int, ArtisanRule> Rules { get; init; } = new Dictionary<int, ArtisanRule>();

    /// <summary>What it asks of those who come to its haven bag to have things made.</summary>
    public CraftFees Fees { get; init; } = CraftFees.None;

    /// <summary>The place of this among all that the client keeps with the account.</summary>
    private const int CraftsBlock = 14;

    public void Write(WireWriter writer)
    {
        var all = new ProtoWriter();
        foreach (int craft in Experience.Keys.Union(Recipes.Select(each => each.Key)))
        {
            ProtoWriter one = new ProtoWriter().Number(1, Experience.GetValueOrDefault(craft))
                .Message(2, new ProtoWriter().Number(1, 0).Number(2, 0).Number(3, 0).Number(4, 0)); // how many things done
            foreach (int recipe in Recipes[craft])
                one.Message(3, new ProtoWriter().Number(1, recipe));
            all.Message(1, new ProtoWriter().Number(1, craft).Message(2, one));
        }

        ProtoWriter service = new ProtoWriter().Number(1, WorksForOthers ? 1 : 0);
        foreach (var (craft, rule) in Rules)
            service.Message(2, new ProtoWriter().Number(1, craft).Message(2, new ProtoWriter().Number(1, rule.Works ? 1 : 0).Number(2, rule.FromLevel)));
        all.Message(2, service).Bytes(3, Fees.Pack());
        writer.Int(1).Int(CraftsBlock).Block(all.ToArray());
    }
}

/// <summary>The player can work in a craft from now on.</summary>
public sealed record CraftLearnt(int Craft) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Craft);
}

/// <summary>More experience in a craft.</summary>
public sealed record CraftExperienceGain(int Craft, long Gained) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Craft).Long(Gained);
}

/// <summary>The player wants to make something on a table, so many times.</summary>
public sealed record MakeRequest(long TableId, int Recipe, int Times)
{
    public static MakeRequest Read(WireReader body) => new(body.Long(), body.Int(), body.Int());
}

/// <summary>The player begins to make something: its client says when the time is over.</summary>
public sealed record MakingBegins(long TableId, int Recipe, long Milliseconds) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(TableId).Int(Recipe).Byte(0).Long(Milliseconds).Long(0);
}

/// <summary>What came of wanting to make something.</summary>
/// <param name="Quantity">How many of those that were asked for are over with, well or not.</param>
public sealed record MakingAnswer(byte Result, int Craft, int Quantity) : IToClient
{
    public const byte Fine = 0, UnknownRecipe = 3, TooFar = 7, NotOnThisTable = 8, BadIngredients = 10, TooEarly = 12, Failed = 13,
        Unknown = 18, CraftsmanAbsent = 19, NotInABag = 20, NotEnoughKamas = 22;

    public void Write(WireWriter writer) => writer.Byte(Result).Int(Craft).Short(Quantity);
}
