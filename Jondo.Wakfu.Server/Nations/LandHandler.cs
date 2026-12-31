using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>
/// The territories as the nations that hold them run them: what they take in the market and what they do with it. All
/// the citizens who are in one may look; each thing is for whoever governs, its deputy and one of its ministers.
/// </summary>
public sealed class LandHandler(IWakfuLands store, NationHandler nations, ItemHandler items, Population population, WorldStates states, TimeProvider clock, Action<string> log)
{
    private const long Leaders = Minister.Governor | Minister.Deputy, Money = Leaders | 1 << 6, Challenges = Leaders | 1 << 7, Weather = Leaders | 1 << 5, Species = Leaders | 1 << 10;

    /// <summary>Ours: how long a challenge is bought for, what it costs by the level it is from, and how many a territory can choose from.</summary>
    private static readonly TimeSpan Bought = TimeSpan.FromDays(7);
    private const int BasePrice = 1000, PricePerLevel = 50, MostOffers = 3;

    /// <summary>Ours: what the client means by 1 when it says how long a change of weather lasts.</summary>
    private static readonly TimeSpan ClimateUnit = TimeSpan.FromDays(1);

    /// <summary>What the numbers of the changes of weather begin at in the shops, far from those of the challenges.</summary>
    private const int ClimateUids = 1_000_000;

    /// <summary>The client takes for gone what there is less than this of, for as many as there may be.</summary>
    private const float Gone = 0.05f;

    /// <summary>What the client wants of a citizen for it to have something of how its territories are.</summary>
    private const int ToEnjoy = 10;

    /// <summary>The states of a territory that has all it wishes, some of it and nothing, with the rows of the client's table of effects that put them.</summary>
    private static readonly Dictionary<Satisfaction, (int State, int PutBy)> _moods = new()
    {
        [Satisfaction.All] = (1916, 144984), [Satisfaction.Some] = (1915, 144985), [Satisfaction.None] = (1917, 252634),
    };

    private readonly Lock _gate = new();
    private readonly Dictionary<int, Land> _lands = [];
    private Territories? _territories;
    private Func<Protector, Ecosystem>? _living;
    private IReadOnlyList<Challenge> _unlisted = [];
    private IReadOnlyDictionary<int, (IReadOnlyList<SpeciesCare> Monsters, IReadOnlyList<SpeciesCare> Resources)> _cares =
        new Dictionary<int, (IReadOnlyList<SpeciesCare>, IReadOnlyList<SpeciesCare>)>();

    private IReadOnlyDictionary<int, ClimateBonus> _bonuses = new Dictionary<int, ClimateBonus>();
    private IReadOnlyDictionary<int, IReadOnlyList<int>> _climates = new Dictionary<int, IReadOnlyList<int>>();

    /// <summary>The weather that comes to a territory, by who looks after it.</summary>
    public Func<int, WeatherForecast?> ForecastOf { get; init; } = _ => null;

    public Func<WakfuConnection, bool> IsFighting { get; init; } = _ => false;

    /// <summary>Who looks after the territories of a world, as creatures in it.</summary>
    public Func<long, IReadOnlyList<ProtectorSheet>> ProtectorsIn { get; init; } = _ => [];

    /// <param name="living">What lives and grows in the territory of somebody.</param>
    /// <param name="unlisted">The challenges that no territory has of its own: ours, those are what they can buy.</param>
    public void UseClient(string folder, Territories territories, Func<Protector, Ecosystem> living, IReadOnlyList<Challenge> unlisted)
    {
        (_territories, _living, _unlisted, _cares) = (territories, living, unlisted, SpeciesCare.All(folder));
        (_bonuses, _climates) = (ClimateBonus.All(folder), ClimateBonus.Lists(folder));
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["ProtectorManagementRequest"] = (client, body) => Here(client, body.Int()) is { } protector ? ShowAsync(client, protector) : Task.CompletedTask;
        handlers["ProtectorTaxesRequest"] = SetTaxesAsync;
        handlers["ProtectorBudgetRequest"] = (client, body) =>
        {
            var (id, amount, fund) = (body.Int(), body.Int(), (LandFund)body.Byte());
            return RunAsync(client, id, Money, land => amount > 0 && land.Kamas >= amount && land.Funds.TryGetValue(fund, out long had)
                ? land with { Kamas = land.Kamas - amount, Funds = land.Funds.SetItem(fund, had + amount) } : null);
        };
        handlers["ProtectorTransferRequest"] = (client, body) => TransferAsync(client, body.Int(), body.Int(), body.Int());
        handlers["ProtectorPurchaseRequest"] = (client, body) =>
        {
            int id = body.Int();
            body.Long();                                 // in which of its shops
            return BuyAsync(client, id, body.Long());
        };
        handlers["ProtectorChallengeRequest"] = (client, body) =>
        {
            var (id, challenge, chosen) = (body.Int(), body.Int(), body.Bool());
            return RunAsync(client, id, Challenges, land => land.Challenges.Find(each => each.Id == challenge) is { } one ? land with { Challenges = land.Challenges.Replace(one, one with { Chosen = chosen }) } : null);
        };
        handlers["SpeciesRequest"] = (client, body) => CareAsync(client, body.Int(), (SpeciesAction)body.Byte(), body.Int());
        handlers["ProtectorTaxesNowRequest"] = (client, body) => nations.ProtectorOf(body.Int()) is { Nation: not 0 } protector ? client.SendAsync(new ProtectorTaxes(SheetOf(protector))) : Task.CompletedTask;
        // The map asks as it opens and every half a minute while it is open (dbr and ddC). The one message that has it drawn again is that of
        // those who look after the territories (ckZ, bNj.egz), whose nations colour it.
        handlers["MapRefreshRequest"] = async (client, _) =>
        {
            if (client.Character is { Place.World: var world } && SheetsIn(world) is { Count: > 0 } sheets)
                await client.SendAsync(new ProtectorList(sheets));
        };
        handlers["ProtectorInformationRequest"] = (client, body) => TellAsync([client], body.Int());
    }

    private Land Of(int protector)
    {
        lock (_gate)
        {
            if (!_lands.TryGetValue(protector, out Land? land))
                _lands[protector] = land = store.Find(protector) ?? new Land(protector) { Kamas = nations.ProtectorOf(protector)?.Kamas ?? 0 };
            DateTimeOffset now = clock.GetUtcNow();
            if (land.Climate is { } climate && climate.Since + LastsOf(climate.Id) <= now)
                _lands[protector] = land = land with { Climate = null };
            return land.Challenges.Any(each => each.Since + Bought <= now) ? _lands[protector] = land with { Challenges = land.Challenges.RemoveAll(each => each.Since + Bought <= now) } : land;
        }
    }

    private TimeSpan LastsOf(int climate) => ClimateUnit * (_bonuses.GetValueOrDefault(climate)?.Lasts ?? 0);

    /// <summary>What a territory has changed of its weather, from when and until when.</summary>
    public (ClimateBonus Bonus, DateTimeOffset Since, DateTimeOffset Until)? ChangeOf(int protector) =>
        Of(protector).Climate is { } climate && _bonuses.TryGetValue(climate.Id, out ClimateBonus? bonus) ? (bonus, climate.Since, climate.Since + LastsOf(climate.Id)) : null;

    /// <param name="change">Gives null for what cannot be done.</param>
    private bool Change(int protector, Func<Land, Land?> change)
    {
        lock (_gate)
        {
            if (change(Of(protector)) is not { } land)
                return false;
            store.Save(_lands[protector] = land);
            return true;
        }
    }

    /// <summary>Who looks after the territory a player is in, when it is the one it says and of its nation.</summary>
    private Protector? Here(WakfuConnection client, int id) =>
        client.Character is { Nation: not 0 and var nation, Place: var place } && _territories?.KeeperAt(place)?.Id == id && nations.ProtectorOf(id) is { } protector && protector.Nation == nation ? protector : null;

    private IEnumerable<WakfuConnection> In(int protector) => population.Everybody().Where(client => client.Character is { Place: var place } && _territories?.KeeperAt(place)?.Id == protector);

    /// <summary>What anybody may know of a territory.</summary>
    private ProtectorSheet Complete(ProtectorSheet sheet, Protector protector)
    {
        Land land = Of(protector.Id);
        static Wish[] Wishes(IEnumerable<Wanted> wanted) => [.. wanted.Select(each => new Wish(each.Family, each.Fewest, each.Most))];
        return sheet with
        {
            Tax = protector.Nation == 0 ? null : land.Tax, Satisfaction = MoodOf(protector, land), Monsters = Wishes(protector.Monsters), Resources = Wishes(protector.Resources),
            ProtectedMonsters = land.Monsters, ProtectedResources = land.Resources, Offers = [.. OffersOf(protector, land).Where(each => each.Since is not null)],
        };
    }

    private ProtectorSheet SheetOf(Protector protector) => Complete(new ProtectorSheet(protector.Id, protector.Nation, protector.Zone, 0), protector);

    /// <summary>Those who look after the territories of a world, with how each one is.</summary>
    public IReadOnlyList<ProtectorSheet> SheetsIn(long world) =>
        [.. ProtectorsIn(world).Select(sheet => nations.ProtectorOf(sheet.Id) is { } protector ? Complete(sheet with { Nation = protector.Nation }, protector) : sheet)];

    /// <summary>What a nation sees of a territory of its own among the others.</summary>
    public HeldTerritory HoldingOf(Protector protector)
    {
        Land land = Of(protector.Id);
        int wishes = protector.Monsters.Count + protector.Resources.Count;
        return new HeldTerritory(protector.Id, protector.Nation, protector.Zone, land.Kamas, land.Tax, land.Granted ?? wishes, wishes);
    }

    private Task ShowAsync(WakfuConnection client, Protector protector)
    {
        Land land = Of(protector.Id);
        return client.SendAsync(new ProtectorManagement(SheetOf(protector) with { Wallet = (land.Kamas, land.Funds), Offers = OffersOf(protector, land), Climates = ClimatesOf(protector, land) }, ForecastOf(protector.Id)));
    }

    private async Task TellAsync(IEnumerable<WakfuConnection> clients, int protector)
    {
        foreach (WakfuConnection client in clients.ToList())
            if (client.Character is { Place: var place } && SheetsIn(place.World).FirstOrDefault(each => each.Id == protector) is { } sheet)
                await Population.TellAsync([(client, new ProtectorList([sheet]))]);
    }

    /// <summary>Whether somebody may see to something of a territory, where it is.</summary>
    private bool May(WakfuConnection client, long ranks) => client.Character is { } character && (nations.RankOf(character) & ranks) != 0;

    /// <summary>Somebody changes something of the territory it is in. Its client has done it already by itself, so it is told how it is in any case.</summary>
    private async Task<bool> RunAsync(WakfuConnection client, int id, long ranks, Func<Land, Land?> change)
    {
        if (Here(client, id) is not { } protector)
            return false;
        bool done = May(client, ranks) && Change(id, change);
        log($"character {client.Character?.Id} changes territory {id}: {(done ? Of(id) : "no")}");
        await ShowAsync(client, protector);
        return done;
    }

    private async Task SetTaxesAsync(WakfuConnection client, WireReader body)
    {
        const byte market = 1;
        int id = body.Int();
        float? tax = null;
        for (int left = body.Short(); left > 0; left--)
            if (body.Byte() is var kind && body.Float() is var value && kind == market)
                tax = value;
        if (!await RunAsync(client, id, Money, land => tax is >= Land.LeastTax and <= Land.MostTax ? land with { Tax = tax.Value } : null))
            return;
        await TellTaxesAsync(id);
    }

    /// <summary>Tells whoever is in a territory what it takes, for its client to know what it has to pay.</summary>
    public async Task TellTaxesAsync(int id)
    {
        if (nations.ProtectorOf(id) is { Nation: not 0 } protector)
            await Population.TellAsync(In(id).Select(each => (each, (IToClient)new ProtectorTaxes(SheetOf(protector)))));
    }

    /// <summary>Kamas go from the territory somebody is in to another of its nation.</summary>
    private async Task TransferAsync(WakfuConnection client, int from, int to, int amount)
    {
        if (Here(client, from) is not { } protector)
            return;
        lock (_gate)
        {
            Land giver = Of(from), taker = Of(to);
            if (May(client, Money) && from != to && nations.ProtectorOf(to)?.Nation == protector.Nation && amount > 0 && giver.Kamas >= amount && taker.Kamas + amount <= Land.MostKamas)
            {
                (giver, taker) = (giver with { Kamas = giver.Kamas - amount }, taker with { Kamas = taker.Kamas + amount });
                store.Save(giver, taker);
                (_lands[from], _lands[to]) = (giver, taker);
                log($"character {client.Character?.Id} moves {amount} kamas from territory {from} to {to}");
            }
        }

        await ShowAsync(client, protector);
    }

    private IReadOnlyList<ChallengeOffer> OffersOf(Protector protector, Land land)
    {
        ChallengeOffer Offer(Challenge challenge, BoughtChallenge? bought) =>
            new(((long)protector.Id << 32) + Math.Abs(challenge.Id), challenge.Id, BasePrice + challenge.MinLevel * PricePerLevel, Bought, bought?.Since, bought?.Chosen ?? false);
        int most = _territories?.All.Any(each => each.Protector.Id == protector.Id) == true ? _territories.LandOf(protector).MaxLevel : 0;
        return
        [
            .. land.Challenges.Select(each => _unlisted.FirstOrDefault(one => one.Id == each.Id) is { } challenge ? Offer(challenge, each) : null).OfType<ChallengeOffer>(),
            .. _unlisted.Where(each => each.MinLevel <= most).OrderByDescending(each => each.MinLevel).Take(MostOffers).Where(each => land.Challenges.All(bought => bought.Id != each.Id)).Select(each => Offer(each, null)),
        ];
    }

    private IReadOnlyList<ClimateOffer> ClimatesOf(Protector protector, Land land) =>
    [
        .. (_climates.GetValueOrDefault(protector.Climates) ?? []).Select(id => _bonuses.GetValueOrDefault(id)).OfType<ClimateBonus>().Select(each =>
            new ClimateOffer(((long)protector.Id << 32) + ClimateUids + each.Id, each.Id, each.Price, LastsOf(each.Id), land.Climate?.Id == each.Id ? land.Climate.Since : null)),
    ];

    private async Task BuyAsync(WakfuConnection client, int id, long uid)
    {
        if (nations.ProtectorOf(id) is not { } protector)
            return;
        bool weather = (int)uid >= ClimateUids;
        long price = 0;
        bool bought = weather
            ? await RunAsync(client, id, Weather, land => ClimatesOf(protector, land).FirstOrDefault(each => each.Uid == uid && each.Since is null) is { } offer
                && land.Spend(LandFund.Climate, price = offer.Price) is { } left ? left with { Climate = new BoughtClimate(offer.Bonus, clock.GetUtcNow()) } : null)
            : await RunAsync(client, id, Challenges, land => OffersOf(protector, land).FirstOrDefault(each => each.Uid == uid && each.Since is null) is { } offer
                && land.Spend(LandFund.Challenges, price = offer.Price) is { } left ? left with { Challenges = left.Challenges.Add(new BoughtChallenge(offer.Challenge, clock.GetUtcNow(), Chosen: true)) } : null);
        if (bought)
            nations.Book(protector.Nation, weather ? NationAccount.Climate : NationAccount.Challenges, price);
    }

    /// <summary>The challenges a territory has bought that come up in it.</summary>
    public IReadOnlyList<int> ComingUp(int protector) => [.. Of(protector).Challenges.Where(each => each.Chosen).Select(each => each.Id)];

    /// <summary>Has a family of monsters or a kind of resources protected, or not any more, or brings it back with some seeds.</summary>
    private async Task CareAsync(WakfuConnection client, int id, SpeciesAction action, int family)
    {
        if (Here(client, id) is not { } protector)
            return;
        bool ofMonsters = action is SpeciesAction.ProtectMonsters or SpeciesAction.ForgetMonsters or SpeciesAction.BringMonstersBack;
        var (monsters, resources) = _cares.GetValueOrDefault(id, ([], []));
        SpeciesCare? care = (ofMonsters ? monsters : resources).FirstOrDefault(each => each.Family == family);
        bool done = care is not null && May(client, Species) && action switch
        {
            SpeciesAction.ProtectMonsters => Change(id, land => land.Monsters.Contains(family) ? null : land.Spend(LandFund.Species, care.Protection) is { } left ? left with { Monsters = left.Monsters.Add(family) } : null),
            SpeciesAction.ProtectResources => Change(id, land => land.Resources.Contains(family) ? null : land.Spend(LandFund.Species, care.Protection) is { } left ? left with { Resources = left.Resources.Add(family) } : null),
            SpeciesAction.ForgetMonsters => Change(id, land => land.Monsters.Contains(family) ? land with { Monsters = land.Monsters.Remove(family) } : null),
            SpeciesAction.ForgetResources => Change(id, land => land.Resources.Contains(family) ? land with { Resources = land.Resources.Remove(family) } : null),
            SpeciesAction.BringMonstersBack or SpeciesAction.BringResourcesBack => IsGone(protector, ofMonsters, family) && await BringBackAsync(client, id, care),
            _ => false,
        };
        log($"character {client.Character?.Id}, territory {id}: {action} {family}, {done}");
        if (done)
            nations.Book(protector.Nation, NationAccount.Species, action switch
            {
                SpeciesAction.ProtectMonsters or SpeciesAction.ProtectResources => care!.Protection,
                SpeciesAction.BringMonstersBack or SpeciesAction.BringResourcesBack => care!.Return,
                _ => 0,
            });
        await client.SendAsync(new SpeciesAnswer(id, done, action, family));
        if (done && action is SpeciesAction.ProtectMonsters or SpeciesAction.ProtectResources)
            await TellAsync(In(id).Where(each => each != client), id);       // the others forget one when they come back: the client only adds them
    }

    private bool IsGone(Protector protector, bool ofMonsters, int family)
    {
        if (_living?.Invoke(protector) is not { } living)
            return false;
        int count = (ofMonsters ? living.Monsters : living.Resources).GetValueOrDefault(family);
        int most = (ofMonsters ? protector.Monsters : protector.Resources).FirstOrDefault(each => each.Family == family).Most;
        return most == 0 ? count == 0 : count < most * Gone;
    }

    private async Task<bool> BringBackAsync(WakfuConnection client, int id, SpeciesCare care)
    {
        if (!Change(id, land => land.Spend(LandFund.Species, care.Return)))
            return false;
        if (await items.GiveAsync(client, care.Seed, care.Seeds) > 0)
            return true;
        Change(id, land => land with { Funds = land.Funds.SetItem(LandFund.Species, land.Funds[LandFund.Species] + care.Return) });      // it has no room for them
        return false;
    }

    /// <summary>What is taken in a place of some kamas; null in a world that nobody looks after.</summary>
    public long? TaxOn(Place place, long kamas)
    {
        if (_territories is not { } territories || !territories.Worlds.Contains(place.World))
            return null;
        return HolderAt(place) is { } protector ? (long)Math.Floor(kamas * (double)Of(protector.Id).Tax + 0.5) : 0;
    }

    /// <summary>A tax has been paid somewhere: it goes to who looks after the place.</summary>
    public void Collect(Place place, long tax)
    {
        if (tax > 0 && HolderAt(place) is { } protector)
        {
            Change(protector.Id, land => land with { Kamas = Math.Min(Land.MostKamas, land.Kamas + tax) });
            nations.Book(protector.Nation, NationAccount.Taxes, tax);
        }
    }

    /// <summary>Who looks after a place for a nation; null when none has it.</summary>
    internal HarvestConditions Conditions(Place place, ResourceKind kind)
    {
        if (kind is not (ResourceKind.Tree or ResourceKind.Crop or ResourceKind.Plant)
            || HolderAt(place) is not { } protector || _living?.Invoke(protector) is not { } living)
            return default;
        return HarvestConditions.From(protector, living, kind);
    }

    /// <summary>The nation that holds the land of a cell; 0 for none.</summary>
    public int NationAt(Place place) => HolderAt(place)?.Nation ?? 0;

    private Protector? HolderAt(Place place) => _territories?.KeeperAt(place) is { } here && nations.ProtectorOf(here.Id) is { Nation: not 0 } protector ? protector : null;

    /// <summary>Somebody goes against monsters: some may be of a family that is protected there.</summary>
    public async Task HuntAsync(WakfuConnection client, MonsterGroup group)
    {
        if (HolderAt(group.Monsters[0].Place) is { } protector && group.Monsters.Any(monster => Of(protector.Id).Monsters.Contains(monster.Kind.Family)))
            await nations.BreakAsync(client, protector.Nation, LawKind.FightProtected);
    }

    /// <summary>Somebody has got something of a resource: it is no harm unless there is nothing left of it.</summary>
    public async Task CollectAsync(WakfuConnection client, GrowingResource resource)
    {
        if (resource.Step == Resource.Taken && HolderAt(resource.Place) is { } protector && Of(protector.Id) is var land
            && (land.Resources.Contains((int)resource.Kind.Kind) || land.Monsters.Contains(resource.Kind.Family)))
            await nations.BreakAsync(client, protector.Nation, LawKind.CollectProtected);
    }

    /// <summary>
    /// What all the territories of a nation give to its people, by how each of them is found, as the client counts it (eKt.a and fBm). It is the
    /// level of a state, which its icon shows, and not how many there are: 23 territories, two of which wish nothing, make 42.
    /// </summary>
    public int BonusOf(int nation)
    {
        const int most = 124;
        return nation == 0 ? 0 : Math.Clamp(nations.ProtectorsOf(nation).Sum(each => MoodOf(each, Of(each.Id)) switch
        {
            Satisfaction.All => 2,
            Satisfaction.Some => 1,
            Satisfaction.None => -2,
            _ => 0,
        }), 0, most);
    }

    /// <summary>
    /// How a protector was when somebody last saw its territory. One that nobody has seen is content, as for the bonus of
    /// its nation: the world has not been filled yet, and what is in it comes by the wishes of the protector.
    /// </summary>
    internal Satisfaction LastMoodOf(Protector protector) => MoodOf(protector, Of(protector.Id));

    private static Satisfaction MoodOf(Protector protector, Land land)
    {
        int wishes = protector.Monsters.Count + protector.Resources.Count;
        return wishes == 0 ? Satisfaction.WantsNothing : (land.Granted ?? wishes) is var granted && granted == 0 ? Satisfaction.None : granted >= wishes ? Satisfaction.All : Satisfaction.Some;
    }

    /// <summary>Sees which wishes of a territory come true, and gives those of its nation who are there what comes of it.</summary>
    /// <param name="here">Null outside of all of them.</param>
    public async Task LookAsync(WakfuConnection client, Protector? here, Ecosystem? living)
    {
        if (here is null || living is null)
        {
            await FeelAsync(client, null);
            return;
        }

        int granted = here.Monsters.Count(wish => living.Monsters.GetValueOrDefault(wish.Family) is var count && count >= wish.Fewest && count <= wish.Most)
            + here.Resources.Count(wish => living.Resources.GetValueOrDefault(wish.Family) is var count && count >= wish.Fewest && count <= wish.Most);
        Satisfaction before = MoodOf(here, Of(here.Id));
        if (Of(here.Id).Granted != granted)
            Change(here.Id, land => land with { Granted = granted });
        Satisfaction now = MoodOf(here, Of(here.Id));
        if (now != before)
            await Population.TellAsync(In(here.Id).Select(each => (each, (IToClient)new ProtectorSatisfaction(here.Id, now))));
        await FeelAsync(client, client.Character is { Nation: not 0 and var nation } && nations.ProtectorOf(here.Id)?.Nation == nation && _moods.ContainsKey(now) ? now : null);
    }

    private async Task FeelAsync(WakfuConnection client, Satisfaction? mood)
    {
        if (IsFighting(client))
            return;
        (int State, int PutBy)? wanted = mood is { } felt ? _moods[felt] : null;
        await states.TakeAsync(client, [.. _moods.Values.Select(each => each.State).Where(state => state != wanted?.State && client.States.ContainsKey(state))]);
        if (wanted is var (state, putBy) && !client.States.ContainsKey(state) && client.Character is { } character && nations.ScoreOf(character) >= ToEnjoy)
            await states.PutAsync(client, state, putBy);
    }
}
