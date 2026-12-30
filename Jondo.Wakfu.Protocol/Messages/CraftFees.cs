using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What somebody asks for making one thing of a bracket of levels: equipment, and everything else.</summary>
public readonly record struct CraftFee(int Equipment, int Other);

/// <summary>What the owner of a haven bag asks of those who come to have things made at its tables (the client's ProtoCraftFees).</summary>
/// <param name="Brackets">By the number of the bracket: 1 is up to level 20, 2 up to 35, and then each 15 levels up to 245.</param>
/// <param name="Recipes">Those that have a price of their own.</param>
/// <param name="FreeForGuild">Its guild pays nothing.</param>
/// <param name="FromBelow">A bracket with no price has that of the nearest one below that has.</param>
public sealed record CraftFees(IReadOnlyDictionary<int, CraftFee> Brackets, IReadOnlyDictionary<int, int> Recipes, bool FreeForGuild, bool FromBelow)
{
    /// <summary>Of who has not said anything.</summary>
    public static readonly CraftFees None = new(new Dictionary<int, CraftFee>(), new Dictionary<int, int>(), true, false);

    public const int Brackets20To245 = 16;
    private const int FirstTop = 20, Each = 15;

    /// <summary>The most that can be asked for (eXv.Sn).</summary>
    public const int Most = 2_000_000_000;

    public static int BracketOf(int level) => level <= FirstTop ? 1 : Math.Min(Brackets20To245, 1 + (level - FirstTop + Each - 1) / Each);

    /// <summary>What one thing costs, as the client reckons it (eXv.a).</summary>
    public int For(int recipe, int level, bool equipment, bool sameGuild)
    {
        if (sameGuild && FreeForGuild)
            return 0;
        if (Recipes.TryGetValue(recipe, out int own))
            return own;
        int bracket = BracketOf(level);
        while (FromBelow && bracket > 1 && !Brackets.ContainsKey(bracket))
            bracket--;
        CraftFee fee = Brackets.GetValueOrDefault(bracket);
        return equipment ? fee.Equipment : fee.Other;
    }

    /// <summary>The third is called "free for the guild" in the client's own form, and means that it is not (dbj.b, eXv.a).</summary>
    public byte[] Pack()
    {
        var all = new ProtoWriter();
        foreach (var (bracket, fee) in Brackets.OrderBy(each => each.Key))
            all.Message(1, new ProtoWriter().Number(1, bracket).Message(2, new ProtoWriter().Number(1, fee.Equipment).Number(2, fee.Other)));
        foreach (var (recipe, fee) in Recipes.OrderBy(each => each.Key))
            all.Message(2, new ProtoWriter().Number(1, recipe).Number(2, fee));
        return all.Flag(3, !FreeForGuild).Flag(4, FromBelow).ToArray();
    }

    /// <summary>Those that nobody could ask for are left out.</summary>
    public static CraftFees Read(byte[] bytes)
    {
        var all = new ProtoReader(bytes);
        static bool Fine(long? fee) => (fee ?? 0) is >= 0 and <= Most;
        Dictionary<int, CraftFee> brackets = [];
        foreach (ProtoReader each in all.Messages(1))
            if (each.Number(1) is >= 1 and <= Brackets20To245 and var bracket && each.Messages(2).FirstOrDefault() is { } fee && Fine(fee.Number(1)) && Fine(fee.Number(2)))
                brackets[(int)bracket] = new CraftFee((int)(fee.Number(1) ?? 0), (int)(fee.Number(2) ?? 0));
        Dictionary<int, int> recipes = [];
        foreach (ProtoReader each in all.Messages(2))
            if (each.Number(1) is > 0 and <= int.MaxValue and var recipe && Fine(each.Number(2)))
                recipes[(int)recipe] = (int)(each.Number(2) ?? 0);
        return new CraftFees(brackets, recipes, (all.Number(3) ?? 0) == 0, all.Number(4) is not 0 and not null);
    }
}

/// <summary>The player has shut the window of what it asks for its work, and this is how it leaves it.</summary>
public sealed record CraftFeesRequest(CraftFees Fees)
{
    public static CraftFeesRequest Read(WireReader body) => new(CraftFees.Read(body.Raw(body.Int()).ToArray()));
}

/// <summary>Whose bag the player is in has changed what it asks for: the client shuts its table and says so.</summary>
/// <param name="Owner">The character it is of: the client looks for its bag by it, though for what it can make by its account.</param>
public sealed record CraftFeesNow(long Owner, CraftFees Fees) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] fees = Fees.Pack();
        writer.Long(Owner).Int(fees.Length).Raw(fees);
    }
}

/// <summary>What whose bag the player is in can make, and what it asks for that.</summary>
/// <param name="Levels">Its level in each craft.</param>
/// <param name="Recipes">The recipes it has learnt, by the craft.</param>
public sealed record CraftsmanHere(long Account, IReadOnlyDictionary<int, int> Levels, ILookup<int, int> Recipes, CraftFees Fees) : IToClient
{
    public void Write(WireWriter writer)
    {
        var all = new ProtoWriter();
        foreach (var (craft, level) in Levels)
        {
            ProtoWriter one = new ProtoWriter().Number(1, level);
            foreach (int recipe in Recipes[craft])
                one.Message(2, new ProtoWriter().Number(1, recipe));
            all.Message(1, new ProtoWriter().Number(1, craft).Message(2, one));
        }

        byte[] bytes = all.Bytes(2, Fees.Pack()).ToArray();
        writer.Long(Account).Int(bytes.Length).Raw(bytes);
    }
}

/// <summary>The player has made something, well or not, for whoever has come to its table.</summary>
public sealed record MadeForAnother(int Craft, int Recipe, bool Well, short Times, string For) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Craft).Int(Recipe).Bool(Well).Short(Times).ShortText(For);
}

/// <summary>The player wants something made at the table of somebody else, and what its client says that each costs.</summary>
public sealed record PaidMakeRequest(long TableId, int Recipe, long Fee, int Times)
{
    public static PaidMakeRequest Read(WireReader body) => new(body.Long(), body.Int(), body.Long(), body.Int());
}
