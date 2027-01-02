using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Companions;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Gobgobs;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.Pets;
using Jondo.Wakfu.Server.Battles;
using Jondo.Wakfu.Server.Pacts;
using Jondo.Wakfu.Server.Prizes;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.Trade;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

public delegate Task WakfuHandler(WakfuConnection client, WireReader body);

/// <summary>Listens for Wakfu clients and hands each message to whoever answers it, by its name.</summary>
public sealed partial class WakfuServer : IAsyncDisposable
{
    private readonly ProtocolProfile _profile;
    private readonly TcpListener _listener;
    private readonly LoginKey _key = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<string, WakfuHandler> _handlers = [];
    private readonly Population _population = new();
    private readonly Scenery _scenery = new();
    private readonly DungeonDoors _doors;
    private KeyedDoors? _keyed;
    private PowderSteles? _powder;
    private readonly CallingHandler _callings;
    private readonly InterventionHandler _interventions;
    private readonly OfferingHandler _openOfferings;
    private readonly Travels _travels;
    private readonly DeviceHandler _devices;
    private readonly SeasonRewards _seasons;
    private readonly CraftHandler _crafts;
    private readonly HavenBagHandler _bags;
    private readonly PrisonHandler _prisons;
    private readonly PartyHandler _parties;
    private readonly FriendHandler _friends;
    private readonly ExchangeHandler _exchanges;
    private readonly MarketHandler _market;
    private readonly ChestHandler _chests;
    private readonly GuildHandler _guilds;
    private readonly GuildChests _guildChests;
    private readonly Residents _residents;
    private readonly WalkHandler _walks;
    private readonly FightHandler _fights;
    private readonly WorldEntry _world;
    private readonly ItemHandler _items;
    private readonly BuildHandler _builds;
    private readonly ItemUses _uses;
    private readonly CompanionHandler _companions;
    private readonly GobgobHandler _gobgobs;
    private readonly HeroHandler _heroes;
    private readonly NationHandler _nations;
    private readonly MachineHandler _machines;
    private readonly SteleHandler _steles;
    private readonly ConcurrentDictionary<WakfuConnection, byte> _open = new();
    private readonly LooksHandler _looks;
    private readonly Nations.IWakfuLands _living;
    private readonly IWakfuGround _ground;
    private readonly TimeProvider _clock;
    private readonly QuestHandler _quests;
    private readonly ChallengeHandler _challenges;
    private readonly EcosystemHandler _ecosystems;
    private readonly RanchHandler _ranches;
    private readonly FurnitureHandler _furniture;
    private readonly MannersHandler _manners;
    private readonly PactHandler _pacts;
    private readonly BattleHandler _battles;
    private readonly HavenWorldHandler _havens;
    private readonly WorldStates _states;
    private readonly LandHandler _lands;
    private readonly DeathHandler _deaths;
    private readonly DeckHandler _decks;
    private readonly WeatherHandler _weather;
    private readonly string _content;
    /// <summary>The clock of a server that is given none; the tests put theirs, to try another day.</summary>
    internal static TimeProvider DefaultClock { get; set; } = TimeProvider.System;

    private readonly WakfuSettings _settings;
    private readonly SimulatedPlayers _bots;

    /// <summary>Whose words the server is minding, in whatever comes of them.</summary>
    private readonly AsyncLocal<WakfuConnection?> _minding = new();
    private readonly Action<string> _log;
    private Task _accepting = Task.CompletedTask, _settling = Task.CompletedTask;

    public WakfuServer(
        WakfuSettings settings, IWakfuAccounts accounts, WakfuStorage storage, Action<string> log,
        TimeProvider? clock = null)
    {
        _profile = ProtocolProfile.For(settings.ClientVersion);
        _settings = settings;
        // What the simulated players do is not told, only what breaks: an exception always is.
        Action<string> tell = log;
        _log = log = line =>
        {
            if (_minding.Value?.IsSimulated != true || line.Contains("Exception", StringComparison.Ordinal))
                tell(line);
        };
        _content = settings.ContentFolder;
        _listener = new TcpListener(settings.Address, settings.Port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        settings = settings with { Port = Port };
        var simulated = new SimulatedAccounts(accounts);
        accounts = simulated;
        IWakfuCharacters characters = _characters = storage.Characters;
        _items = new ItemHandler(storage.Items, storage.Builds, log);
        _items.AddTo(_handlers);
        _builds = new BuildHandler(_items, _population, log);
        (_items.BagsOf, _items.AllOf) = (_builds.BagsOf, _builds.AllBagsOf);
        _builds.CharactersOf = characters.Of;
        _builds.AddTo(_handlers);
        LooksHandler looks = _looks = new LooksHandler(storage.Looks, _population, log) { Clock = clock ?? DefaultClock };
        looks.AddTo(_handlers);
        _items.Dress = (character, worn) => looks.Dress(character.AccountId, character.Id, worn);
        _quests = new QuestHandler(storage.Quests, characters, _items, looks, QuestContent.Load(settings.ContentFolder), clock ?? DefaultClock, log);
        _quests.Calm = now => settings.Rules().OgrestCalm || (storage.Feats is SqliteFeats ladder && ladder.Calm(now));
        _quests.AddTo(_handlers);
        looks.Emoted = _quests.EmotedAsync;
        (_living, _ground, _clock) = (storage.Lands, storage.Ground, clock ?? DefaultClock);
        _challenges = new ChallengeHandler(_population, _quests, _items, clock ?? DefaultClock, log, storage.Lands);
        _challenges.AddTo(_handlers);
        _ecosystems = new EcosystemHandler(_population, clock ?? DefaultClock);
        WorldEntry world = _world = new WorldEntry(characters, _items, _quests, _population, _scenery, log) { Clock = clock ?? DefaultClock };
        world.AddTo(_handlers);
        (world.OpenBuilds, world.LowerAsync) = (_builds.Open, _builds.LowerAsync);
        world.OutfitOf = character => looks.OutfitOf(character.AccountId, character.Id);
        _walks = new WalkHandler(characters, _population, _scenery, log);
        _walks.AddTo(_handlers);
        _fights = new FightHandler(characters, _items, _quests, _population, _walks, clock ?? DefaultClock, log);
        _challenges.IsShowingFight = _fights.IsShowingFight;
        _fights.AddTo(_handlers);
        _items.IsBusy = looks.IsBusy = _fights.IsFighting;
        _population.IsFightingWithout = _fights.IsFightingWithout;
        _population.AreFighting = _fights.AreTogether;
        (_builds.IsTakingPlace, _builds.RearmAsync) = (_fights.IsTakingPlace, _fights.RearmAsync);
        _travels = new Travels(world, _walks, _scenery, log) { Items = _items };
        _travels.AddTo(_handlers);
        _travels.UsedAsync = _quests.UsedAsync;
        _devices = new DeviceHandler(_quests, _items, _travels, world, log) { Clock = clock ?? DefaultClock, TellAround = _population.TellAroundAsync };
        _devices.AddTo(_handlers);
        _crafts = new CraftHandler(storage.Crafts, _items, _quests, _travels, _population, looks, clock ?? DefaultClock, log);
        _crafts.AddTo(_handlers);
        _quests.CraftLevelOf = _crafts.LevelOf;
        _quests.HarvestExperience = storage.Crafts.Of;
        _quests.HasCraftOf = _crafts.Has;
        var pets = new PetHandler(_items, looks, _population, clock ?? DefaultClock, log) { DressedAsync = _builds.TellAgainAsync };
        pets.AddTo(_handlers);
        _builds.Dressed = async client =>
        {
            await pets.ShowAsync(client);
            await WorldStates.ShowAsync(client);
        };
        _fights.Begins = async client =>
        {
            await _pacts!.StopAsync(client);
            await _crafts.LeaveAsync(client);
            await pets.GetOffAsync(client);
        };
        _fights.Fell = pets.FellAsync;
        _fights.GoTo = (client, place) => world.TravelAsync(client, place);
        _scenery.More = (around, where) => _crafts.In(around, where).Concat(_ranches!.In(around, where)).Concat(_furniture!.In(around, where)).Concat(_havens!.In(around, where)).Concat(_bags!.In(around, where));
        _parties = new PartyHandler(_population, log) { Rules = settings.Rules, HealthOf = _fights.HealthOf, FightHealthOf = _fights.FightHealthOf, IsFighting = _fights.IsFighting };
        _parties.AddTo(_handlers);
        _fights.PartyOf = _parties.With;
        CompanionHandler companions = _companions = new CompanionHandler(storage.Companions, characters, storage.Items, _items, _parties, log);
        companions.AddTo(_handlers);
        _builds.Unlocked = companions.TellCompanyAsync;
        _travels.Competes = _builds.IsOpen;
        _gobgobs = new GobgobHandler(storage.Gobgobs, characters, log);
        _gobgobs.AddTo(_handlers);
        world.GobgobOf = _gobgobs.Of;
        HeroHandler heroes = _heroes = new HeroHandler(characters, _items, _parties, world, log);
        heroes.AddTo(_handlers);
        _fights.FollowersOf = client => [.. heroes.FightersOf(client), .. companions.FightersOf(client)];
        heroes.IsDead = companions.IsDead = client => _fights.IsDead(client);
        (_fights.HeroEarns, _fights.HeroWiser) = (heroes.Earn, heroes.RiseAsync);
        _fights.HeroBack = heroes.ComeBackAsync;
        _fights.HealHeroes = heroes.HealAsync;
        _items.SharedAsync = client => _states.RelicsAsync(client);
        _items.GrantedAsync = _quests.GrantedAsync;
        (_quests.HeroesOf, _quests.HeroEarns, _quests.HeroWiser) = (heroes.With, heroes.Earn, heroes.RiseAsync);
        heroes.GuildOf = id => _guilds!.Of(id)?.Mark ?? Protocol.Messages.GuildMark.None;
        heroes.Joined = async client =>
        {
            await _builds.ArriveAsync(client);
            await _quests.HeroesJoinedAsync(client);
            await TellHowToLeadAsync(client);
        };
        _builds.HeroesOf = heroes.With;
        _builds.HeroChanged = (client, hero) => _parties.ChangeAsync(client, hero.Id, hero.Id, heroes.SheetOf(hero));
        _fights.FollowerEarnsAsync = companions.EarnAsync;
        _challenges.CompanionsLearn = companions.LearnAsync;
        _ranches = new RanchHandler(storage.Ranches, world, _items, _population, clock ?? DefaultClock, log);
        _ranches.AddTo(_handlers);
        _uses = new ItemUses(_items, looks, _quests, _crafts, companions, _ranches, world, log)
        {
            GoHome = client => _deaths is { } deaths && client.Character is { } character ? world.TravelAsync(client, deaths.PlaceOf(character)) : Task.CompletedTask,
            GivePointsBack = _builds.PointsBack,
            TellAround = _population.TellAroundAsync,
            Blast = (client, cells) => _population.Monsters is { } monsters && client.Character is { } character ? monsters.BlastAsync(character.Place, cells) : Task.CompletedTask,
        };
        _uses.AddTo(_handlers);
        world.Copies.PartyOf = _parties.With;
        _scenery.UsePopulation(_population);
        DungeonDoors doors = _doors = new DungeonDoors(_scenery, _population, log);
        CallingHandler callings = _callings = new CallingHandler(_scenery, _population, _items, _travels, doors, log) { TellAsync = _fights.TellAfterwardsAsync };
        callings.AddTo(_handlers);
        doors.Keeps = (place, gate) => callings.Keeps(place, gate) ?? _keyed?.Keeps(place, gate);
        (doors.TellAsync, _fights.Begun) = (_fights.TellAfterwardsAsync, doors.BegunAsync);
        _fights.WatchOf = callings.WatchOf;
        (_crafts.MayBury, _crafts.Buried) = (callings.MaySow, callings.SownAsync);
        OfferingHandler offerings = _openOfferings = new OfferingHandler(_scenery, _items, _travels, _challenges, storage.Lands, log);
        offerings.AddTo(_handlers);
        _devices.Browsed[ElementKind.Offering] = async (client, opens) =>
        {
            if (!await offerings.LookAsync(client, opens))
                await callings.LookAsync(client, opens);
        };
        (_challenges.RiftsChanged, _crafts.Wants, _quests.TakesPart) = (offerings.ChangedAsync, _challenges.StillWants, _challenges.TakesPart);
        _scenery.Gated = (place, element) => callings.StateOf(place, element) ?? _interventions!.StateOf(place, element) ?? _keyed?.StateOf(place, element) ?? _powder?.StateOf(place, element) ?? offerings.StateOf(place, element) ?? doors.StateOf(place, element);
        _walks.IsOpen = doors.Lets;
        _fights.ShutAt = doors.ShutAt;
        _travels.IsOpen = (client, element) => doors.Lets(client, element) || _scenery.Reveals(client, element.Id);
        _devices.Works = (client, element) => doors.Wakes(client, element) != false;
        world.Copies.DoorOf = doors.DoorOf;
        world.Copies.IsForParties = each => _population.Monsters is { } monsters && (monsters.Dungeons?.Of(each) is not null || monsters.IsOfAStory(each));
        _parties.IsInTheirs = client => client is { InWorld: true, Character: { } character } && world.Copies.IsForParties(character.Place.World);
        _parties.GoHome = _uses.GoHome;
        _travels.Leads = _parties.Leads;
        _travels.Fighting = _fights.IsFighting;
        world.Copies.IsKept = (each, copy) => _population.Monsters?.IsKept(each, copy) == true;
        _friends = new FriendHandler(storage.Contacts, characters, _population);
        _friends.AddTo(_handlers);
        _manners = new MannersHandler(characters, _population, clock ?? DefaultClock);
        _manners.AddTo(_handlers);
        _quests.PartyOf = client => _parties.With(client);
        _exchanges = new ExchangeHandler(_items, _population, log) { IsBusy = _fights.IsFighting };
        _exchanges.AddTo(_handlers);
        _market = new MarketHandler(storage.Deals, _items, _population, _scenery, clock ?? DefaultClock, log);
        _market.AddTo(_handlers);
        _chests = new ChestHandler(storage.Items, storage.Chests, _items) { Tabs = () => settings.Rules().ChestTabs };
        _chests.AddTo(_handlers);
        _guilds = new GuildHandler(storage.Guilds, _items, _population, clock ?? DefaultClock, log);
        _guilds.AddTo(_handlers);
        (_guilds.HeroesOf, _guilds.GameTime) = (heroes.With, now => Jondo.Wakfu.Server.World.YearOfEvents.At(now, settings.Rules().Calendar));
        _items.FromGuild = _guilds.EffectsOn;
        var ladders = new LadderHandler(storage.Feats, _guilds, clock ?? DefaultClock, log) { Rules = settings.Rules };
        _seasons = new SeasonRewards(storage.Feats, storage.Prizes);
        ladders.AddTo(_handlers);
        ladders.NoticeAsync = _fights.TellAfterwardsAsync;
        _fights.DungeonDone = ladders.DoneAsync;
        _fights.Scored = ladders.ScoredAsync;
        var bags = new HavenBagHandler(storage.HavenBags, world, _items, _population, _scenery, log);
        bags.AddTo(_handlers);
        _bags = bags;
        _crafts.MayTouch = bags.MayGarden;
        bags.KnowsLook = (client, look) => looks.Knows(client, Protocol.Messages.CosmeticKind.HavenBag, look);
        world.RecordsOf = storage.Feats.RecordsOf;
        world.Arrivals.Add(bags.RestoreTuneAsync);
        world.HavenBagOf = character => HavenBagHandler.SheetOf(storage.HavenBags.Of(character.Id), character, _guilds.Of(character.Id)?.Id ?? 0);
        world.Back = character => _ranches.Back(character) ?? bags.Back(character);
        _furniture = new FurnitureHandler(storage.Furniture, bags, _ranches, looks, _items, _population, log);
        _furniture.GuildOf = bags.GuildOf = character => _guilds.Of(character)?.Id ?? 0;
        _furniture.AddTo(_handlers);
        _ranches.Furniture = _furniture.InRanch;
        _havens = new HavenWorldHandler(storage.HavenWorlds, _guilds, world, _items, _population, _travels, clock ?? DefaultClock, log);
        _havens.AddTo(_handlers);
        _travels.More = client => _furniture.Usable(client).Concat(_havens.Usable(client));
        _devices.Furniture = _furniture.UseAsync;
        _walks.HasFloor = (client, cell) => _furniture.HasFloor(cell) ?? _ranches.HasFloor(client, cell) ?? bags.HasFloor(client, cell);
        _devices.BridgeAsync = _ranches.BridgeAsync;
        _quests.IsInRanch = _ranches.IsIn;
        _quests.CanBridge = _ranches.CanBridge;
        new EnchantingHandler(_items, _scenery, log) { OnCompanions = client => _companions.WornByAll(client), KeepOnCompanion = item => _companions.Keep(item) }.AddTo(_handlers);
        new LookMerger(_items, log).AddTo(_handlers);
        new WaitingItems(log).AddTo(_handlers);
        _guildChests = new GuildChests(_guilds, storage.Items, storage.Chests, _items, clock ?? DefaultClock) { BoonsOf = _havens.BoonsOf };
        _guildChests.AddTo(_handlers);
        _devices.Browsed[ElementKind.GuildChest] = (client, opens) =>
        {
            if (opens)
                return _guildChests.OpenAsync(client);
            _guildChests.Close(client);
            return Task.CompletedTask;
        };
        (_quests.EarnForGuildAsync, _quests.GuildOf) = (_guilds.EarnAsync, id => _guilds.Of(id)?.Id ?? 0);
        MachineHandler machines = _machines = new MachineHandler(_items, _quests, _travels, _scenery, _population, clock ?? DefaultClock, log);
        machines.AddTo(_handlers);
        SteleHandler steles = _steles = new SteleHandler(_items, _travels, _population, log, clock)
        {
            // Those of everybody's world have no copy that ends: only the runs keep theirs awake.
            Keep = (place, now) => { if (place.Copy != 0) _scenery.Changed[(now.Id, place.Copy)] = now; },
        };
        steles.AddTo(_handlers);
        _devices.Browsed[ElementKind.Stele] = (client, opens) => opens ? steles.ShowAsync(client) : Task.CompletedTask;
        new ArtisanHandler(storage.Crafts, _population, log).AddTo(_handlers);
        _interventions = new InterventionHandler(_scenery, _population, _items, _devices, log) { TellAsync = _fights.TellAfterwardsAsync };
        _powder = new PowderSteles(_scenery, _population, _items, _devices, log);
        _fights.StelesOf = _powder.For;
        _travels.StasisChanged = async place =>
        {
            await _interventions.StasisChangedAsync(place);
            await _powder.StasisChangedAsync(place);
        };
        _keyed = new KeyedDoors(_scenery, _population, _items, _devices, doors, log);
        world.Arrivals.Add(_keyed.ArriveAsync);
        (_fights.WhyShut, _walks.WhyShut) = (_keyed.Asks, _keyed.Asks);
        _devices.Machines = async (client, element, action) => await doors.LibraryAsync(client, element, action, _items) || await _callings.UseAsync(client, element, _devices.ActionOf(element, action)) || await _interventions!.UseAsync(client, element, _devices.ActionOf(element, action)) || await _keyed.UseAsync(client, element, _devices.ActionOf(element, action)) || await _powder.UseAsync(client, element, _devices.ActionOf(element, action)) || await _ranches.GoAsync(client, element, action) || await machines.UseAsync(client, element, action) || await _pacts!.UseAsync(client, element, action) || await _battles!.UseAsync(client, element, action) || await _havens.UseAsync(client, element, action) || await _prisons!.UseAsync(client, element);
        _devices.RiftBegins = _fights.EnterRiftAsync;
        machines.MayEnter = _fights.MayEnterRiftAsync;
        _devices.MeetAsync = _fights.MeetAsync;
        (_crafts.GetUp, _crafts.Drawn) = (machines.StandAsync, machines.DrawnAsync);
        NationHandler nations = _nations = new NationHandler(characters, storage.Nations, _items, _population, clock ?? DefaultClock, log)
        {
            Joined = async client =>
            {
                await _guilds.ShowNationAsync(client);
                await _quests.ArrivedAsync(client);      // what is asked of the people of a nation
            },
        };
        nations.GuildOf = character => _guilds.Of(character) is { } guild ? (guild.Id, guild.Name) : (0, "");
        world.ScoresOf = _population.ScoresOf = storage.Nations.ScoresOf;
        _quests.NationScoresOf = storage.Nations.ScoresOf;
        (_quests.HasCompanion, _quests.IsBattleground) = ((account, kind) => storage.Companions.Of(account).Any(each => each.Kind == kind), world => _battles!.IsField(world));
        world.Traits = storage.Traits;
        _parties.Followed = (client, with) =>
        {
            Remember(client, with, storage.Traits);
            if (client.Character is { } leader)
                _states?.Count(client, [leader.Id, .. with]);
        };
        (_quests.HasGuildBonus, _quests.CompanyRankOf, _quests.MeritRankOf) = ((client, bonus) => _guilds.Of(client)?.Active(bonus) == true, companions.RankOf, character => _pacts!.RankOf(character));
        _challenges.Served = nations.ServeAsync;
        _guilds.RankOf = world.RankOf = nations.RankOf;
        _guilds.BallotOf = world.BallotOf = nations.BallotOf;
        nations.AddTo(_handlers);
        _devices.Browsed[ElementKind.GuildLadder] = (client, _) => _guilds.ListAsync(client);
        _devices.Browsed[ElementKind.NationBoard] = (client, _) => nations.ReadAsync(client);
        NpcContent people = NpcContent.Load(settings.ContentFolder);
        _quests.GivenByPeople = people.Quests;
        _residents = new Residents(people, _quests, log) { TeachAsync = _crafts.TeachAsync, Clock = clock ?? DefaultClock };
        _travels.IsHeld = _residents.IsPlaying;
        (_doors.IsFighting, _doors.HasComeOut, _doors.TakeAsync) = (_fights.IsFighting, client => !_fights.IsShowingFight(client), _travels.GoToAsync);
        _doors.MayGo = client => !_residents.IsPlaying(client) && !client.AwaitingWorldLoad && !_fights.IsDead(client);
        _doors.Meets = (client, condition) => _travels.MayTakeExit(client, condition);
        _doors.IsFree = (client, place) => !_walks.TakenUp(client, place)(new Jondo.Wakfu.Protocol.Messages.Cell(place.X, place.Y, place.Altitude));
        _travels.StoryExitAsync = _residents.TryExitAsync;
        _travels.JumpedAsync = _residents.JumpedAsync;
        (_travels.HasStoryReturn, _travels.HasStoryIn) = (_residents.HasStoryReturn, _residents.HasStoryIn);
        _travels.Meets = (client, condition) => condition.Length == 0 || _quests.QuestionsOf(client)?.Holds(condition) != false;
        _travels.MayTakeExit = (client, condition) => _quests.QuestionsOf(client)?.AllowsStoryExit(condition) ?? false;
        world.Parting = _residents.PartAsync;
        _devices.Story = _residents.TouchAsync;
        _uses.Story = _residents.UsedItemAsync;
        _residents.ShowTouchAsync = _devices.ShowAsync;
        _scenery.Reveals = _residents.Reveals;
        _scenery.Stages(people.Reveals);
        _scenery.Clock = clock ?? DefaultClock;
        _scenery.FallAsync = (client, fall) => _residents.DoAsync(client, fall);
        _scenery.Holds = (client, condition) => _quests.QuestionsOf(client)?.Holds(condition) == true;
        _residents.RefreshAsync = _scenery.RefreshAsync;
        _population.Looked = async client =>
        {
            await _fights.LookAsync(client);
            await _residents.LookAsync(client);
        };
        _fights.Found = _residents.FindAsync;
        (_residents.TakeAsync, _residents.GiveAsync) = (async (client, wanted, kamas) => await _quests.HandOverAsync(client, wanted, kamas), (client, item, quantity) => _items.GiveAsync(client, item, quantity));
        looks.Emoted = async (client, emote) =>
        {
            await _quests.EmotedAsync(client, emote);
            await _residents.EmotedAsync(client, emote);
        };
        _residents.TravelAsync = (client, place) => world.TravelAsync(client, place);
        _residents.CopyAfter = world.Copies.After;
        _residents.AddTo(_handlers);
        _pacts = new PactHandler(storage.Pacts, _items, _scenery, _population, clock ?? DefaultClock, log)
        {
            GuildOf = nations.GuildOf, PartyOf = client => _parties.With(client), IsFighting = _fights.IsFighting,
        };
        _pacts.AddTo(_handlers);
        (_items.TellWorthAsync, _items.ChestChanged, _guilds.WorthOf) = (_pacts.TellWorthAsync, _chests.Forget, _pacts.WorthOf);
        var prizes = new PrizeHandler(storage.Prizes, _items, log) { EarnAsync = (client, amount) => _quests.EarnAsync(client, amount), HonourAsync = _pacts.HonourAsync };
        ladders.SettleAsync = (client, month) => client.Character is { } character && !client.IsSimulated && _seasons.Settle(character.Id, month) ? prizes.TellAsync(client) : Task.CompletedTask;
        ladders.ChestsAsync = client => ChestsAsync(client, prizes, (clock ?? DefaultClock).GetUtcNow());
        prizes.AddTo(_handlers);
        world.Arrivals.Add(client => settings.HasShop ? Task.CompletedTask : prizes.TellKeyAsync(client));
        async Task<bool> GivePresentAsync(WakfuConnection to, int kind, int quantity)
        {
            if (_items.Book?.Items.ContainsKey(kind) != true || to.Character is not { } character)
                return false;
            prizes.Add(new Protocol.Messages.Prize(0, character.Id, Protocol.Messages.PrizeOrigin.Staff, 0, [(kind, quantity)]));
            await prizes.TellAsync(to);
            return true;
        }

        _crafts.Bonus = (client, action, craft) => _states!.ForWork(client, action, craft) + (_items.Effects?.ForWork(client.Builds?.Worn.Select(each => each.Item) ?? [], action, craft) ?? 0);

        if (settings.Store is { } shop)
        {
            _shop = new Shop.CatalogHost(asked => Task.FromResult(settings.HasShop ? shop.Exchange(asked) : null), file => _art?.Get(file), listens: false, names: (item, language) => _items.Names?.Of(item, language) ?? "",
                speaks: shop.LanguageOf);
            _gifts = new Shop.GiftHandler(shop, _items, log);
            _gifts.AddTo(_handlers);
            _send = async (account, item, quantity) =>
            {
                if (_items.Book?.Items.ContainsKey(item) != true || quantity is < 1 or > Shop.ShopWallet.MostSent)
                    return false;
                shop.Send(account, item, quantity);
                if (shop.Online(account) is { } here)
                {
                    await _gifts.TellAsync(here);
                    await StaffCommands.SayAsync(here, Texts.SentWaits(here.Language));
                }
                return true;
            };
            world.Arrivals.Add(client => client is { Greeted: false, IsSimulated: false, Account: { } account } && shop.HasSent(account.Id)
                ? StaffCommands.SayAsync(client, Texts.SentWaits(client.Language)) : Task.CompletedTask);
            _hasShop = () => settings.HasShop;
            shop.ServerId = settings.ServerId;
            _items.SharedSeeds = shop.InventorySeeds;    // it says none while they are off, which the operator changes with the server going
            shop.BaseSlots = () => settings.Rules().CharactersPerAccount;
            shop.Online = account => _population.Everybody().FirstOrDefault(each => !each.IsSimulated && each.Account?.Id == account);
            _chests.ExtraTabs = account => settings.HasShop ? shop.Benefits(account).Vault : 0;
            async Task ShowPurchases(WakfuConnection client)
            {
                if (!settings.HasShop || client.IsSimulated || client.Character is not { } hero) return;
                if (shop.Ascension) await shop.ShowBalanceAsync(client, remind: true);
                if (client.Character?.Id == hero.Id)
                    await _gifts.TellAsync(client);
            }
            shop.Notify = ShowPurchases;
            world.Arrivals.Add(client => client.Greeted || !settings.HasShop || !shop.Ascension ? Task.CompletedTask : shop.ShowBalanceAsync(client, remind: true));
        }
        _states = new WorldStates(_population) { Traits = storage.Traits, Clock = clock ?? DefaultClock, IsFighting = _fights.IsFighting, Holds = (client, when) => _quests.QuestionsOf(client)?.Holds(when) != false };
        new ShortcutHandler(storage.Shortcuts, characters).AddTo(_handlers);
        var faster = new SecondaryBonus(characters, storage.Traits);
        faster.AddTo(_handlers);
        (world.ShortcutsOf, world.LearnsFaster, _fights.FactorOf, _quests.FactorOf) = (storage.Shortcuts.Of, faster.IsWanted, faster.Of, faster.Of);
        _decks = new DeckHandler(_fights, _builds, log);
        _decks.AddTo(_handlers);
        new ReportHandler(_population, log).AddTo(_handlers);
        _devices.PutState = (client, state) => _states.PutAsync(client, state, WorldStates.AnyRow);
        DeathHandler deaths = _deaths = new DeathHandler(characters, storage.Traits, _items, world, _population, _scenery, _walks, _states, log) { Start = settings.Start, ArrivalOf = _quests.ArrivalOf };
        deaths.AddTo(_handlers);
        (world.PhoenixOf, _devices.LinkAsync) = (deaths.PhoenixOf, deaths.LinkAsync);
        _fights.Lost = client => _battles!.IsIn(client) ? Task.CompletedTask : deaths.BeatenAsync(client); // the battles have their own way back
        _fights.Rests = async client =>
        {
            await _gobgobs.RestAsync(client);
            await deaths.RestAsync(client);
            if (!deaths.IsDead(client))
                await pets.RideAgainAsync(client);
        };
        deaths.Stands = pets.RideAgainAsync;
        world.Arrivals.Add(client => deaths.IsDead(client) ? Task.CompletedTask : pets.RideAgainAsync(client)); // back at the statue
        _fights.IsDead = deaths.IsDead;
        var consumables = new Consumables(_items, _quests, _states, log) { IsDead = deaths.IsDead };
        consumables.AddTo(_handlers);
        _handlers["AutoHealRequest"] = async (client, body) =>
        {
            body.Long();
            if (body.Bool() && await consumables.CureAsync(client, DeathHandler.Weakness))
                await _fights.CureAsync(client, DeathHandler.Weakness);
        };
        WeatherHandler weather = _weather = new WeatherHandler(clock ?? DefaultClock) { Rules = settings.Rules };
        weather.AddTo(_handlers);
        LandHandler lands = _lands = new LandHandler(storage.Lands, nations, _items, _population, _states, clock ?? DefaultClock, log) { IsFighting = client => client.Changes || _fights.IsFighting(client), ProtectorsIn = _residents.ProtectorsIn, ForecastOf = weather.ForecastOf };
        weather.ChangeOf = lands.ChangeOf;
        lands.AddTo(_handlers);
        nations.HoldingOf = lands.HoldingOf;
        _items.FromLands = lands.BonusOf;
        _crafts.Conditions = lands.Conditions;
        nations.NationAt = lands.NationAt;
        _fights.Acts = (client, kind) => client.Character is { Place: var where } ? nations.BreakAsync(client, lands.NationAt(where), kind) : Task.CompletedTask;
        _crafts.Citizenship = (client, nation, kind) => nations.BreakAsync(client, nation, kind);
        _crafts.Weighs = (client, change) => world.WeighAsync(client, change, []);
        nations.GaugeOf = character => WakfuGauge.Of(world.GaugeOf(character));
        _quests.GaugeOf = character => (int)(WakfuGauge.Of(world.GaugeOf(character)) * 100);
        _exchanges.Traded = nations.TradeAsync;
        (_market.RuledTax, _market.Taxed) = (lands.TaxOn, lands.Collect);
        (_challenges.Bought, _fights.Hunts) = (lands.ComingUp, lands.HuntAsync);
        _ecosystems.Looked = async (client, here, living) =>
        {
            await lands.LookAsync(client, here, living);
            await weather.LookAsync(client);
        };
        BattleHandler battles = _battles = new BattleHandler(storage.Nations, prizes, world, _population, _scenery, _states, clock ?? DefaultClock, log)
        {
            Home = settings.Start, IsFighting = _fights.IsFighting, MeetAsync = _fights.MeetAsync,
            Won = (client, nation, side) => nations.BreakAsync(client, nation, LawKind.WinBattle, side),
            Conquered = async (protector, nation) =>
            {
                _residents.Give(protector, nation);
                await nations.ConquerAsync(protector, nation);
                await lands.TellTaxesAsync(protector);
            },
        };
        nations.GiveTerritoryAsync = battles.Conquered;
        PrisonHandler prisons = _prisons = new PrisonHandler(storage.Nations, nations, storage.Traits, _items, world, _travels, _states, clock ?? DefaultClock, log) { NationAt = lands.NationAt };
        (_residents.GiveUpAsync, _residents.NationLeft) = (prisons.GiveUpAsync, nations.LeftAsync);
        _uses.LeaveNation = nations.LeaveAsync;
        nations.Lost = client => _pacts!.ForgetAsync(client);
        (nations.CellOf, deaths.CellOf, world.Keeps, machines.Broke) = (prisons.CellOf, prisons.PlaceOf, prisons.Keeps, prisons.BrokeAsync);
        // The field of a battle has no way out but its own button, and who comes back to one is meant to be there.
        world.Freed = (client, character) => prisons.PlaceOf(character) ?? (battles.IsField(character.Place.World) ? character.Place : _travels.WayIn(client, character.Place)) ?? deaths.PlaceOf(character);
        // An outlaw cannot open its bag, nor go into those of others, in the land of who wants it.
        bags.IsAway = client => _ranches.IsIn(client) || prisons.IsPrisoner(client) || (client.Character is { } character && nations.IsOutlaw(character.Id, lands.NationAt(character.Place)));
        WakfuHandler played = _handlers["SceneMomentRequest"];
        _handlers["SceneMomentRequest"] = async (client, body) =>
        {
            byte[] said = body.Rest();
            await played(client, new WireReader(said));
            await prisons.PlayedAsync(client, new WireReader(said).Int());
            await _fights.ScenePlayedAsync(client, new WireReader(said).Int());
        };
        battles.AddTo(_handlers);
        _fights.Begun = async group =>
        {
            await doors.BegunAsync(group);
            await battles.BegunAsync(group);
            await _interventions!.BegunAsync(group);
        };
        _devices.Did = async (client, element, action) =>
        {
            if (_doors.Wakes(client, element) is not null)
                await _doors.CallAsync(client, element);
            await battles.DidAsync(client, element, action);
            if (element.Id == 20428 && action == 249)
                await _scenery.RefreshAsync(client);
        };
        _fights.MayAttack = (one, other) => battles.IsIn(one) ? battles.MayAttack(one, other) : _pacts.MayAttack(one, other) || prisons.MayArrest(one, other);
        _fights.MayHunt = (client, group) => battles.MayHunt(client, group) && doors.CanFight(group);
        _fights.Fought = async (id, winners, losers) =>
        {
            if (await battles.FoughtAsync(winners, losers))
                return;
            foreach (WakfuConnection outlaw in await prisons.ArrestAsync(winners, losers))
                await deaths.BeatenAsync(outlaw);
            // An arrest is real, but simulated opponents must not create farmable
            // merit, enter the human ladder or share in pact spoils.
            await _pacts.FoughtAsync(id, [.. winners.Where(each => !each.IsSimulated)], [.. losers.Where(each => !each.IsSimulated)]);
        };
        Func<WakfuConnection, IReadOnlyList<Challenger>> followers = _fights.FollowersOf;
        _fights.FollowersOf = client => battles.IsIn(client) ? [] : followers(client);
        _fights.Fell = async client =>
        {
            await pets.FellAsync(client);
            await battles.FallAsync(client);
        };
        _scenery.Reveals = (client, element) => _residents.Reveals(client, element) || battles.Reveals(client, element);
        Func<WakfuCharacter, Place> back = world.Back;
        world.Back = character => HavenWorld.GuildOf(character.Place.World) is not null ? _havens.Back(character) : battles.Back(character) is var place && place != character.Place ? place : back(character);
        world.Coming = async (client, place) =>
        {
            await _ranches.ComingAsync(client, place);
            await callings.PartAsync(client, place.World);
            await battles.ComingAsync(client, place);
            await _havens.ComingAsync(client, place);
        };
        world.Parting = async client =>
        {
            await _residents.PartAsync(client);
            await battles.PartAsync(client);
            await _havens.PartAsync(client);
            await bags.PartAsync(client);
            await callings.PartAsync(client, client.Character?.Place.World ?? 0);
        };
        _fights.ShareAsync = _crafts.ShareAsync = _pacts.ShareAsync;
        world.Before = async client =>
        {
            if (client.Character is { } character)
            {
                await battles.ComingAsync(client, character.Place);
                await _havens.ComingAsync(client, character.Place);
            }

            await _pacts.ComeAsync(client);
            await nations.ArriveAsync(client);
        };
        world.Rules = _quests.Rules = _crafts.Rules = _fights.Rules = settings.Rules;
        world.Arrivals.Add(nations.TellVoteAsync);               // once there is a chat to say it in, and before it is welcome
        world.Arrivals.Add(world.WelcomeAsync);
        world.Arrivals.Add(client => settings.Rules().RegenerationPotion && client is { IsSimulated: false, Belongings: { } belongings } && belongings.Count(DeathHandler.EndlessPotion) == 0
            ? _items.GiveAsync(client, DeathHandler.EndlessPotion, 1) : Task.CompletedTask);
        world.Arrivals.Add(_travels.TellOfDoorsAsync);
        world.Leaving = async client =>
        {
            await _pacts.StopAsync(client);
            await _crafts.LeaveAsync(client);
            await _callings.LeaveAsync(client);
            await _openOfferings.LeaveAsync(client);
            await machines.StandAsync(client);
        };
        world.Kept = _fights.TakeBackAsync;
        world.Jumped = _ecosystems.ArriveAsync;
        world.Arrivals.AddRange([_fights.ReturnAsync, _quests.TellRewardsAsync, _builds.ArriveAsync, companions.ArriveAsync, client => RejoinAsync(client, storage.Traits, companions), _pacts.ArriveAsync, ladders.ArriveAsync, _travels.ArriveAsync, _items.ArriveAsync, _crafts.ArriveAsync, _scenery.ArriveAsync, bags.ArriveAsync, prisons.ArriveAsync, battles.ArriveAsync, _havens.ArriveAsync, callings.ArriveAsync, _residents.ArriveAsync, _quests.ArrivedAsync, _quests.CatchUpAsync, _states.ArriveAsync, _states.RelicsAgainAsync, _quests.RestoreHuntsAsync, _ecosystems.ArriveAsync, _market.ArriveAsync, _chests.ArriveAsync, pets.ArriveAsync, _guilds.ArriveAsync, _friends.ArriveAsync, _manners.ArriveAsync]);
        _walks.Walked = async client =>
        {
            await _pacts.StopAsync(client);
            await _crafts.LeaveAsync(client);
            await _callings.LeaveAsync(client);
            await _openOfferings.LeaveAsync(client);
            await _looks.StopEmoteAsync(client);
            await _machines.StandAsync(client);
            if (client.Character is { Place.World: 1001 } leader && client.DigSite is { } site && _scenery.Elements is { } elements)
            {
                var result = site.Carry(leader.Id, client.Walk, elements.Of(1001), out var credited);
                if (result == DigSite.Result.Dropped)
                    await StaffCommands.SayAsync(client, Texts.DroppedRelic(client.Language));
                else if (result == DigSite.Result.Delivered)
                    await _quests.DoneAsync(client, [5332], credited!.Contains);
            }
            await _quests.ArrivedAsync(client);
            await _residents.WalkedAsync(client);
            await _travels.TellOfDoorsAsync(client);
            await _ecosystems.WalkedAsync(client);
            await _battles.WalkedAsync(client);
            await _battles.SteppedAsync(client);
        };
        _quests.HealAsync = _fights.HealAsync;
        (_guilds.HealAsync, _guilds.IsFighting) = (_fights.HealAsync, _fights.IsFighting);
        var choice = new CharacterHandler(settings, characters, storage.Builds, storage.Shortcuts, world, _items, looks, log) { Telling = _ranches.TellAsync, Clock = clock ?? DefaultClock };
        choice.AddTo(_handlers);
        _uses.ChangeLook = (client, what) => choice.ChangeAsync(client, what, async () =>
        {
            await LeaveAsync(client);
            client.StepOut();
        });
        _handlers["LeaveWorldRequest"] = async (client, _) =>
        {
            if (client is not { Account: { } account, Character: not null })
                return;
            await LeaveAsync(client, comesBack: true);
            client.StepOut();
            await choice.SendListAsync(client, account);
        };
        AddHeroes(characters, pets, ladders);
        _bots = new SimulatedPlayers(settings, simulated, _population, _fights, storage, _items, tell)
        {
            Battles = battles, Prisons = prisons, Crafts = _crafts, Council = nations, Market = _market, Minding = client => _minding.Value = client, Parties = _parties, Companions = _companions, Residents = _residents, Quests = _quests, Travels = _travels, Looks = _looks,
        };
        nations.BotsGovern = () => settings.Rules() is { SimulatedPlayers: true, SimulatedPolitics: true };
        var staff = new StaffCommands(world, _walks, _items, log, _population, looks, () => settings.HasShop ? settings.Store : null) { PresentAsync = GivePresentAsync, Battle = battles.Begin, Fighting = _fights.IsFighting, Challenges = _challenges };
        new ChatHandler(_population, staff)
        {
            SideOf = battles.SideOf, Recruit = _bots.RecruitAsync, Command = async (client, said) =>
                await HeroCommandAsync(client, said) ||
                said.Trim().Equals(".ogrines", StringComparison.OrdinalIgnoreCase) && settings is { HasShop: true, Store: { } storeWallet } &&
                await storeWallet.ShowBalanceAsync(client, remind: false) ||
                said.StartsWith(".ascension", StringComparison.OrdinalIgnoreCase) && settings is { HasShop: true, Store: { Ascension: true } wallet } &&
                await wallet.AscendAsync(client, said, _items, _builds, _quests, _companions,
                    _fights.IsFighting(client) || _fights.IsWatching(client) || _fights.IsDead(client) || _exchanges.IsExchanging(client)),
        }.AddTo(_handlers);
        new LoginHandler(
                settings, accounts, characters, choice, _key, new WorldTickets(clock ?? DefaultClock), log) { Moderates = staff.TakesTools, IsOpen = () => _hasWorlds || !settings.NeedsWorlds }
            .AddTo(_handlers);
    }

    public int Port { get; }

    /// <summary>The players that the server plays by itself.</summary>
    internal SimulatedPlayers Bots => _bots;
    internal MarketHandler Market => _market;

    /// <summary>For whoever plays against it from the same program.</summary>
    internal CraftHandler Crafts => _crafts;
    internal ItemHandler Items => _items;

    internal ChallengeHandler Challenges => _challenges;

    internal PactHandler Pacts => _pacts;

    internal DungeonDoors Doors => _doors;
    internal KeyedDoors Keyed => _keyed!;
    internal PowderSteles Steles => _powder!;
    internal CallingHandler Callings => _callings;
    internal InterventionHandler Interventions => _interventions;
    internal Residents Residents => _residents;
    internal Travels Travels => _travels;
    internal WorldEntry World => _world;
    internal (QuestHandler Quests, Population Population, FightHandler Fights, Residents Residents, NationHandler Nations, WorldEntry World, Scenery Scenery, Battles.BattleHandler Warfare) Parts => (_quests, _population, _fights, _residents, _nations, _world, _scenery, _battles);
    internal WorldStates States => _states;
    internal GuildHandler Guilds => _guilds;
    internal Crafts.ResourceFields? Fields => _crafts.Fields;
    internal RanchHandler Ranches => _ranches!;

    /// <summary>
    /// Takes the worlds from a client's folder: their ground, who and what there is in them and where it leads, and the
    /// spells to fight with. Before that every walk is believed, and there is nothing else.
    /// </summary>
    public void UseClient(string folder)
    {
        _world.Maps = _walks.Maps = new WorldMaps(folder) { Arrivals = _travels.ArrivalsIn };
        _walks.Rooms = new WorldRooms(folder);
        _travels.UseClient(folder);
        _scenery.Elements = new WorldElements(folder);
        _residents.Elements = _scenery.Elements;
        _residents.UseClient(folder);
        _pacts.UseClient();
        _nations.UseClient(folder);
        _prisons.UseClient(Prison.All(_scenery.Elements, _walks.Maps));
        _machines.UseClient(folder);
        _companions.Ranks = CompanyRank.All(folder);
        _steles.UseClient(folder);
        _fights.RiftGrounds = Placement.OfRifts(_content);
        _fights.Rifts = _machines.Rifts.Values.ToLookup(rift => rift.World).ToDictionary(same => same.Key, same => same.First());
        (_fights.WorldLoots, _fights.LootLists) = (WorldLoot.All(folder), LootList.All(folder));
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        _residents.FromAfar = kinds.Values.SelectMany(kind => kind.Actions.Where(action => !action.Near).Select(action => (kind.Id, (long)action.Id))).ToHashSet();
        var dungeons = new Dungeons(folder, _walks.Maps, kinds, _content);
        var territories = new Territories(folder, _walks.Maps, kinds, dungeons);
        _population.Monsters = new MonsterGroups(_walks.Maps, kinds, dungeons.InChambers(MonsterArea.Load(_content)))
        {
            Today = () => Jondo.Wakfu.Server.World.YearOfEvents.At(_clock.GetUtcNow().UtcDateTime, _settings.Rules().Calendar), Holds = _scenery.Holds, IsFighting = _fights.IsFighting, Dungeons = dungeons, Territories = territories, LivingStore = _living, Sides = DrawnSides.Load(_content),
            Beaten = async group =>
            {
                await _doors.BeatenAsync(group);
                await _callings.BeatenAsync(group);
                await _interventions.BeatenAsync(group);
                await _powder!.BeatenAsync(group);
            },
            Lost = group => _powder!.LostAsync(group),
            Dropped = (world, copy) =>
            {
                _doors.Forget(world, copy);
                _callings.Forget(world, copy);
                _interventions.Forget(world, copy);
                _keyed?.Forget(world, copy);
                _powder?.Forget(world, copy);
            },
        };
        var fields = new ResourceFields(folder, _walks.Maps, _scenery.Elements!, territories, _population, _clock) { Ground = _ground, OfQuests = NpcContent.Load(_content).Growths, Unmarked = OreStands.In(_content), Hatched = _population.Monsters.HatchAsync, TemperatureAt = _weather.TemperatureAt, RainAt = _weather.RainAt, Rules = _settings.Rules, HasSquareOf = _scenery.HasSquareOf };
        _residents.UseTerritories(territories, _walks.Maps, Keepers.Of(folder, [.. territories.All.Select(each => each.Protector.Id)], kinds),
            new ItemNames(folder, ItemNames.Monsters) is var people ? kind => people.Of(kind, "en") : null);
        _world.ProtectorsIn = _lands.SheetsIn;
        _crafts.UseClient(folder, fields);
        _walks.Growing = fields.InTheWay;
        _crafts.Collected = async (client, resource) =>
        {
            await _challenges.CollectedAsync(client, resource);
            await _battles.CollectedAsync(client, resource);
            await _lands.CollectAsync(client, resource);
            await _callings.CollectedAsync(client, resource);
            if (resource.Place.World == 713 && resource.Kind.Id == 544)
                await _scenery.RefreshAsync(client);
        };
        _residents.Touched = async (client, id, action) => await _havens.TouchAsync(client, id) || await _challenges.TouchedAsync(client, id, action)
            || await _fights.TryCryptAttackAsync(client, id, action) || await _fights.TryContestAsync(client, id, action);
        _challenges.Done = client => _residents.DoneAsync(client, "challenge");
        _residents.MonstersHere = place => _population.Monsters?.With(place) ?? [];
        _residents.MeetAsync = _fights.MeetAsync;
        _residents.StateOn = (actor, state, level) => _states!.On(actor, state, level);
        _residents.RaiseStateAsync = (client, state, level) => _states!.RaiseAsync(client, state, level);
        _residents.TakeStatesAsync = (client, states) => _states!.TakeAsync(client, states);
        _residents.AttackAsync = _fights.AttackAsync;
        _residents.PlayAsync = _fights.PuzzleAsync;
        _fights.Back = async client =>
        {
            await _residents.OutOfFightAsync(client);
            await _guilds.TellEffectsAsync(client);
            await _states!.AgainAsync(client);
            await _doors.GoOnAsync(client);
        };
        _quests.MonstersIn = _population.Monsters.Count;
        _fights.CameOut = (client, who, won, fell, kind) => _states!.Fought(client, who, won, fell, FightQuestions.ModelOf(kind));
        _fights.GroupBeaten = _challenges.BeatenAsync;
        _fights.GuildVictory = _guilds.VictoryAsync;
        _fights.Won = async (client, beaten, group) =>
        {
            await _world.WeighAsync(client, beaten.Count * WakfuGauge.Destroys, _heroes.With(client));
            await _battles.WonAsync(client, beaten, group);
            // A goal that is done by beating them can open a way out, with no deed of a story that would tell of it.
            if (group?.Area.Staged == true)
                await _scenery.RefreshAsync(client);
        };
        _battles.UseClient(folder, territories, _walks.Maps, fields);
        _callings.UseClient(folder, _content, fields);
        _interventions.UseClient(_content);
        _keyed?.UseClient(_content);
        _powder?.UseClient(_content);
        OpenFair(_walks.Maps!, fields);
        _openOfferings.UseClient(folder);
        _challenges.UseClient(folder, _content, territories, fields);
        _ecosystems.UseClient(territories, fields);
        // The quests of the territories take turns with nobody there as well, when there is nothing in the world to count.
        _challenges.Mood = protector => _population.Monsters.IsKept(territories.LandOf(protector).World, 0) ? HarvestConditions.MoodOf(protector, _ecosystems.Of(protector)) : _lands.LastMoodOf(protector);
        (_quests.TerritoryAt, _quests.MoodOf) = (territories.At, protector => _challenges.Mood(protector));
        _lands.UseClient(folder, territories, _ecosystems.Of, _challenges.Unlisted);
        _weather.UseClient(folder, territories);
        _ranches.UseClient(folder, _walks.Maps, fields);
        _bags.UseFields(fields);
        _bags.Tunes = Tunes.Read(folder);
        _scenery.Looks = new ElementLooks(folder);
        fields.IsTaken = cell => cell.Copy < 0 && _furniture.HasFloor(cell) == false;
        _havens.UseClient(folder, _walks.Maps);
        var spells = new SpellBook(folder);
        _world.Spells = _states.Spells = spells;
        _states.Upgrade();
        _items.UseClient(folder, spells);
        _fights.MimicLoot = MimicLoot.From(folder, _items.Book!.Items);
        _art = _items.Book is { } things ? new Shop.ShopArt(folder, things) : null;
        _seasons.Load(folder, _items.Book!);
        _furniture.UseClient(folder);
        string ours = ItemNames.TranslationsBy(_content);
        _landNames = new ItemNames(folder, ItemNames.Territories, ours);
        ItemNames names = _items.Names = _market.Names = _chests.Names = new ItemNames(folder, translations: ours);
        ItemNames ofDoors = new(folder, ItemNames.Teleporters, ours), ofQuests = new(folder, ItemNames.Quests, ours);
        (_travels.DoorName, _travels.QuestName, _travels.ItemName) = (ofDoors.Of, ofQuests.Of, names.Of);
        _builds.Spells = _decks.Spells = spells;
        _fights.Learning = _quests.Learning = new Learning { Spells = spells, Risen = _builds.RiseAsync };
        _quests.UseClient(folder);
        _almanax = new AlmanaxPage(folder, ours);
        if (_items.Book is { } goods)
            _market.UseGoods(goods, _crafts.Recipes, _crafts.FoundWith(kinds.Values), _quests.Book?.PaysForItems() ?? new Dictionary<int, double>());
        _devices.UseClient(folder);
        _uses.UseClient(folder);
        _looks.UseClient(folder);
        _builds.Abilities = new AbilityBook(folder);
        _world.Challengers = _companions.Challengers = _heroes.Challengers = _builds.Challengers = _fights.Challengers = Challengers.From(folder, _items.Effects!, _builds.Abilities, DrawnSides.Load(_content));
        _fights.Challengers.HelpOf = _challenges.HelpOf;
        _fights.Challengers.LastingOf = _quests.LastingOf = _states.LastingOf;
        _fights.Challengers.TimesStronger = () => _settings.Rules().Hardcore ? WakfuRules.HardcoreFactor : 1;
        _fights.Challengers.GobgobOf = _gobgobs.Of;
        _fights.Challengers.LineageLevelOf = (character, lineage) => PlayerQuestions.LineageLevel(_quests.LogOf(character), lineage);
        // Now that all of it is there; the simulated players sign in like anybody.
        _hasWorlds = true;
        _bots.UseClient(folder, _walks.Maps, territories, _scenery.Elements, _builds.Abilities);
    }

    private volatile bool _hasWorlds;

    /// <summary>Whatever the guilds have finished learning works at once, without waiting for the next look.</summary>
    public async Task LookAtGuildsAsync()
    {
        await _guilds.LookAsync();
        await _havens.LookAsync();
    }

    public void Start()
    {
        _accepting = AcceptAsync();
        _settling = _states.WatchAsync(_stop.Token);
        _bots.Start();
    }

    private AlmanaxPage? _almanax;

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                client.NoDelay = true;
                _ = ServeAsync(client);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException e)
            {
                _log($"a connection could not be taken: {e.SocketErrorCode}");
            }
        }
    }

    /// <summary>Whether somebody is here with that account, choosing a character or playing.</summary>
    public bool IsHere(long account) => _open.Keys.Any(client => client.Account?.Id == account);

    /// <summary>Cuts off whoever is here with that account.</summary>
    public void Disconnect(long account)
    {
        foreach (var client in _open.Keys.Where(client => client.Account?.Id == account).ToList()) client.HangUp();
    }

    private async Task ServeAsync(TcpClient socket)
    {
        using (socket)
        {
            if (await IsForPageAsync(socket))
            {
                bool ours = false;
                await QuietlyAsync(async () => ours = await Shop.HousePage.IsForMeAsync(socket.Client, _stop.Token));
                if (ours)
                    await QuietlyAsync(() => Shop.HousePage.ServeAsync(socket.GetStream(), _hasShop(), _stop.Token));
                else if (_shop is { } shop && _hasShop() && !await IsForAlmanaxAsync(socket))
                    await QuietlyAsync(() => shop.ServeAsync(socket, _stop.Token));
                else if (_almanax is { } almanax)
                    await QuietlyAsync(() => almanax.ServeAsync(socket.GetStream(), _stop.Token));
                return;
            }

            var client = new WakfuConnection(socket, _profile);
            (_open[client], _minding.Value) = (0, client);
            try
            {
                while (await client.ReadAsync(_stop.Token) is { } frame)
                    await AnswerAsync(client, frame);
            }
            catch (InvalidDataException)
            {
                // The client tries an encrypted link first and falls back to a plain one when it is hung up on.
            }
            catch (CryptographicException)
            {
                _log("a login was not locked with our key");
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }
            catch (Exception e)
            {
                _log($"connection dropped: {e}");
            }
            finally
            {
                client.Lost = true;
                _open.TryRemove(client, out _);
                await LeaveAsync(client);
            }
        }
    }

    /// <summary>The shop of the client, whose pages it asks for at the address of the game as well; null when nothing keeps its purses.</summary>
    private Shop.CatalogHost? _shop;
    private Func<bool> _hasShop = () => false;
    private Shop.GiftHandler? _gifts;
    private Shop.ShopArt? _art;

    private async Task<bool> IsForAlmanaxAsync(TcpClient socket)
    {
        bool almanax = false;
        await QuietlyAsync(async () => almanax = await AlmanaxPage.IsForMeAsync(socket.Client, _stop.Token));
        return almanax;
    }

    private async Task<bool> IsForPageAsync(TcpClient socket)
    {
        bool page = false;
        await QuietlyAsync(async () => page = await AlmanaxPage.IsAskedAsync(socket.Client, _stop.Token));
        return page;
    }

    /// <summary>Does something with a connection that may be lost meanwhile, which is no matter.</summary>
    private static async Task QuietlyAsync(Func<Task> what)
    {
        try
        {
            await what();
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    /// <summary>The character of a player goes out of the world, and whatever it was doing is over.</summary>
    /// <param name="comesBack">Whether it is only for choosing a character: whoever is in a fight keeps its place there.</param>
    private async Task LeaveAsync(WakfuConnection client, bool comesBack = false)
    {
        if (client is { IsSimulated: true, Character: { } simulated })
            _characters.Keep(simulated);                 // its walks are not kept one by one
        _world.Remember(client);
        await _crafts.LeaveAsync(client);
        await _callings.LeaveAsync(client);
        await _openOfferings.LeaveAsync(client);
        await _machines.StandAsync(client);
        await _exchanges.LeaveAsync(client);
        await _parties.LeaveAsync(client);
        _guildChests.Close(client);
        _deaths.Leave(client);
        await _guilds.LeaveAsync(client);
        await _friends.LeaveAsync(client);
        _manners.Leave(client);
        _pacts.Forget(client);
        await _bags.QuitAsync(client);
        _prisons.Quit(client);
        _states.Count(client, []);
        await _battles.PartAsync(client);
        _scenery.Forget(client);
        _quests.Forget(client);
        bool fights = comesBack && _fights.IsFighting(client);
        if (fights)
            await _population.LeaveAsync(client);        // while it is still known to fight, for its companions to go on seeing it
        await (client.Lost ? _fights.DropAsync(client) : fights ? _fights.StepOutAsync(client) : _fights.LeaveAsync(client));
        _fights.Forget(client);
        if (!fights)
            await _population.LeaveAsync(client);
    }

    private async Task AnswerAsync(WakfuConnection client, Frame frame)
    {
        string? name = _profile.NameOf(frame.Opcode);
        if (name is null || !_handlers.TryGetValue(name, out WakfuHandler? handler))
        {
            _log($"nobody answers {name ?? "message"} {frame.Opcode} ({frame.Body.Length} bytes)");
            return;
        }

        try
        {
            await handler(client, new WireReader(frame.Body) { Ahead = client.Ahead });
        }
        catch (Exception e) when (e is not (IOException or OperationCanceledException or ObjectDisposedException or CryptographicException)
            && (client.InWorld || e is not InvalidDataException))
        {
            _log($"{name} failed: {e}");                 // a fault of ours; the player goes on playing
        }
    }

    public async ValueTask DisposeAsync()
    {
        _shop?.Dispose();
        await _bots.DisposeAsync();                      // they say goodbye while there is somebody to hear it
        foreach (WakfuConnection client in _open.Keys)
            _prisons.Quit(client);                       // what they have served is not lost with the server
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        await _settling;
        await _challenges.DisposeAsync();
        await _battles.DisposeAsync();
        await _havens.DisposeAsync();
        await _ecosystems.DisposeAsync();
        await _ranches.DisposeAsync();
        await _nations.DisposeAsync();
        if (_population.Monsters is { } monsters)
            await monsters.DisposeAsync();
        await _parties.DisposeAsync();
        await _guilds.DisposeAsync();
        if (_crafts.Fields is { } fields)
            await fields.DisposeAsync();
        _key.Dispose();
        _stop.Dispose();
    }
}
