using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What a haven world is to those who look for one: whose it is, what it has stored and who may go in.</summary>
/// <param name="Open">Whether it can be gone into at all.</param>
/// <param name="GuildOnly">Whether only its guild goes in.</param>
public sealed record HavenWorldSheet(long Guild, long Blazon, string Name, int Resources, bool Open, bool GuildOnly)
{
    public void Write(WireWriter writer) => writer.Long(Guild).Long(Blazon).LongText(Name).Int(Resources).Bool(Open).Bool(GuildOnly);
}

/// <summary>A building of a haven world.</summary>
/// <param name="Kind">Its row in the client's table, which changes as it is built and raised.</param>
/// <param name="Skin">The item its front is made with; 0 for its own.</param>
/// <param name="Since">When it began to be as it is, in milliseconds.</param>
public sealed record HavenBuildingSheet(long Uid, int Kind, int Skin, long Since, int X, int Y)
{
    /// <summary>As the client has it in the world.</summary>
    public void WritePlaced(WireWriter writer) => writer.Long(Uid).Short(Kind).Int(Skin).Short(X).Short(Y);

    /// <summary>As the client has it on its paper.</summary>
    public void WriteWhole(WireWriter writer) => writer.Short(Kind).Long(Uid).Int(Skin).Moment(Since).Short(X).Short(Y).Int(0);   // and nothing put in it
}

/// <summary>A square of 18 by 18 cells of a haven world and the ground of each quarter of it: the upper two, and the lower two.</summary>
public sealed record HavenPlot(int X, int Y, int UpperLeft, int UpperRight, int LowerLeft, int LowerRight) : IToClient
{
    public void Write(WireWriter writer) => writer.Short(X).Short(Y).Short(UpperLeft).Short(UpperRight).Short(LowerLeft).Short(LowerRight);
}

/// <summary>All there is in a haven world.</summary>
public sealed record HavenWorldPaper(HavenWorldSheet World, IReadOnlyList<HavenBuildingSheet> Buildings, IReadOnlyList<HavenPlot> Plots)
{
    /// <summary>What the client reads as none.</summary>
    private const long Nobody = 0;

    public static void Write(WireWriter writer, HavenWorldPaper? paper)
    {
        if (paper is null)
        {
            writer.Long(Nobody);
            return;
        }

        paper.World.Write(writer);
        writer.Int(paper.Buildings.Count);
        foreach (HavenBuildingSheet building in paper.Buildings)
            building.WriteWhole(writer);
        writer.Int(paper.Plots.Count);
        foreach (HavenPlot plot in paper.Plots)
            plot.Write(writer);
    }
}

/// <summary>A page of the haven worlds there are, for whoever is at an entrance.</summary>
/// <param name="Pages">How many there are.</param>
public sealed record HavenWorldList(int Pages, IReadOnlyList<HavenWorldSheet> Worlds) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Pages).Int(Worlds.Count);
        foreach (HavenWorldSheet world in Worlds)
            world.Write(writer);
    }
}

/// <summary>The client is about to go into a haven world and has to make its ground first.</summary>
public sealed record HavenWorldComing(HavenWorldPaper Paper) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter plots = new(), buildings = new();
        foreach (HavenPlot plot in Paper.Plots)
            plot.Write(plots);
        foreach (HavenBuildingSheet building in Paper.Buildings)
            building.WritePlaced(buildings);
        writer.Short(plots.Length).Raw(plots.ToArray()).Short(buildings.Length).Raw(buildings.ToArray());
        writer.Short(0);                                 // those of its creatures that nobody may fight
        Paper.World.Write(writer);
    }
}

/// <summary>What a haven world is like, for whoever asks; null when the guild has none.</summary>
public sealed record HavenWorldInformation(HavenWorldPaper? Paper) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(Paper is not null);
        if (Paper is not null)
            HavenWorldPaper.Write(writer, Paper);
    }
}

public enum HavenEntry
{
    NotOfTheGuild = 1,
    Unknown = 2,
}

/// <summary>Why somebody cannot go into a haven world.</summary>
public sealed record HavenWorldClosed(HavenEntry Why) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte((int)Why);
}

/// <summary>What the client is told of a change of a haven world, by its own numbers.</summary>
public enum HavenProblem
{
    None = 0,
    Nothing = 1,
    NoWorld = 3,
    NoRight = 9,
    WrongGuild = 10,
    NoWorkers = 12,
    NoMoney = 13,
    NoBuildings = 14,
    NoResources = 15,
    UnknownKind = 16,
    UnknownBuilding = 17,
    CannotBeDestroyed = 18,
    NoRoom = 19,
    CannotBeRaised = 20,
    NotFinished = 21,
    WrongItem = 22,
    NoItem = 23,
    SomebodyThere = 30,
    SomethingThere = 31,
    UnknownPlot = 32,
    PlotTaken = 33,
    TooMany = 37,
}

/// <summary>Lets somebody begin to manage a haven world, or look at one of its buildings; with no paper it may not.</summary>
public sealed record HavenManaged(HavenProblem Problem, HavenWorldPaper? Paper) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int((int)Problem);
        HavenWorldPaper.Write(writer, Paper);
    }
}

public enum HavenAct : byte
{
    AddPlot = 1,
    ChangeGround = 2,
    Build = 3,
    Destroy = 4,
    Raise = 5,
    Dress = 6,
    Move = 10,
}

/// <summary>Something to change in a haven world. The client wants it back as it was, with what it did not know.</summary>
/// <param name="Number">Of the change, for the client.</param>
public sealed record HavenChange(HavenAct Act, long Number, bool ByStaff, long Player, long Mark)
{
    /// <summary>The building it is about, and when it has begun to be as it is now.</summary>
    public long Uid { get; init; }
    public long Since { get; init; }

    /// <summary>What to put: a kind of building, a ground or the item of a front.</summary>
    public int Kind { get; init; }

    /// <summary>The ground there was.</summary>
    public int Before { get; init; }

    /// <summary>A cell, a quarter or a square, as each change counts.</summary>
    public int X { get; init; }
    public int Y { get; init; }

    /// <summary>All the changes of a request; it ends at the first that is of no known sort, whose size nobody knows.</summary>
    public static IReadOnlyList<HavenChange> ReadAll(WireReader body)
    {
        body.Long();                                     // who asks, which is known
        List<HavenChange> all = [];
        while (body.Left > 0 && (HavenAct)body.Byte() is var act && Enum.IsDefined(act))
            all.Add(Read(act, body));
        return all;
    }

    public static HavenChange Read(HavenAct act, WireReader body)
    {
        var change = new HavenChange(act, body.Long(), body.Bool(), body.Long(), body.Long());
        return act switch
        {
            HavenAct.AddPlot => change with { X = body.Short(), Y = body.Short() },
            HavenAct.ChangeGround => change with { X = body.Short(), Y = body.Short(), Kind = body.Short(), Before = body.Short() },
            HavenAct.Build => change with { Uid = body.Long(), Since = body.Moment(), Kind = body.Short(), X = body.Short(), Y = body.Short() },
            HavenAct.Destroy => change with { Uid = body.Long() },
            HavenAct.Raise => change with { Uid = body.Long(), Since = body.Moment(), Kind = body.Short() },
            HavenAct.Dress => change with { Uid = body.Long(), Kind = body.Int() },
            _ => change with { Uid = body.Long(), X = body.Short(), Y = body.Short() },
        };
    }

    public void Write(WireWriter writer)
    {
        writer.Byte((int)Act).Long(Number).Bool(ByStaff).Long(Player).Long(Mark);
        _ = Act switch
        {
            HavenAct.AddPlot => writer.Short(X).Short(Y),
            HavenAct.ChangeGround => writer.Short(X).Short(Y).Short(Kind).Short(Before),
            HavenAct.Build => writer.Long(Uid).Moment(Since).Short(Kind).Short(X).Short(Y),
            HavenAct.Destroy => writer.Long(Uid),
            HavenAct.Raise => writer.Long(Uid).Moment(Since).Short(Kind),
            HavenAct.Dress => writer.Long(Uid).Int(Kind),
            _ => writer.Long(Uid).Short(X).Short(Y),
        };
    }
}

/// <summary>What has come of a change that somebody asked for.</summary>
public sealed record HavenChanged(HavenChange Change, HavenProblem Problem) : IToClient
{
    public void Write(WireWriter writer)
    {
        Change.Write(writer);
        writer.Int((int)Problem);
    }
}

/// <summary>A building is there now for those who are in the world.</summary>
public sealed record HavenBuilt(HavenBuildingSheet Building) : IToClient
{
    public void Write(WireWriter writer) => Building.WritePlaced(writer);
}

/// <summary>A building has another front.</summary>
public sealed record HavenBuildingDressed(long Uid, int Skin) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Uid).Int(Skin);
}

public sealed record HavenBuildingGone(long Uid) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Uid);
}

/// <summary>How much a haven world has stored now.</summary>
public sealed record HavenResources(long Guild, int Resources) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Guild).Int(Resources);
}

/// <summary>Opens what turns items into resources, or tells it how much there is.</summary>
public sealed record HavenCollector(int Resources) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Resources);
}

/// <summary>The guild hears that a building begins to be built.</summary>
public sealed record HavenBuildingBegun(int Kind) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Kind);
}

/// <summary>The guild hears that a building is finished.</summary>
public sealed record HavenBuildingFinished(int From, int To) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(From).Int(To);
}

/// <summary>The guild hears that a building has been destroyed.</summary>
public sealed record HavenBuildingDestroyed(int Kind) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Kind);
}

/// <summary>Looks for haven worlds.</summary>
/// <param name="Name">What the name of the guild has in it.</param>
/// <param name="Page">From 1.</param>
/// <param name="WithClosed">Whether those nobody can go into count too.</param>
/// <param name="WithGuildOnly">Whether those of only their guild do.</param>
public sealed record HavenWorldListRequest(string Name, int Page, bool WithClosed, bool WithGuildOnly)
{
    public static HavenWorldListRequest Read(WireReader body) => new(body.LongText(), body.Int(), body.Bool(), body.Bool());
}

/// <summary>Items to turn into resources, by their numbers.</summary>
public sealed record HavenCollectRequest(IReadOnlyList<(long Uid, int Quantity)> Items)
{
    public static HavenCollectRequest Read(WireReader body)
    {
        body.Long();                                     // the collector, of which there is one
        List<(long, int)> items = [];
        while (body.Left > 0)
            items.Add((body.Long(), body.Short()));
        return new(items);
    }
}
