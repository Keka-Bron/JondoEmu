using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What a territory keeps its kamas apart for.</summary>
public enum LandFund : byte
{
    Challenges = 0,
    Climate = 1,
    Species = 2,
}

/// <summary>How whoever looks after a territory finds it, by how many of its wishes come true.</summary>
public enum Satisfaction : sbyte
{
    WantsNothing = -1,
    None = 1,
    Some = 2,
    All = 3,
}

/// <summary>What to do with a kind of monsters or of resources in a territory.</summary>
public enum SpeciesAction : byte
{
    ProtectMonsters = 1,
    ProtectResources = 2,
    ForgetMonsters = 3,
    ForgetResources = 4,
    BringMonstersBack = 5,
    BringResourcesBack = 6,
}

/// <summary>How many of a family are wanted.</summary>
public readonly record struct Wish(int Family, int Fewest, int Most);

/// <summary>A challenge that a territory can buy, or has bought.</summary>
/// <param name="Uid">The number to buy it by.</param>
/// <param name="Since">When it was bought; null while it is for sale.</param>
/// <param name="Chosen">Whether it comes up.</param>
public sealed record ChallengeOffer(long Uid, int Challenge, int Price, TimeSpan Lasts, DateTimeOffset? Since = null, bool Chosen = false);

/// <summary>A change of weather that a territory can buy, or has bought.</summary>
public sealed record ClimateOffer(long Uid, int Bonus, int Price, TimeSpan Lasts, DateTimeOffset? Since = null);

/// <summary>Who looks after a territory. What it has nothing to say of is left out.</summary>
/// <param name="Nation">Whose it is; 0 when it is of none, for which the client has a nation too.</param>
/// <param name="Zone">The name of the territory, among the client's texts.</param>
/// <param name="Creature">The number of its creature in the world.</param>
public sealed record ProtectorSheet(int Id, int Nation, int Zone, long Creature)
{
    private const byte MarketTax = 1, ChallengeItem = 1, ClimateItem = 3, OneByOne = 1;

    /// <summary>What the client wraps a challenge and a change of weather for sale in.</summary>
    private const int ChallengePaper = 5055, ClimatePaper = 5071;

    /// <summary>What it takes of what is put in the market; null where nobody rules.</summary>
    public float? Tax { get; init; }

    public Satisfaction? Satisfaction { get; init; }

    public IReadOnlyList<Wish> Monsters { get; init; } = [];
    public IReadOnlyList<Wish> Resources { get; init; } = [];

    public IReadOnlyCollection<int> ProtectedMonsters { get; init; } = [];
    public IReadOnlyCollection<int> ProtectedResources { get; init; } = [];

    /// <summary>Its kamas, and what it keeps apart of them; null for those who have no business with them.</summary>
    public (long Kamas, IReadOnlyDictionary<LandFund, long> Funds)? Wallet { get; init; }

    /// <summary>What it sells to its nation, that goes with the wallet, and what it has sold.</summary>
    public IReadOnlyList<ChallengeOffer> Offers { get; init; } = [];
    public IReadOnlyList<ClimateOffer> Climates { get; init; } = [];

    /// <summary>For when a player comes into its world.</summary>
    internal byte[] Pack()
    {
        WireWriter writer = new WireWriter().Int(Id).Bool(true).Int(Nation).Int(Nation).Int(Zone);
        writer.Bool(true).Int(0).Long(Creature);         // how it looks
        writer.Bool(false);
        return PackRest(writer).ToArray();
    }

    /// <summary>For whoever looks at how it is run.</summary>
    internal byte[] PackManagement() => PackRest(new WireWriter().Int(Id).Bool(false).Bool(false).Bool(false)).ToArray();

    /// <summary>Only its taxes.</summary>
    internal byte[] PackTaxes()
    {
        WireWriter writer = new WireWriter().Int(Id).Raw(new byte[7]);
        WriteTaxes(writer);
        return writer.Raw(new byte[5]).ToArray();
    }

    private WireWriter PackRest(WireWriter writer)
    {
        writer.Bool(true);
        WriteChallenges(writer);
        writer.Bool(Wallet is not null);
        if (Wallet is not null)
            WriteShop(writer);
        writer.Bool(Wallet is not null);
        if (Wallet is var (kamas, funds))
        {
            writer.Int(Money(kamas)).Short(funds.Count);
            foreach (var (fund, amount) in funds)
                writer.Byte((byte)fund).Int(Money(amount));
        }

        writer.Bool(false);                              // what it bets when it fights
        WriteTaxes(writer);
        ClimateOffer[] running = [.. Climates.Where(each => each.Since is not null)];
        writer.Bool(Wallet is not null);
        if (Wallet is not null)
            writer.Short(running.Length);
        foreach (ClimateOffer each in running)
            writer.Long(each.Since!.Value.ToUnixTimeMilliseconds()).Int(each.Bonus);
        writer.Bool(Satisfaction is not null);
        if (Satisfaction is { } satisfaction)
            writer.Byte((sbyte)satisfaction);
        foreach (IReadOnlyList<Wish> wishes in new[] { Monsters, Resources })
        {
            writer.Bool(true).Short(wishes.Count);
            foreach (Wish wish in wishes)
                writer.Int(wish.Family).Int(wish.Fewest).Int(wish.Most);
        }

        writer.Bool(true);
        foreach (IReadOnlyCollection<int> species in new[] { ProtectedMonsters, ProtectedResources })
        {
            writer.Short(species.Count);
            foreach (int family in species)
                writer.Int(family);
        }

        return writer;
    }

    private static int Money(long kamas) => (int)Math.Min(int.MaxValue, kamas);

    private void WriteTaxes(WireWriter writer)
    {
        writer.Bool(Tax is not null);
        if (Tax is { } tax)
            writer.Short(1).Byte(MarketTax).Float(tax);
    }

    /// <summary>The challenges it has bought, and which of them come up; those it always has are in the client.</summary>
    private void WriteChallenges(WireWriter writer)
    {
        ChallengeOffer[] bought = [.. Offers.Where(each => each.Since is not null)], chosen = [.. bought.Where(each => each.Chosen)];
        writer.Short(bought.Length);
        foreach (ChallengeOffer each in bought)
            writer.Int(each.Challenge).Int((int)each.Lasts.TotalSeconds);
        writer.Bool(true).Short(chosen.Length);
        foreach (ChallengeOffer each in chosen)
            writer.Int(each.Challenge);
        writer.Short(0);
        const int otherLists = 3, emptyList = 2 + 1 + 2;
        writer.Raw(new byte[otherLists * emptyList]);
    }

    private void WriteShop(WireWriter writer)
    {
        const int shops = 4;
        void WriteItem(int place, byte kind, int what, TimeSpan lasts, DateTimeOffset? since, long uid, int paper, int price)
        {
            writer.Short(place).Byte(kind).Int(what).Long((long)lasts.TotalMilliseconds).Long(since?.ToUnixTimeMilliseconds() ?? -1);
            new ItemSheet(uid, paper, 1).Write(writer);
            writer.Short(OneByOne).Int(price);
        }

        writer.Long(ShopOf(0)).Short(Offers.Count);
        foreach (var (place, offer) in Offers.Index())
            WriteItem(place, ChallengeItem, offer.Challenge, offer.Lasts, offer.Since, offer.Uid, ChallengePaper, offer.Price);
        writer.Long(ShopOf(1)).Short(Climates.Count);
        foreach (var (place, offer) in Climates.Index())
            WriteItem(place, ClimateItem, offer.Bonus, offer.Lasts, offer.Since, offer.Uid, ClimatePaper, offer.Price);
        for (int empty = 2; empty < shops; empty++)
            writer.Long(ShopOf(empty)).Short(0);
    }

    private long ShopOf(int kind) => ((long)Id << 3) + kind;
}

/// <summary>How a territory is run, for its window.</summary>
/// <param name="Forecast">Null where there is no weather.</param>
public sealed record ProtectorManagement(ProtectorSheet Protector, WeatherForecast? Forecast = null) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] sheet = Protector.PackManagement(), weather = Forecast?.Pack() ?? [];
        writer.Int(Protector.Id).Short(sheet.Length).Raw(sheet).Short(weather.Length).Raw(weather);
    }
}

/// <summary>The taxes of a territory, as they are now.</summary>
public sealed record ProtectorTaxes(ProtectorSheet Protector) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] sheet = Protector.PackTaxes();
        writer.Int(Protector.Id).Short(sheet.Length).Raw(sheet);
    }
}

/// <summary>Some of those who look after the territories of the world the client is in: it passes over any other.</summary>
public sealed record ProtectorList(IReadOnlyList<ProtectorSheet> Protectors) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter list = new WireWriter().Short(Protectors.Count);
        foreach (byte[] sheet in Protectors.Select(each => each.Pack()))
            list.Short(sheet.Length).Raw(sheet);
        writer.Short(list.Length).Raw(list.ToArray());
    }
}

public sealed record ProtectorSatisfaction(int Protector, Satisfaction Satisfaction) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Protector).Byte((sbyte)Satisfaction);
}

/// <summary>What has come of wanting something done with a kind of monsters or of resources.</summary>
public sealed record SpeciesAnswer(int Protector, bool Done, SpeciesAction Action, int Family) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Protector).Bool(Done).Byte((byte)Action).Int(Family);
}

/// <summary>
/// The options of the server that the client goes by, each by its number; those left out are as the client has them.
/// Until it comes several of its windows hide what depends on them, such as the change of character of its menu.
/// </summary>
/// <param name="Characters">How many an account may have: its choice screen has no more places.</param>
public sealed record SystemConfiguration(int Characters) : IToClient
{
    public bool PreviewShop { get; init; }

    /// <summary>How many heroes and companions each player may have with it.</summary>
    public int Heroes { get; init; } = 2;

    private const int CharacterSlots = 16, OwnCompanions = 621, OwnHeroes = 622, OwnOfBoth = 623;

    /// <summary>What the players have to add up in a month for Ogrest to calm down: the client's own number for it.</summary>
    public const int OgrestTarget = 25_000_000;

    private static readonly (int Option, string Value)[] Own =
    [
        (15, "false"),
        (613, OgrestTarget.ToString(System.Globalization.CultureInfo.InvariantCulture)), // ogrest.total.score
        (2006, "true"),     // a character keeps its name
        (2901, "true"),     // those who govern set the taxes; without it the client takes them all to be the same
    ];

    public void Write(WireWriter writer)
    {
        string characters = Characters.ToString(System.Globalization.CultureInfo.InvariantCulture), heroes = Heroes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (int Option, string Value)[] all = [.. Own, (CharacterSlots, characters), (OwnCompanions, heroes), (OwnHeroes, heroes), (OwnOfBoth, heroes)];
        WireWriter options = new WireWriter().Int(all.Length);
        foreach (var (option, value) in all)
            options.Short(option).LongText(option == 15 && PreviewShop ? "true" : value);
        writer.Block(options.ToArray());
    }
}
