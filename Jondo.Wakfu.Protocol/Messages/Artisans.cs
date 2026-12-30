using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Whether somebody works for others in a craft, and the least level of what it makes for them.</summary>
public readonly record struct ArtisanRule(bool Works, int FromLevel);

/// <summary>Who can make something: the ones of a page of the book, from <paramref name="From"/> on.</summary>
public readonly record struct ArtisansRequest(int Craft, short Level, int Recipe, int From)
{
    public static ArtisansRequest Read(WireReader body) => new(body.Int(), body.Short(), body.Int(), body.Int());
}

/// <summary>One who works for others.</summary>
public sealed record Artisan(string Name, SpokenLanguages Spoken, int Level, bool SameGuild, bool ItsMe)
{
    /// <summary>What it asks for its work.</summary>
    public CraftFees Fees { get; init; } = CraftFees.None;
}

/// <summary>A page of the book of the artisans.</summary>
public sealed record Artisans(int From, int Pages, IReadOnlyList<Artisan> Listed) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(From).Int(Listed.Count).Int(Pages).Int(Listed.Count);
        foreach (Artisan one in Listed)
        {
            byte[] fees = one.Fees.Pack();
            writer.Text(one.Name).Int(one.Spoken.Community).Byte(one.Spoken.Languages).Short(one.Level)
                .Short(fees.Length).Raw(fees)
                .Bool(one.SameGuild).Bool(one.ItsMe);
        }
    }
}

/// <summary>The player puts itself in the book, or takes itself out of it.</summary>
public readonly record struct ArtisanRequest(long CharacterId, bool Works)
{
    public static ArtisanRequest Read(WireReader body) => new(body.Long(), body.Bool());
}

/// <summary>What the player has changed of its rules, by the craft.</summary>
public sealed record ArtisanRulesRequest(long CharacterId, IReadOnlyList<(int Craft, int? FromLevel, bool? Works)> Rules)
{
    private const byte Level = 1, Works = 2, Both = 3;

    public static ArtisanRulesRequest Read(WireReader body)
    {
        long character = body.Long();
        List<(int, int?, bool?)> rules = [];
        while (body.Left > 0)
        {
            int craft = body.Int();
            byte what = body.Byte();
            int? level = what is Level or Both ? body.Int() : null;
            rules.Add((craft, level, what is Works or Both ? body.Bool() : null));
        }

        return new(character, rules);
    }
}
