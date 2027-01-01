using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>How those who govern a nation run its territories.</summary>
public sealed class TerritoryTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Straw = 4278, Begins = 60_000;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;
    private WorldMaps _maps = null!;
    private Territories _territories = null!;

    public Task InitializeAsync()
    {
        if (MapTests.Client is { } folder)
        {
            _maps = new WorldMaps(folder);
            IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
            _territories = new Territories(folder, _maps, kinds, new Dungeons(folder, _maps, kinds));
        }

        Begin();
        return Task.CompletedTask;
    }

    private void Begin(TimeProvider? clock = null)
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, clock);
        void Start()
        {
            if (MapTests.Client is { } folder)
                _server.UseClient(folder);
            _server.Start();
        }

        if (clock is LaterClock later)
            later.During(Start);
        else
            Start();
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    /// <summary>
    /// Keeps how a territory is before the server has begun: it reads each one once, and its challenges do within a second of beginning. On a slow machine what a test wrote
    /// later was not seen.
    /// </summary>
    private async Task KeepAsync(Land land, TimeProvider? clock = null)
    {
        await _server.DisposeAsync();
        _store.Storage.Lands.Save(land);
        Begin(clock);
    }

    private async Task<FakeClient> EnterAsync(string login, long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return client;
    }

    private long Add(string login, string name, int nation, Place place) =>
        _store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], place) { IsNew = false, Nation = nation })!.Id;

    /// <summary>What a window of a territory is told.</summary>
    internal sealed record Window(int Kamas, Dictionary<LandFund, int> Funds, float? Tax, List<(int Challenge, long Since, long Uid, int Price)> Shop, List<int> Chosen, List<int> Monsters, List<int> Resources)
    {
        public List<(int Bonus, long Since, long Uid, int Price)> Climates { get; init; } = [];
        public byte[] Weather { get; init; } = [];
    }

    internal static Window Read(WireReader body, int protector)
    {
        Assert.Equal(protector, body.Int());
        var sheet = new WireReader(body.Raw((ushort)body.Short()));
        byte[] weather = body.Raw((ushort)body.Short());
        Assert.Equal(0, body.Left);
        Assert.Equal((protector, false, false, false, true), (sheet.Int(), sheet.Bool(), sheet.Bool(), sheet.Bool(), sheet.Bool()));
        T[] Many<T>(Func<T> one) => [.. Enumerable.Range(0, sheet.Short()).Select(_ => one())];
        List<int> chosen = [];
        for (int list = 0; list < 4; list++)
        {
            Many(() => (sheet.Int(), sheet.Int()));
            if (sheet.Bool())
                chosen = [.. Many(sheet.Int)];
            Many(() => (sheet.Int(), sheet.Int()));
        }

        Assert.True(sheet.Bool());
        List<(int, long, long, int)>[] shops = [[], [], [], []];
        for (int kind = 0; kind < 4; kind++)
        {
            sheet.Long();
            shops[kind].AddRange(Many(() =>
            {
                sheet.Short();
                Assert.Equal(kind == 0 ? 1 : 3, sheet.Byte());
                int what = sheet.Int();
                Assert.Equal((long)TimeSpan.FromDays(kind == 0 ? 7 : 1).TotalMilliseconds, sheet.Long());
                long since = sheet.Long(), uid = sheet.Long();
                Assert.Equal((kind == 0 ? 5055 : 5071, (short)1), (sheet.Int(), sheet.Short()));
                Assert.All(sheet.Raw(8), part => Assert.Equal(0, part));
                Assert.Equal(1, sheet.Short());
                return (what, since, uid, sheet.Int());
            }));
        }

        Assert.True(sheet.Bool());
        int kamas = sheet.Int();
        Dictionary<LandFund, int> funds = Many(() => ((LandFund)sheet.Byte(), sheet.Int())).ToDictionary();
        Assert.False(sheet.Bool());
        float? tax = null;
        if (sheet.Bool())
        {
            Assert.Equal((1, 1), (sheet.Short(), sheet.Byte()));
            tax = sheet.Float();
        }

        Assert.True(sheet.Bool());
        Assert.Equal(shops[1].Where(each => each.Item2 >= 0).Select(each => (each.Item2, each.Item1)), Many(() => (sheet.Long(), sheet.Int())));
        Assert.True(sheet.Bool());
        sheet.Byte();
        for (int wishes = 0; wishes < 2; wishes++)
        {
            Assert.True(sheet.Bool());
            Many(() => (sheet.Int(), sheet.Int(), sheet.Int()));
        }

        Assert.True(sheet.Bool());
        var window = new Window(kamas, funds, tax, shops[0], chosen, [.. Many(sheet.Int)], [.. Many(sheet.Int)]) { Climates = shops[1], Weather = weather };
        Assert.Equal(0, sheet.Left);
        return window;
    }

    internal static async Task<Window> AskAsync(FakeClient client, int protector, string request, WireWriter body)
    {
        await client.SayAsync(request, WorldChannel, body.ToArray());
        return Read(await client.WaitForAsync("ProtectorManagement"), protector);
    }

    /// <summary>A territory of a nation with a board of the market in it and a family of monsters that can be protected.</summary>
    private (Protector Protector, Place AtMarket, SpeciesCare Care) Somewhere(string folder)
    {
        var cares = SpeciesCare.All(folder);
        var elements = new WorldElements(folder);
        foreach (var (world, protector) in _territories.All.Where(each => each.Protector.Nation != 0 && cares[each.Protector.Id].Monsters.Count > 0))
            foreach (WorldElement board in elements.Of(world).Values.Where(element => element.Kind == ElementKind.MarketBoard))
                if (_maps.Nearest(world, board.X, board.Y + 1, 1) is { } place && _territories.At(place)?.Id == protector.Id && _territories.LandOf(protector).MaxLevel > 0)
                    return (protector, place, cares[protector.Id].Monsters[0]);
        throw new InvalidOperationException("no territory has it all");
    }

    [Fact]
    public async Task A_territory_is_run_by_whoever_governs_its_nation()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (protector, place, care) = Somewhere(folder);
        int other = Protector.All(folder).First(each => each.Nation == protector.Nation && each.Id != protector.Id).Id, id = protector.Id;
        const string citizenLogin = "other";
        long governorId = Add(FakeAccounts.Staff, "Belnador", protector.Nation, place), citizenId = Add(citizenLogin, "Selmaris", protector.Nation, place);
        _store.Storage.Nations.Govern(protector.Nation, new InOffice(governorId, DateTimeOffset.UtcNow, "", 0));
        await KeepAsync(new Land(id) { Kamas = Begins });
        _store.Storage.Items.Pay(FakeAccounts.Staff.Length, 1_000);
        WireWriter Of() => new WireWriter().Int(id);
        long bought;
        int challenge;
        using (FakeClient governor = await EnterAsync(FakeAccounts.Staff, governorId, "Belnador"))
        using (FakeClient citizen = await EnterAsync(citizenLogin, citizenId, "Selmaris"))
        {
            // A citizen sees it all and changes nothing.
            Window seen = await AskAsync(citizen, id, "ProtectorManagementRequest", Of());
            Assert.Equal((Begins, Land.LeastTax), (seen.Kamas, seen.Tax));
            Assert.Equal(Land.LeastTax, (await AskAsync(citizen, id, "ProtectorTaxesRequest", Of().Short(1).Byte(1).Float(0.5f))).Tax);
            Assert.Equal(Begins, (await AskAsync(citizen, id, "ProtectorBudgetRequest", Of().Int(1_000).Byte(0))).Kamas);
            Assert.Equal(Begins, (await AskAsync(citizen, id, "ProtectorTransferRequest", Of().Int(other).Int(1_000))).Kamas);
            await citizen.SayAsync("SpeciesRequest", WorldChannel, Of().Byte((byte)SpeciesAction.ProtectMonsters).Int(care.Family).ToArray());
            WireReader answer = await citizen.WaitForAsync("SpeciesAnswer");
            Assert.Equal((id, false), (answer.Int(), answer.Bool()));

            // The tax: no more than the client lets, and what is put in the market pays it to the territory.
            Assert.Equal(Land.LeastTax, (await AskAsync(governor, id, "ProtectorTaxesRequest", Of().Short(1).Byte(1).Float(0.9f))).Tax);
            Assert.Equal(0.2f, (await AskAsync(governor, id, "ProtectorTaxesRequest", Of().Short(1).Byte(1).Float(0.2f))).Tax);
            WireReader taxes = await citizen.WaitForAsync("ProtectorTaxes");
            Assert.Equal((id, 24, id), (taxes.Int(), taxes.Short(), taxes.Int()));
            Assert.Equal(new byte[7], taxes.Raw(7));
            Assert.Equal((true, 1, 1, 0.2f), (taxes.Bool(), taxes.Short(), taxes.Byte(), taxes.Float()));
            Assert.Equal(new byte[5], taxes.Rest());
            await governor.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Straw} 5").ToArray());
            await governor.WaitForAsync("InventoryChanges");
            long straw = _store.Storage.Items.Of(governorId).Single(item => item.Kind == Straw).Uid;
            await governor.SayAsync("MarketSellRequest", WorldChannel, new WireWriter().Long(straw).Int(5).Long(100).Byte((byte)MarketTime.TwentyEightDays).ToArray());
            Assert.Equal((byte)MarketAnswer.Done, (await governor.WaitForAsync("MarketSellResult")).Byte());
            Assert.Equal(900, _store.Storage.Items.Kamas(FakeAccounts.Staff.Length));
            Assert.Equal(Begins + 100, (await AskAsync(governor, id, "ProtectorManagementRequest", Of())).Kamas);

            // Its kamas.
            await AskAsync(governor, id, "ProtectorTransferRequest", Of().Int(other).Int(10_100));
            Assert.Equal((Begins - 10_000L, 10_100L), (_store.Storage.Lands.Find(id)!.Kamas, _store.Storage.Lands.Find(other)!.Kamas));
            Assert.Equal(Begins - 10_000, (await AskAsync(governor, id, "ProtectorBudgetRequest", Of().Int(Begins).Byte(0))).Kamas);
            await AskAsync(governor, id, "ProtectorBudgetRequest", Of().Int(20_000).Byte((byte)LandFund.Challenges));
            Window kept = await AskAsync(governor, id, "ProtectorBudgetRequest", Of().Int(care.Protection).Byte((byte)LandFund.Species));
            Assert.Equal((20_000, care.Protection), (kept.Funds[LandFund.Challenges], kept.Funds[LandFund.Species]));

            // The challenges it buys, and whether they come up.
            var (offered, since, uid, price) = kept.Shop[0];
            Assert.Equal(-1, since);
            Window after = await AskAsync(governor, id, "ProtectorPurchaseRequest", Of().Long((long)id << 3).Long(uid));
            Assert.Equal((20_000 - price, kept.Shop.Count), (after.Funds[LandFund.Challenges], after.Shop.Count));
            Assert.Equal([offered], after.Chosen);
            Assert.True(after.Shop.Single(each => each.Challenge == offered).Since > 0);
            Assert.Equal(20_000 - price, (await AskAsync(governor, id, "ProtectorPurchaseRequest", Of().Long(0).Long(uid))).Funds[LandFund.Challenges]);
            Assert.Empty((await AskAsync(governor, id, "ProtectorChallengeRequest", Of().Int(offered).Bool(false))).Chosen);
            (challenge, bought) = (offered, uid);

            // What it protects.
            await governor.SayAsync("SpeciesRequest", WorldChannel, Of().Byte((byte)SpeciesAction.ProtectMonsters).Int(care.Family).ToArray());
            answer = await governor.WaitForAsync("SpeciesAnswer");
            Assert.Equal((id, true, (byte)SpeciesAction.ProtectMonsters, care.Family), (answer.Int(), answer.Bool(), answer.Byte(), answer.Int()));
            await citizen.WaitForAsync("ProtectorList");

            // What the government has taken and spent, for any citizen to read. The client adds up the funds by the territories, which it forgets with this.
            const byte economy = 8, all = 17;
            await _server.Parts.Nations.TellEconomyAsync();
            async Task<(byte Parts, WireReader Sheet)> NextAsync()
            {
                WireReader told = await citizen.WaitForAsync("NationsNow");
                (_, _) = (told.Int(), told.Int());
                return (told.Byte(), told);
            }

            // The server tells it by itself from time to time: there may be an earlier one with less in it.
            (byte parts, WireReader report) = await NextAsync();
            while (parts != economy || (report.Int(), report.Short()) != (protector.Nation, 2))
                (parts, report) = await NextAsync();
            Assert.Equal((1, price, 2, care.Protection), (report.Byte(), report.Int(), report.Byte(), report.Int()));
            Assert.Equal((1, 1, 100, false, 0), (report.Short(), report.Byte(), report.Int(), report.Bool(), report.Left));
            Assert.Equal(all, (await NextAsync()).Parts);

            // The page itself only has the nations again: with the report the client would write that there are no funds.
            citizen.Heard.Clear();
            await citizen.SayAsync("EconomyRequest", WorldChannel, []);
            Assert.Equal(all, (await NextAsync()).Parts);
        }

        await _server.DisposeAsync();
        Begin();
        using FakeClient again = await EnterAsync(FakeAccounts.Staff, governorId, "Belnador");
        Window now = await AskAsync(again, id, "ProtectorManagementRequest", Of());
        Assert.Equal((0.2f, 0, care.Family), (now.Tax, now.Funds[LandFund.Species], now.Monsters.Single()));
        Assert.Contains(now.Shop, each => each.Uid == bought && each.Challenge == challenge && each.Since > 0);
        Assert.Empty(now.Chosen);
        await again.SayAsync("SpeciesRequest", WorldChannel, Of().Byte((byte)SpeciesAction.ForgetMonsters).Int(care.Family).ToArray());
        await again.WaitForAsync("SpeciesAnswer");
        Assert.Empty(_store.Storage.Lands.Find(id)!.Monsters);
    }

    /// <summary>The land of a capital wants no monsters, and is run by its nation like the rest: its market has a tax to set.</summary>
    [Fact]
    public void The_capitals_have_somebody_to_speak_to_about_their_land()
    {
        if (MapTests.Client is null)
            return;
        foreach (var (world, market) in new[] { (1134, new Place(1134, 28, -12, 2)), (1135, new Place(1135, -12, 28, -57)), (1136, new Place(1136, -1, -11, -47)), (1137, new Place(1137, -21, -91, 3)) })
        {
            Protector keeper = _territories.KeeperAt(market)!;
            ProtectorSheet sheet = Assert.Single(_server.Parts.Residents.ProtectorsIn(world), each => each.Id == keeper.Id);
            Assert.NotEqual(0, sheet.Nation);
        }
    }

    [Fact]
    public async Task Whoever_leaves_nothing_of_what_is_protected_pays_for_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int had = 1_000, points = -30, percent = -3;
        await using var fields = new ResourceFields(folder, _maps, new WorldElements(folder), _territories, new Population());
        var (protector, resource, collect) = (from land in _territories.All
            where land.Protector.Nation != 0
            from growing in fields.In(land.World).Where(each => _territories.At(each.Place)?.Id == land.Protector.Id)
            where growing.Step + 1 == growing.Kind.RareStep          // ripe: it will not have grown by the time it is asked for
            from way in growing.Kind.Steps.GetValueOrDefault(growing.Step) ?? []
            where way is { Next: 0 or Resource.Taken, When: "" }
            select (land.Protector, growing, way)).First();
        Place beside = _maps.Nearest(resource.Place.World, resource.Place.X, resource.Place.Y + 1, 1)!.Value;
        long id = Add(FakeAccounts.Staff, "Belnador", protector.Nation, beside);
        _store.Storage.Nations.AddScore(id, protector.Nation, had);
        _store.Storage.Crafts.Add(FakeAccounts.Staff.Length, collect.Craft, CraftExperience.Of(collect.Level + 1));
        await KeepAsync(new Land(protector.Id) { Resources = [(int)resource.Kind.Kind] });
        using FakeClient client = await EnterAsync(FakeAccounts.Staff, id, "Belnador");
        await client.WaitForAsync("WorldEffect");                    // how the territory is, for one of its nation
        await client.SayAsync("CollectRequest", WorldChannel, new ProtoWriter().Number(1, collect.Id).Number(2, resource.Place.X).Number(3, resource.Place.Y).ToArray());
        await client.WaitForAsync("CollectStarts");
        await Task.Delay(collect.Milliseconds);
        await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Collecting).ToArray());
        WireReader score = await client.WaitForAsync("CitizenScore");
        Assert.Equal(id, score.Long());
        Assert.Equal(had + points + had * percent / 100, _store.Storage.Nations.ScoresOf(id)[protector.Nation]);
    }

    [Fact]
    public async Task What_is_gone_from_a_territory_is_brought_back()
    {
        if (MapTests.Client is not { } folder)
            return;
        var cares = SpeciesCare.All(folder);
        Protector protector = _territories.All.Select(each => each.Protector).First(each => each.Nation != 0 && cares[each.Id].Monsters.Any(care => each.Monsters.All(wish => wish.Family != care.Family)));
        SpeciesCare gone = cares[protector.Id].Monsters.First(care => protector.Monsters.All(wish => wish.Family != care.Family));
        long world = _territories.All.First(each => each.Protector.Id == protector.Id).World;
        long id = Add(FakeAccounts.Staff, "Belnador", protector.Nation, _territories.Of(world).First(each => each.Protector.Id == protector.Id).Ground[0]);
        _store.Storage.Nations.Govern(protector.Nation, new InOffice(id, DateTimeOffset.UtcNow, "", 0));
        var land = new Land(protector.Id);
        await KeepAsync(land with { Funds = land.Funds.SetItem(LandFund.Species, gone.Return) });
        using FakeClient client = await EnterAsync(FakeAccounts.Staff, id, "Belnador");
        for (int time = 0; time < 2; time++)                         // it is only paid for once
        {
            await client.SayAsync("SpeciesRequest", WorldChannel, new WireWriter().Int(protector.Id).Byte((byte)SpeciesAction.BringMonstersBack).Int(gone.Family).ToArray());
            WireReader answer = await client.WaitForAsync("SpeciesAnswer");
            Assert.Equal((protector.Id, time == 0), (answer.Int(), answer.Bool()));
        }

        Assert.Equal(gone.Seeds, _store.Storage.Items.Of(id).Where(item => item.Kind == gone.Seed).Sum(item => item.Quantity));
        Assert.Equal(0, _store.Storage.Lands.Find(protector.Id)!.Funds[LandFund.Species]);
    }

    [Fact]
    public async Task An_empty_territory_starts_its_event_and_keeps_the_deadline_between_visits()
    {
        if (MapTests.Client is null)
            return;
        await _server.DisposeAsync();
        var clock = new LaterClock();
        Begin(clock);
        var place = _territories.Of(527).Single(x => x.Protector.Id == 300).Ground.First();
        long id = Add(FakeAccounts.Staff, "Quenaris", 0, place);

        async Task<(int Event, int Seconds, long Began)> VisitAsync()
        {
            using var visitor = await EnterAsync(FakeAccounts.Staff, id, "Quenaris");
            WireReader message = await visitor.WaitForAsync("TerritoryChallenge");
            Assert.Equal((byte)ChallengeState.Running, message.Byte());
            int challenge = message.Int(), seconds = message.Int();
            message.Int();
            long began = message.Long();
            Assert.Equal(300, message.Int());
            return (challenge, seconds, began);
        }

        clock.Later += TimeSpan.FromSeconds(35);
        // The server's own ticks begin it, with nobody connected.
        for (int left = 1200; !_server.Challenges.IsRunning(300); left--)
        {
            Assert.True(left > 0, "no event began in the empty land");
            await Task.Delay(50);
        }

        await Task.Delay(5);
        long beforeArrival = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var first = await VisitAsync();
        Assert.True(first.Began < beforeArrival);
        await Task.Delay(2100);
        clock.Later += TimeSpan.FromSeconds(10);
        var next = await VisitAsync();
        Assert.Equal((first.Event, first.Began), (next.Event, next.Began));
        Assert.InRange(next.Seconds, 1, first.Seconds - 10);
    }

    /// <summary>The first events begin a few seconds after the server, with whoever is there: the clock is put back for a player that takes its time to be.</summary>
    private static readonly TimeSpan Early = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task A_player_below_the_territory_level_is_told_when_to_check_again()
    {
        if (MapTests.Client is null)
            return;
        const int area = 316;
        await _server.DisposeAsync();
        var clock = new LaterClock();
        Begin(clock);
        clock.Later -= Early;
        var place = _territories.Of(1124).Single(x => x.Protector.Id == area).Ground.First();
        long id = Add(FakeAccounts.Staff, "Quenaris", 0, place);
        using var visitor = await EnterAsync(FakeAccounts.Staff, id, "Quenaris");
        await visitor.WaitForAsync("TerritoryChallenge");
        clock.Later += Early + TimeSpan.FromSeconds(35);
        var update = await visitor.WaitForAsync("TerritoryChallenge");
        Assert.Equal((byte)ChallengeState.WaitingForNext, update.Byte());
        Assert.Equal(TerritoryChallenge.None, update.Int());
        Assert.InRange(update.Int(), 55, 60);
    }

    [Fact]
    public async Task Minibuliette_waits_four_hours_and_is_still_there_on_a_server_that_begins_again()
    {
        if (MapTests.Client is null)
            return;
        const int area = 316, breed = 4220;
        var place = _territories.Of(1124).Single(x => x.Protector.Id == area).Ground.First();
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Quenaris", 8, [1, 2], place)
        {
            IsNew = false, Experience = Experience.Of(205),
        })!.Id;
        var clock = new LaterClock();
        async Task<DateTimeOffset> VisitAsync(int hours, bool anew)
        {
            clock.Later = TimeSpan.FromHours(hours);
            if (anew)
            {
                await _server.DisposeAsync();
                Begin(clock);
                clock.Later -= Early;
            }

            using FakeClient client = await EnterAsync(FakeAccounts.Staff, id, "Quenaris");
            // On a server that goes on, the territory has had its events with nobody there, and is at one when the player comes back.
            Assert.Equal((byte)(anew ? ChallengeState.WaitingForNext : ChallengeState.Running), (await client.WaitForAsync("TerritoryChallenge")).Byte());
            if (anew)
            {
                clock.Later += Early + TimeSpan.FromSeconds(35);
                var update = await client.WaitForAsync("TerritoryChallenge");
                Assert.Equal((byte)(hours > 0 ? ChallengeState.Running : ChallengeState.WaitingForNext), update.Byte());
            }

            MonsterGroups monsters = _server.Parts.Population.Monsters!;
            Assert.Equal(2, monsters.CountIn(_territories.LandOf(_territories.Of(1124).Single(x => x.Protector.Id == area).Protector), breed));
            return _server.Challenges.RareTimersOf(area)[breed];
        }

        var first = await VisitAsync(0, anew: true);
        Assert.InRange(first - clock.GetUtcNow(), TimeSpan.FromHours(4) - TimeSpan.FromSeconds(10), TimeSpan.FromHours(4));
        Assert.Equal(first, await VisitAsync(1, anew: false));
        Assert.Equal(first, await VisitAsync(2, anew: true));
    }

    [Fact]
    public async Task A_challenge_says_when_it_begins_and_how_many_are_at_it()
    {
        if (MapTests.Client is null)
            return;
        await _server.DisposeAsync();
        var clock = new LaterClock();
        Begin(clock);
        clock.Later -= Early;
        var place = _territories.Of(527).Single(x => x.Protector.Id == 300).Ground.First();
        long first = Add(FakeAccounts.Staff, "Quenaris", 0, place), second = Add("visitor", "Belnador", 0, place);
        using FakeClient one = await EnterAsync(FakeAccounts.Staff, first, "Quenaris");
        await one.WaitForAsync("TerritoryChallenge");
        clock.Later += Early;
        WireReader begins = null!;
        // What comes first may be an archmonster, which is no challenge: the next one comes a minute later.
        for (Task<WireReader> told = one.WaitForAsync("ChallengeBegins"); !told.IsCompleted; clock.Later += TimeSpan.FromSeconds(30))
            if (await Task.WhenAny(told, Task.Delay(1500)) == told)
            {
                begins = await told;
                break;
            }
        Assert.Equal((byte)ChallengeState.Running, begins.Byte());
        Assert.NotEqual(TerritoryChallenge.None, begins.Int());
        Assert.True(begins.Int() > 0);

        using (await EnterAsync("visitor", second, "Belnador"))
            Assert.Equal(2, (await one.WaitForAsync("ChallengePlayers")).Int());
        Assert.Equal(1, (await one.WaitForAsync("ChallengePlayers")).Int());
    }

    [Fact]
    public async Task A_challenge_that_has_been_bought_comes_up()
    {
        if (MapTests.Client is null)
            return;
        const int prowler = -2265;
        var clock = new LaterClock();
        var (world, protector) = _territories.All.First(each => each.Protector.Nation != 0 && each.Protector.Challenges != 0);
        await KeepAsync(new Land(protector.Id) { Challenges = [new BoughtChallenge(prowler, DateTimeOffset.UtcNow, Chosen: true)] }, clock);
        long id = Add(FakeAccounts.Staff, "Belnador", protector.Nation, _territories.Of(world).First(each => each.Protector.Id == protector.Id).Ground[0]);
        using FakeClient client = await EnterAsync(FakeAccounts.Staff, id, "Belnador");
        for (int now = 0; now != prowler;)
        {
            clock.Later += TimeSpan.FromMinutes(40);                 // whatever there was is over
            WireReader told = await client.WaitForAsync("TerritoryChallenge");
            told.Byte();
            now = told.Int();
        }
    }

    [Fact]
    public async Task The_client_is_told_whose_each_territory_is_as_it_comes_in()
    {
        if (MapTests.Client is null)
            return;
        const int taken = 31;
        ILookup<long, Protector> worlds = _territories.All.ToLookup(each => each.World, each => each.Protector);
        var neutral = _territories.All.First(each => each.Protector.Nation == 0);
        Protector lost = worlds[neutral.World].First();
        _store.Storage.Nations.Conquer(lost.Id, taken);
        await _server.DisposeAsync();
        Begin();
        Place place = _maps.Nearest(neutral.World, neutral.Protector.X, neutral.Protector.Y)!.Value;
        long id = Add(FakeAccounts.Staff, "Belnador", taken, place);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            WireReader enter = await client.WaitForAsync("EnterWorld");
            enter.Raw((ushort)enter.Short());
            var list = new WireReader(enter.Raw((ushort)enter.Short()));
            Dictionary<int, (int Native, int Now, int Zone)> told = [];
            for (int left = list.Short(); left > 0; left--)
            {
                var sheet = new WireReader(list.Raw((ushort)list.Short()));
                int protector = sheet.Int();
                Assert.True(sheet.Bool());
                told[protector] = (sheet.Int(), sheet.Int(), sheet.Int());
                Assert.Equal((true, 0), (sheet.Bool(), sheet.Int()));
                Assert.True(sheet.Long() < 0);
                Assert.Equal((false, true), (sheet.Bool(), sheet.Bool()));
            }

            Assert.Equal(worlds[neutral.World].Select(each => each.Id).Order(), told.Keys.Order());
            Assert.All(worlds[neutral.World], each => Assert.Equal((each.Id == lost.Id ? taken : each.Nation, each.Zone), (told[each.Id].Now, told[each.Id].Zone)));
            Assert.All(told.Values, each => Assert.Contains(each.Now, (int[])[0, .. NationHandler.All]));     // the client has no other nations
        }
    }
}
