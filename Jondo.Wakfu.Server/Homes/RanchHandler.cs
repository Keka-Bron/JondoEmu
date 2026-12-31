using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Jondo.Unity.Core;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>The haven places: islands where one puts fences, kennels and feeders, and breeds creatures that give things.</summary>
public sealed partial class RanchHandler(IWakfuRanches store, WorldEntry worlds, ItemHandler items, Population population, TimeProvider clock, Action<string> log) : IAsyncDisposable
{
    /// <summary>The client's own limits, by the names of its settings: how many creatures fit in an island and in the reserve, and how often they do something.</summary>
    private const int InAnIsland = 5, InReserve = 100;

    private static readonly TimeSpan Between = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long the creatures of a ranch stay in it with its owner away before they go back to the reserve, where they get no older: "about two
    /// days" without a visit, in the words of its makers. The client has a limit of 3 idle cycles among its settings, and does nothing with it.
    /// </summary>
    internal static readonly TimeSpan Unvisited = TimeSpan.FromDays(2);

    /// <summary>How often a visit that goes on is written down.</summary>
    private static readonly TimeSpan VisitKept = TimeSpan.FromMinutes(5);

    /// <summary>Ours: how many cycles a creature lives.</summary>
    private const int Lifetime = 30;

    /// <summary>The weeds and the rocks of the client: those of the island by the door, and those of the others.</summary>
    private static readonly int[] Near = [857, 858], Far = [859, 860];

    /// <summary>What a creature leaves behind: more often when it is well fed, and worse when it is not.</summary>
    private const int Dung = 862, Vomit = 863;

    /// <summary>
    /// Ours: how much litter comes each day and up to how much there is, once the first has been cleared; and how much of anything a creature
    /// bears in its paddock.
    /// </summary>
    private const int EachDay = 3, AtMost = 40, Bearable = 6;

    /// <summary>Ours: how much litter an island nobody has been to has, as the picture in the client's guide shows; its powder is for the first buildings.</summary>
    internal int AtFirst { get; set; } = 80;

    private const int MostLooks = 32, MostPieces = 8;

    /// <summary>How the pieces of a feeder or a trough are.</summary>
    private const short Empty = 1, Full = 2;

    private const int LongestName = 25, FarthestWalk = 6, BehaviourTime = 5000;

    /// <summary>The numbers of the labels of what is done with a dead creature, and of calling a living one.</summary>
    private const int Bury = 484, Cry = 485, Call = 459;

    private const int Walks = 1, PlaysWithPlayer = 3, Eats = 4, Drinks = 5, PlaysWithAnother = 6, Fights = 7, PlaysAlone = 9, Sleeps = 10;

    /// <summary>How near a creature has to be of a player to play with it.</summary>
    private const int Beside = 2;

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<long, DateTimeOffset> _busy = new();

    /// <summary>When the last gesture of each character began.</summary>
    private readonly ConcurrentDictionary<long, DateTimeOffset> _gestures = new();
    private readonly Random _luck = new();
    private Task _living = Task.CompletedTask;
    private IReadOnlyDictionary<int, RanchKind> _ranches = new Dictionary<int, RanchKind>();
    private IReadOnlyDictionary<int, RanchBuilding> _buildings = new Dictionary<int, RanchBuilding>();
    private IReadOnlyDictionary<int, RanchCreature> _creatures = new Dictionary<int, RanchCreature>();
    private IReadOnlyDictionary<int, BuildingShape> _shapes = new Dictionary<int, BuildingShape>();
    private IReadOnlyDictionary<int, LootList> _loot = new Dictionary<int, LootList>();
    private WorldMaps? _maps;
    private ResourceFields? _fields;

    public void UseClient(string folder, WorldMaps maps, ResourceFields fields)
    {
        _fields = fields;
        fields.Kept = place => KindAt(place) is { } kind && store.Of(-place.Copy).Ranches.GetValueOrDefault(kind.Id) is { } ranch
            ? [.. ranch.Growing.Select(each => fields.Restore(each.Kind, place with { X = each.X, Y = each.Y }, each.Step, each.GrowsAt, each.Planted, each.Rolled)).OfType<GrowingResource>()] : [];
        fields.Changed = KeepGrowing;
        (_ranches, _buildings, _creatures, _shapes, _loot) = (RanchKind.All(folder), RanchBuilding.All(folder), RanchCreature.All(folder), BuildingShape.All(folder), LootList.All(folder));
        _maps = maps;
        _living = LiveAsync();
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["RanchEnterRequest"] = (client, body) => EnterAsync(client, body.Int());
        handlers["RanchLeaveRequest"] = (client, _) => LeaveAsync(client);
        handlers["RanchBuildRequest"] = (client, body) => BuildAsync(client, RanchBuildRequest.Read(body));
        handlers["RanchMoveRequest"] = (client, body) => MoveAsync(client, RanchMoveRequest.Read(body));
        handlers["RanchDestroyRequest"] = (client, body) => DestroyAsync(client, body.Long());
        handlers["RanchFillRequest"] = (client, body) => FillAsync(client, body.Long(), body.Int(), body.Int());
        handlers["RanchEmptyRequest"] = (client, body) => EmptyAsync(client, body.Long());
        handlers["RanchBuildingsSeen"] = (_, _) => Task.CompletedTask;
        handlers["CreaturePutRequest"] = (client, body) => PutAsync(client, body.Long(), body.Int(), body.Int());
        handlers["CreatureTakeRequest"] = (client, body) => TakeAsync(client, body.Long());
        handlers["CreatureNameRequest"] = (client, body) => RenameAsync(client, body.Long(), body.ShortText());
        handlers["CreatureFreeRequest"] = (client, body) => FreeAsync(client, body.Long());
        handlers["CreatureCareRequest"] = (client, body) => CareAsync(client, body.Long(), body.Int());
        handlers["RanchCollectRequest"] = (client, body) =>
        {
            long? creature = body.Bool() ? body.Long() : null;
            return CollectAsync(client, reward => creature is null || reward.Creature == creature);
        };
        handlers["RanchRewardRequest"] = (client, body) =>
        {
            RanchRewardRequest asked = RanchRewardRequest.Read(body);
            return CollectAsync(client, reward => asked.Rewards.Contains(reward.Uid));
        };
    }

    private RanchKind? KindAt(Place? place) => place is { Copy: < 0 } there ? _ranches.Values.FirstOrDefault(ranch => ranch.World == there.World) : null;

    /// <summary>Whether somebody is in a ranch.</summary>
    public bool IsIn(WakfuConnection client) => KindAt(client.Character?.Place) is not null;

    /// <summary>Whether somebody is in one of its own ranches.</summary>
    public bool IsMine(WakfuConnection client) => IsAtHome(client, out _);

    private bool IsAtHome(WakfuConnection client, out RanchKind kind) =>
        (kind = KindAt(client.Character?.Place)!) is not null && client.Character!.Place.Copy == HavenBag.CopyOf(client.Character.AccountId);

    private IEnumerable<WakfuConnection> In(RanchKind kind, long account) =>
        population.Everybody().Where(each => each.Character?.Place is { } place && place.World == kind.World && place.Copy == HavenBag.CopyOf(account)).ToList();

    private async Task TellAsync(RanchKind kind, long account, params IToClient[] news)
    {
        foreach (WakfuConnection each in In(kind, account))
            foreach (IToClient what in news)
                await each.SendAsync(what);
    }

    /// <summary>Tells a player of its creatures and ranches when it comes into the game, or into one of them.</summary>
    public async Task TellAsync(WakfuConnection client)
    {
        if (client.Account is not { Id: var account } || _ranches.Count == 0)
            return;
        KnownRanches known;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            foreach (int ranch in book.Ranches.Keys.ToList())
                Settle(book, _ranches[ranch], comes: false);
            store.Save(book);
            known = new KnownRanches([.. book.Creatures.Select(creature => SheetOf(book, creature))], book.Gone, book.Ranches.ToDictionary(each => each.Key, each => SheetOf(book, _ranches[each.Key])), book.Known);
        }

        await client.SendAsync(known);
    }

    private async Task EnterAsync(WakfuConnection client, int ranch)
    {
        if (client.Character is not { } character)
            return;
        if (!_ranches.TryGetValue(ranch, out RanchKind? kind) || items.IsBusy(client) || client.Run is not null || !HasKey(client, kind))
        {
            await client.SendAsync(new RanchOpened(false));
            return;
        }

        lock (_gate)
        {
            RanchBook book = store.Of(character.AccountId);
            if (!IsRanch(character.Place.World))
                book.Outside = worlds.Back(character) with { Copy = 0 };
            if (!book.Ranches.ContainsKey(ranch))
                book.Ranches[ranch] = new Ranch();
            Settle(book, kind, comes: true);
            store.Save(book);
        }

        await LitterAsync(kind, character.AccountId);

        if (character.Place.World == HavenBag.World)
            await client.SendAsync(new HavenBagLeft());
        await worlds.TravelAsync(client, new Place(kind.World, kind.X, kind.Y, AltitudeAt(kind, kind.X, kind.Y)) { Copy = HavenBag.CopyOf(character.AccountId) });
        await client.SendAsync(new RanchOpened(true));
        log($"character {character.Id} goes into ranch {ranch}");
    }

    /// <summary>The numbers with which the client chooses in the menu of a door: to leave, or one ranch or another in their order.</summary>
    private const int Close = 18;

    private static readonly int[] Choices = [0, 31, 32, 33, 34, 35, 36, 37];

    /// <summary>Somebody uses a door of the ranches.</summary>
    /// <returns>Whether it was one.</returns>
    public async Task<bool> GoAsync(WakfuConnection client, WorldElement door, int action)
    {
        if (door.Kind is not (ElementKind.RanchDoor or ElementKind.RanchZaap))
            return false;
        if (action == Close)
            await LeaveAsync(client);
        else if (Array.IndexOf(Choices, action) is >= 0 and var chosen && _ranches.Values.OrderBy(ranch => ranch.Order).ThenBy(ranch => ranch.Id).ElementAtOrDefault(chosen) is { } kind)
            await EnterAsync(client, kind.Id);
        return true;
    }

    /// <summary>Tells a client all about the ranch it is going to.</summary>
    public async Task ComingAsync(WakfuConnection client, Place place)
    {
        if (KindAt(place) is not { } kind)
            return;
        if (client.Account?.Id == -place.Copy)
        {
            await TellAsync(client);
            await client.SendAsync(new RanchComing(-place.Copy, kind.World, null));
            return;
        }

        RanchSheet sheet;
        lock (_gate)
            sheet = SheetOf(store.Of(-place.Copy), kind);
        await client.SendAsync(new RanchComing(-place.Copy, kind.World, sheet));
    }

    private static bool HasKey(WakfuConnection client, RanchKind kind) =>
        Key().Match(kind.Needs) is not { Success: true } match || client.Belongings?.Count(int.Parse(match.Groups[1].Value)) > 0;

    private Task LeaveAsync(WakfuConnection client)
    {
        if (!IsIn(client))
            return Task.CompletedTask;
        long account = client.Character!.AccountId;
        if (IsAtHome(client, out RanchKind kind))
            lock (_gate)
            {
                RanchBook book = store.Of(account);
                if (book.Ranches.GetValueOrDefault(kind.Id) is { } ranch)
                {
                    ranch.Visited = clock.GetUtcNow();
                    store.Save(book);
                }
            }

        return worlds.TravelAsync(client, Outside(account));
    }

    private Place Outside(long account) => store.Of(account).Outside is { } outside && !IsRanch(outside.World) ? outside : new WakfuSettings().Start;

    private bool IsRanch(long world) => _ranches.Values.Any(ranch => ranch.World == world);

    /// <summary>Where a character that was in a ranch comes back to the game; null when it was in none.</summary>
    public Place? Back(Characters.WakfuCharacter character) => IsRanch(character.Place.World) ? Outside(character.AccountId) : null;

    private short AltitudeAt(RanchKind kind, int x, int y) => _maps?.At(kind.World, x, y).Where(ground => ground.Walkable).Select(ground => ground.Altitude).FirstOrDefault() ?? 0;

    /// <summary>Whether a cell of a ranch has floor, which its buildings and bridges change; null when they do not.</summary>
    public bool? HasFloor(WakfuConnection client, Place cell)
    {
        if (KindAt(cell) is not { } kind)
            return null;
        Ranch ranch = store.Of(-cell.Copy).Ranches.GetValueOrDefault(kind.Id) ?? new Ranch();
        foreach (PlacedBuilding building in ranch.Buildings)
            if (ShapeOf(building)?.CanWalk(building.X, building.Y, cell.X, cell.Y) is { } can)
                return can;
        return kind.Bridges.Where(bridge => ranch.Bridges.Contains(bridge.Id)).Any(bridge => _shapes.GetValueOrDefault(bridge.Look)?.CanWalk(bridge.X, bridge.Y, cell.X, cell.Y) == true) ? true : null;
    }

    private BuildingShape? ShapeOf(PlacedBuilding building) => _buildings.GetValueOrDefault(building.Kind) is { } kind ? ShapeOf(kind, building.Joined, building.Turn, building.Quantity > 0 ? building.Supply : -1) : null;

    private BuildingShape? ShapeOf(RanchBuilding kind, bool joined, int turn, int slot = -1) => kind.VersionFor(slot).ShapeOf(joined, turn) is { } shape ? _shapes.GetValueOrDefault(shape) : null;

    private IEnumerable<(int X, int Y)> CellsOf(PlacedBuilding building) => ShapeOf(building)?.CellsAt(building.X, building.Y) ?? [(building.X, building.Y)];

    private bool IsFence(Ranch ranch, int sort, (int X, int Y) cell, long except = 0) =>
        ranch.Buildings.Any(each => each.Uid != except && _buildings.GetValueOrDefault(each.Kind)?.Fence == sort && (each.X, each.Y) == cell);

    /// <summary>The paddocks of an island, by the sort of their fences.</summary>
    private List<PaddockSheet> PaddocksOf(RanchKind kind, Ranch ranch, int sector)
    {
        RanchSector? island = kind.Sectors.FirstOrDefault(each => each.Id == sector);
        return island is null ? [] : [.. ranch.Buildings.Where(each => each.Sector == sector && _buildings.GetValueOrDefault(each.Kind)?.Fence is not null)
            .GroupBy(each => _buildings[each.Kind].Fence!.Value)
            .SelectMany(fences => Paddocks.Of(fences.Key, island.Cells, fences.Select(each => (each.X, each.Y)).ToHashSet()))];
    }

    private static PaddockSheet? PaddockAt(IEnumerable<PaddockSheet> paddocks, int x, int y) => paddocks.FirstOrDefault(paddock => paddock.Inside.Contains((x, y)));

    /// <summary>The furniture there is in a copy of a ranch.</summary>
    public Func<long, long, IReadOnlyList<RanchPiece>> Furniture { get; set; } = (_, _) => [];

    /// <summary>The island a cell of a ranch is in; null when it is no ranch.</summary>
    public int? IslandAt(Place cell) => KindAt(cell) is { } kind ? SectorAt(kind, cell.X, cell.Y) : null;

    /// <summary>The floor of a cell of a ranch when nothing is built on it; null otherwise.</summary>
    public short? FreeFloorAt(Place cell) => KindAt(cell) is { } kind && kind.Sectors.Any(sector => sector.Has(cell.X, cell.Y))
        && _maps?.At(kind.World, cell.X, cell.Y).Any(ground => ground.Walkable) == true
        && store.Of(-cell.Copy).Ranches.GetValueOrDefault(kind.Id)?.Buildings.Any(building => CellsOf(building).Contains((cell.X, cell.Y))) != true
            ? AltitudeAt(kind, cell.X, cell.Y) : null;

    private static int SectorAt(RanchKind kind, int x, int y) => kind.Sectors.FirstOrDefault(sector => sector.Has(x, y))?.Id ?? 0;

    private CreatureSheet SheetOf(RanchBook book, Creature creature)
    {
        long paddock = -1;
        short altitude = 0;
        if (creature.Ranch is { } at && _ranches.GetValueOrDefault(at) is { } kind && book.Ranches.GetValueOrDefault(at) is { } ranch)
        {
            paddock = PaddockAt(PaddocksOf(kind, ranch, SectorAt(kind, creature.X, creature.Y)), creature.X, creature.Y)?.Uid ?? -1;
            altitude = AltitudeAt(kind, creature.X, creature.Y);
        }

        return new CreatureSheet(creature.Kind, creature.Uid, creature.Born.ToUnixTimeMilliseconds(), creature.Name)
        {
            Traits = TraitsOf(creature), Alive = creature.Alive, Home = creature.Ranch is { } home ? (home, paddock) : null, X = creature.X, Y = creature.Y, Altitude = altitude,
            Elapsed = !creature.Alive ? 0 : (long)(creature.Ranch is null ? creature.Grown : clock.GetUtcNow() - creature.Since).TotalMilliseconds,
        };
    }

    /// <summary>What a creature eats and how it is outside, how old it is, whether it is dirty and how it felt in its last cycle.</summary>
    private Dictionary<int, int> TraitsOf(Creature creature)
    {
        Dictionary<int, int> traits = (_creatures.GetValueOrDefault(creature.Kind)?.Traits ?? []).Where(trait => trait is < WellBeing.Worst or > WellBeing.Worst + WellBeing.Best).Distinct().ToDictionary(trait => trait, _ => 1);
        if (creature.Mood is { } mood)
            traits[WellBeing.Worst + mood] = 1;
        if (creature.Cycles > 0)
            traits[WellBeing.Age] = creature.Cycles;
        if (creature.Dirty)
            traits[WellBeing.Dirty] = 1;
        return traits;
    }

    /// <summary>The traits of a creature after a change, with those that it may have had before and are over.</summary>
    private CreatureTraits TraitNews(RanchKind kind, Creature creature)
    {
        Dictionary<int, int> traits = TraitsOf(creature);
        foreach (int trait in Enumerable.Range(WellBeing.Worst, WellBeing.Best + 1).Append(WellBeing.Dirty))
            traits.TryAdd(trait, 0);
        return new CreatureTraits(kind.World, creature.Uid, traits);
    }

    private RanchBuildingSheet SheetOf(PlacedBuilding building) =>
        new(building.Uid, building.Kind, LookOf(building).Id, new Turn(building.Joined, building.Turn), building.X, building.Y, HeldIn(building)?.Item ?? -1, building.Quantity) { Pieces = PiecesOf(building) };

    /// <summary>What there is in a building; null when it is empty.</summary>
    private RanchSupply? HeldIn(PlacedBuilding building) => building.Quantity > 0 ? _buildings[building.Kind].Supplies.FirstOrDefault(supply => supply.Slot == building.Supply) : null;

    private RanchBuildingVersion LookOf(PlacedBuilding building) => _buildings[building.Kind].VersionFor(building.Quantity > 0 ? building.Supply : -1);

    /// <summary>What there is to use in a building. Their numbers are below 0, where those of the maps are not, and others when it looks different.</summary>
    private List<RanchPiece> PiecesOf(PlacedBuilding building)
    {
        RanchBuildingVersion look = LookOf(building);
        return [.. (look.Parts.GetValueOrDefault((building.Joined, building.Turn)) ?? []).Select((part, at) =>
            new RanchPiece(-(building.Uid * MostLooks * MostPieces + look.Id * MostPieces + at), part.Model, building.Uid, building.Joined ? 0 : building.Turn, building.X + part.X, building.Y + part.Y, (short)part.Altitude) { State = building.Quantity > 0 ? Full : Empty })];
    }

    private static ElementsPut Put(IEnumerable<RanchPiece> pieces) =>
        new([.. pieces.Select(piece => (new ElementState(piece.Uid, piece.State) { Direction = (byte)piece.Direction, Blocks = true }, piece.Model, piece.X, piece.Y, piece.Altitude))]);

    /// <summary>What a client has to be told of the pieces of a building that was one way and is another.</summary>
    private IEnumerable<IToClient> PieceNews(PlacedBuilding? before, PlacedBuilding? after)
    {
        List<RanchPiece> old = before is null ? [] : PiecesOf(before), now = after is null ? [] : PiecesOf(after);
        if (old.SequenceEqual(now))
            yield break;
        if (old.Count > 0)
            yield return new ElementsGone([.. old.Select(piece => piece.Uid)]);
        if (now.Count > 0)
            yield return Put(now);
    }

    /// <summary>The pieces of the buildings of a ranch that are in some of its cells.</summary>
    public IEnumerable<IToClient> In(Place around, Func<Place, bool> where)
    {
        if (KindAt(around) is not { } kind || store.Of(-around.Copy).Ranches.GetValueOrDefault(kind.Id) is not { } ranch)
            return [];
        RanchPiece[] pieces = [.. ranch.Buildings.Where(building => _buildings.ContainsKey(building.Kind)).SelectMany(PiecesOf).Where(piece => where(around with { X = piece.X, Y = piece.Y }))];
        return pieces.Length > 0 ? [Put(pieces)] : [];
    }

    private RanchSheet SheetOf(RanchBook book, RanchKind kind)
    {
        Ranch ranch = book.Ranches.GetValueOrDefault(kind.Id) ?? new Ranch();
        IReadOnlyList<RanchPiece> furnished = Furniture(kind.World, HavenBag.CopyOf(book.Account));
        return new RanchSheet([.. kind.Sectors.Select(sector => new SectorSheet(sector.Id,
                [.. ranch.Buildings.Where(building => building.Sector == sector.Id && _buildings.ContainsKey(building.Kind)).Select(SheetOf)],
                PaddocksOf(kind, ranch, sector.Id).ToLookup(paddock => paddock.Fence),
                [.. book.Creatures.Where(creature => creature.Ranch == kind.Id && sector.Has(creature.X, creature.Y)).Select(creature => SheetOf(book, creature))],
                [.. ranch.Growing.Where(each => sector.Has(each.X, each.Y)).Select(each => (each.Kind, each.Step, each.X, each.Y))]) { Furniture = [.. furnished.Where(piece => sector.Has(piece.X, piece.Y))] })],
            ranch.Bridges, ranch.Rewards);
    }

    private long NewUid(RanchBook book) =>
        items.FreeUid(new HashSet<long>([.. book.Creatures.Select(each => each.Uid), .. book.Gone.Select(each => each.Uid), .. book.Ranches.Values.SelectMany(each => each.Buildings.Select(building => building.Uid).Concat(each.Rewards.Select(reward => reward.Uid)))]));

    // What grows

    private void KeepGrowing(Place place, IReadOnlyCollection<GrowingResource> all)
    {
        if (KindAt(place) is not { } kind)
            return;
        lock (_gate)
        {
            RanchBook book = store.Of(-place.Copy);
            Ranch ranch = book.Ranches.TryGetValue(kind.Id, out Ranch? known) ? known : book.Ranches[kind.Id] = new Ranch();
            ranch.Growing.Clear();
            ranch.Growing.AddRange(all.Select(each => new RanchGrowth(each.Kind.Id, each.Step, each.Place.X, each.Place.Y, each.GrowsAt, each.Planted, each.Rolled)));
            store.Save(book);
        }
    }

    /// <summary>Weeds and rocks come to the islands of a ranch: many before anybody has been there, and a few more each day.</summary>
    private async Task LitterAsync(RanchKind kind, long account)
    {
        int count, most;
        HashSet<(int, int)> kept;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            Ranch ranch = book.Ranches[kind.Id];
            int days = ranch.Littered is { } last ? (int)(clock.GetUtcNow() - last).TotalDays : 0;
            (count, most) = ranch.Littered is null ? (AtFirst, AtFirst) : (days * EachDay, AtMost);
            if (count == 0)
                return;
            ranch.Littered = ranch.Littered is { } before ? before + TimeSpan.FromDays(days) : clock.GetUtcNow();     // the rest of the day still counts
            store.Save(book);
            // Nothing grows by itself inside of a paddock: what its creatures leave there is another matter.
            kept = [.. ranch.Buildings.SelectMany(CellsOf), .. book.Creatures.Where(each => each.Ranch == kind.Id).Select(each => (each.X, each.Y)),
                .. kind.Sectors.SelectMany(sector => PaddocksOf(kind, ranch, sector.Id)).SelectMany(paddock => paddock.Inside)];
        }

        int door = SectorAt(kind, kind.X, kind.Y);
        foreach (RanchSector sector in kind.Sectors)
        {
            var place = new Place(kind.World, 0, 0, 0) { Copy = HavenBag.CopyOf(account) };
            int there = _fields!.In(place).Count(each => each.Kind.Kind == ResourceKind.Litter && sector.Has(each.Place.X, each.Place.Y));
            Place[] ground = [.. sector.Cells.Where(cell => !kept.Contains(cell)).Select(cell => _fields.FloorAt(place with { X = cell.X, Y = cell.Y })).OfType<Place>()];
            int[] sorts = sector.Id == door || kind.Sectors[0].Id == sector.Id && door == 0 ? Near : Far;
            int comes = Math.Max(0, Math.Min(count, most - there));
            for (int at = 0; at < sorts.Length; at++)
                await _fields.ScatterAsync(sorts[at], 1, ground, comes / sorts.Length + (at == 0 ? comes % sorts.Length : 0), _luck);
        }
    }

    /// <summary>What there is in a paddock that its creatures could do without, once it is too much.</summary>
    private static bool IsCrowded(Ranch ranch, PaddockSheet paddock) => ranch.Growing.Count(each => paddock.Inside.Contains((each.X, each.Y))) > Bearable;

    // Buildings

    /// <summary>Somebody learns to make the buildings of an item; false when it knew them all.</summary>
    public bool Knows(WakfuConnection client, IEnumerable<int> buildings) =>
        client.Character is { AccountId: var account } && store.Of(account).Known is var known && buildings.All(building => known.Contains(building) || !_buildings.ContainsKey(building));

    public async Task LearnAsync(WakfuConnection client, IEnumerable<int> buildings)
    {
        int[] news;
        lock (_gate)
        {
            RanchBook book = store.Of(client.Character!.AccountId);
            news = [.. buildings.Where(building => _buildings.ContainsKey(building) && !book.Known.Contains(building)).Distinct()];
            book.Known.AddRange(news);
            store.Save(book);
        }

        await client.SendAsync(new BuildingsLearnt(news));
    }

    private bool CanStandAt(RanchKind kind, Ranch ranch, RanchBook book, RanchBuilding building, BuildingShape shape, int sector, int x, int y, long except)
    {
        RanchSector? island = kind.Sectors.FirstOrDefault(each => each.Id == sector);
        List<(int X, int Y)> cells = [.. shape.CellsAt(x, y)];
        return island is not null && cells.All(cell => island.Has(cell.X, cell.Y) && _maps?.At(kind.World, cell.X, cell.Y).Any(ground => ground.Walkable) != false)
            && (building.Only.Count == 0 || building.Only.Contains(kind.Id))
            && !ranch.Buildings.Any(other => other.Uid != except && CellsOf(other).Any(cells.Contains))
            && !ranch.Growing.Any(each => cells.Contains((each.X, each.Y)))
            && !Furniture(kind.World, HavenBag.CopyOf(book.Account)).Any(piece => cells.Contains((piece.X, piece.Y)))
            && !book.Creatures.Any(creature => creature.Ranch == kind.Id && cells.Contains((creature.X, creature.Y)))
            && !In(kind, book.Account).Any(each => cells.Contains((each.Character!.Place.X, each.Character.Place.Y)));
    }

    /// <summary>Whether every creature of a ranch is still in the same paddock after a change.</summary>
    private bool KeepsCreatures(RanchKind kind, RanchBook book, Ranch before, Ranch after) =>
        book.Creatures.Where(creature => creature.Ranch == kind.Id).All(creature => SectorAt(kind, creature.X, creature.Y) is var sector
            && PaddockAt(PaddocksOf(kind, before, sector), creature.X, creature.Y)?.Uid == PaddockAt(PaddocksOf(kind, after, sector), creature.X, creature.Y)?.Uid);

    private void JoinFences(Ranch ranch)
    {
        for (int at = 0; at < ranch.Buildings.Count; at++)
            if (ranch.Buildings[at] is { Joined: true } fence && _buildings[fence.Kind].Fence is { } sort)
                ranch.Buildings[at] = fence with { Turn = _buildings[fence.Kind].VersionFor().JointFor(Paddocks.Joints(fence.X, fence.Y, cell => IsFence(ranch, sort, cell, fence.Uid))) };
    }

    private IEnumerable<IToClient> PaddockNews(RanchKind kind, Ranch ranch, int sector, int? fence) =>
        fence is { } sort ? [new PaddocksChange(kind.World, sector, sort, [.. PaddocksOf(kind, ranch, sector).Where(paddock => paddock.Fence == sort)])] : [];

    private async Task BuildAsync(WakfuConnection client, RanchBuildRequest asked)
    {
        if (!IsAtHome(client, out RanchKind kind) || !_buildings.TryGetValue(asked.Building, out RanchBuilding? building))
            return;
        long account = client.Character!.AccountId;
        List<IToClient> news = [];
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            if (!book.Known.Contains(building.Id))
                return;
            Ranch before = book.Ranches.GetValueOrDefault(kind.Id) ?? new Ranch(), ranch = before with { Buildings = [.. before.Buildings] };
            List<long> made = [];
            int sector = asked.Cells.Count > 0 ? SectorAt(kind, asked.Cells[0].X, asked.Cells[0].Y) : 0;
            foreach (var (x, y) in asked.Cells.Distinct())
            {
                bool joined = building.Fence is not null;
                int turn = joined ? building.VersionFor().JointFor(0) : asked.Turn.Value;
                if (ShapeOf(building, joined, turn) is not { } shape || !CanStandAt(kind, ranch, book, building, shape, sector, x, y, 0))
                    continue;
                long uid = NewUid(book);
                ranch.Buildings.Add(new PlacedBuilding(uid, building.Id, sector, joined, turn, x, y));
                made.Add(uid);
            }

            JoinFences(ranch);
            if (made.Count == 0 || !KeepsCreatures(kind, book, before, ranch) || (building.Fence is not null && PaddocksOf(kind, ranch, sector).Count > kind.Sectors.First(each => each.Id == sector).Paddocks))
                return;
            book.Ranches[kind.Id] = ranch;
            store.Save(book);
            news.Add(new RanchBuilt(kind.World, sector, [.. ranch.Buildings.Where(each => made.Contains(each.Uid)).Select(SheetOf)]));
            news.AddRange(PaddockNews(kind, ranch, sector, building.Fence));
            news.AddRange(ranch.Buildings.Where(each => made.Contains(each.Uid)).SelectMany(each => PieceNews(null, each)));
        }

        await TellAsync(kind, account, [.. news]);
    }

    private async Task MoveAsync(WakfuConnection client, RanchMoveRequest asked)
    {
        if (!IsAtHome(client, out RanchKind kind))
            return;
        long account = client.Character!.AccountId;
        List<IToClient> news = [];
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            if (book.Ranches.GetValueOrDefault(kind.Id) is { } before && before.Buildings.FindIndex(each => each.Uid == asked.Uid) is >= 0 and var at && _buildings.GetValueOrDefault(before.Buildings[at].Kind) is { } building)
            {
                PlacedBuilding old = before.Buildings[at];
                Ranch ranch = before with { Buildings = [.. before.Buildings] };
                PlacedBuilding moved = old with { X = asked.X, Y = asked.Y, Turn = old.Joined ? old.Turn : asked.Turn.Value };
                ranch.Buildings[at] = moved;
                JoinFences(ranch);
                if (ShapeOf(moved) is { } shape && CanStandAt(kind, ranch, book, building, shape, old.Sector, moved.X, moved.Y, old.Uid) && KeepsCreatures(kind, book, before, ranch))
                {
                    book.Ranches[kind.Id] = ranch;
                    store.Save(book);
                    news.Add(new RanchBuildingMoved(kind.World, old.Sector, old.Uid, SheetOf(ranch.Buildings[at])));
                    news.AddRange(PaddockNews(kind, ranch, old.Sector, building.Fence));
                    news.AddRange(PieceNews(old, ranch.Buildings[at]));
                }
            }
        }

        if (news.Count == 0)
            await client.SendAsync(new RanchBuildingMoved(kind.World, 0, asked.Uid, null));
        await TellAsync(kind, account, [.. news]);
    }

    private async Task DestroyAsync(WakfuConnection client, long uid)
    {
        if (!IsAtHome(client, out RanchKind kind))
            return;
        long account = client.Character!.AccountId;
        List<IToClient> news = [];
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            if (book.Ranches.GetValueOrDefault(kind.Id) is { } before && before.Buildings.Find(each => each.Uid == uid) is { } old)
            {
                Ranch ranch = before with { Buildings = [.. before.Buildings.Where(each => each.Uid != uid)] };
                JoinFences(ranch);
                if (KeepsCreatures(kind, book, before, ranch))
                {
                    book.Ranches[kind.Id] = ranch;
                    store.Save(book);
                    news.Add(new RanchBuildingGone(kind.World, old.Sector, uid));
                    news.AddRange(PaddockNews(kind, ranch, old.Sector, _buildings.GetValueOrDefault(old.Kind)?.Fence));
                    news.AddRange(PieceNews(old, null));
                }
            }
        }

        if (news.Count == 0)
            await client.SendAsync(new RanchBuildingGone(kind.World, 0, null));
        await TellAsync(kind, account, [.. news]);
    }

    /// <summary>Changes a building, and says so: all of it when it looks different, or only how much it holds.</summary>
    private List<IToClient> Change(RanchKind kind, Ranch ranch, long uid, Func<PlacedBuilding, PlacedBuilding> how)
    {
        int at = ranch.Buildings.FindIndex(each => each.Uid == uid);
        if (at < 0)
            return [];
        PlacedBuilding old = ranch.Buildings[at], now = ranch.Buildings[at] = how(old);
        return old.Quantity > 0 == now.Quantity > 0 && old.Supply == now.Supply ? [new RanchBuildingFilled(kind.World, uid, now.Quantity)]
            : [new RanchBuildingMoved(kind.World, now.Sector, uid, SheetOf(now)), .. PieceNews(old, now)];
    }

    private async Task FillAsync(WakfuConnection client, long uid, int item, int quantity)
    {
        if (!IsAtHome(client, out RanchKind kind) || quantity <= 0 || BuildingOf(client, kind, uid) is not { } building
            || _buildings[building.Kind].Supplies.FirstOrDefault(each => each.Item == item) is not { } supply || (building.Quantity > 0 && building.Supply != supply.Slot))
            return;
        quantity = Math.Min(quantity, supply.Most - building.Quantity);
        if (quantity > 0 && await items.TakeAsync(client, item, quantity))
            await ChangeAsync(client, kind, uid, each => each with { Supply = supply.Slot, Quantity = Math.Min(supply.Most, (each.Supply == supply.Slot ? each.Quantity : 0) + quantity) });
    }

    private Task EmptyAsync(WakfuConnection client, long uid) =>
        IsAtHome(client, out RanchKind kind) && BuildingOf(client, kind, uid) is { Quantity: > 0 } ? ChangeAsync(client, kind, uid, each => each with { Supply = -1, Quantity = 0 }) : Task.CompletedTask;

    private PlacedBuilding? BuildingOf(WakfuConnection client, RanchKind kind, long uid) =>
        store.Of(client.Character!.AccountId).Ranches.GetValueOrDefault(kind.Id)?.Buildings.Find(each => each.Uid == uid);

    private async Task ChangeAsync(WakfuConnection client, RanchKind kind, long uid, Func<PlacedBuilding, PlacedBuilding> how)
    {
        long account = client.Character!.AccountId;
        List<IToClient> news;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            news = Change(kind, book.Ranches[kind.Id], uid, how);
            store.Save(book);
        }

        await TellAsync(kind, account, [.. news]);
    }

    /// <summary>Whether a bridge of the ranch somebody is in is still to be built.</summary>
    public bool CanBridge(WakfuConnection client, int bridge) =>
        IsAtHome(client, out RanchKind kind) && kind.Bridges.Any(each => each.Id == bridge) && store.Of(client.Character!.AccountId).Ranches.GetValueOrDefault(kind.Id)?.Bridges.Contains(bridge) != true;

    /// <summary>A bridge comes up between two islands of the ranch somebody is in.</summary>
    public async Task BridgeAsync(WakfuConnection client, int bridge)
    {
        if (!IsAtHome(client, out RanchKind kind) || !kind.Bridges.Any(each => each.Id == bridge))
            return;
        long account = client.Character!.AccountId;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            Ranch ranch = book.Ranches.TryGetValue(kind.Id, out Ranch? known) ? known : book.Ranches[kind.Id] = new Ranch();
            if (ranch.Bridges.Contains(bridge))
                return;
            ranch.Bridges.Add(bridge);
            store.Save(book);
        }

        await TellAsync(kind, account, new RanchBridge(kind.World, bridge, true));
    }

    // Creatures

    public bool HasRoom(WakfuConnection client) => client.Character is { AccountId: var account } && store.Of(account).Creatures.Count(creature => creature.Ranch is null) < InReserve;

    /// <summary>One of the creatures of an item comes to somebody's reserve, with a name made up like those of the characters.</summary>
    public async Task AddAsync(WakfuConnection client, IReadOnlyList<int> kinds)
    {
        if (kinds.Where(_creatures.ContainsKey).ToList() is not { Count: > 0 } known)
            return;
        int kind = known[_luck.Next(known.Count)];
        Creature creature;
        lock (_gate)
        {
            RanchBook book = store.Of(client.Character!.AccountId);
            creature = new Creature(NewUid(book), kind, clock.GetUtcNow(), CharacterNames.MakeUp(_luck));
            book.Creatures.Add(creature);
            store.Save(book);
        }

        await client.SendAsync(new CreaturesChange(true, [SheetOf(new RanchBook(0), creature)]));
    }

    private async Task PutAsync(WakfuConnection client, long uid, int x, int y)
    {
        if (!IsAtHome(client, out RanchKind kind))
            return;
        long account = client.Character!.AccountId;
        CreatureSheet sheet;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            int at = book.Creatures.FindIndex(each => each.Uid == uid), sector = SectorAt(kind, x, y);
            if (at < 0 || book.Creatures[at] is not { Alive: true, Ranch: null } creature || book.Ranches.GetValueOrDefault(kind.Id) is not { } ranch || PaddockAt(PaddocksOf(kind, ranch, sector), x, y) is null
                || ranch.Buildings.Any(building => CellsOf(building).Contains((x, y))) || book.Creatures.Any(each => each.Ranch == kind.Id && (each.X, each.Y) == (x, y))
                || book.Creatures.Count(each => each.Ranch == kind.Id && SectorAt(kind, each.X, each.Y) == sector) >= InAnIsland)
                return;
            ranch.Visited = clock.GetUtcNow();
            book.Creatures[at] = creature = creature with { Ranch = kind.Id, X = x, Y = y, Since = clock.GetUtcNow() - creature.Grown, Grown = TimeSpan.Zero, Alone = 0 };
            store.Save(book);
            sheet = SheetOf(book, creature);
        }

        await TellAsync(kind, account, new CreaturePut(kind.World, sheet));
    }

    private async Task TakeAsync(WakfuConnection client, long uid)
    {
        if (!IsAtHome(client, out RanchKind kind))
            return;
        long account = client.Character!.AccountId;
        CreatureBack result = CreatureBack.Not;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            int at = book.Creatures.FindIndex(each => each.Uid == uid && each.Ranch == kind.Id);
            if (at >= 0)
                result = book.Creatures[at].Alive ? CreatureBack.Done : CreatureBack.Dead;
            if (result == CreatureBack.Done)
            {
                book.Creatures[at] = InTheReserve(book.Creatures[at], clock.GetUtcNow());
                store.Save(book);
            }
        }

        var news = new CreatureTaken(kind.World, result, uid);
        await (result == CreatureBack.Done ? TellAsync(kind, account, news) : client.SendAsync(news));
    }

    /// <summary>A creature out of its paddock, where it gets no older; what it had lived of its cycle is not lost.</summary>
    private static Creature InTheReserve(Creature creature, DateTimeOffset from) =>
        creature with { Ranch = null, X = 0, Y = 0, Alone = 0, Grown = from > creature.Since ? from - creature.Since : TimeSpan.Zero };

    private async Task RenameAsync(WakfuConnection client, long uid, string name)
    {
        name = name.Trim();
        if (client.Character is not { AccountId: var account } || name.Length is 0 or > LongestName || !NameLetters.IsOneAlphabet(name) || !name.All(each => char.IsLetter(each) || each is ' ' or '-' or '\''))
            return;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            int at = book.Creatures.FindIndex(each => each.Uid == uid);
            if (at < 0)
                return;
            book.Creatures[at] = book.Creatures[at] with { Name = name };
            store.Save(book);
        }

        var news = new CreatureRenamed(client.Character.Place.World, uid, name);
        await (IsAtHome(client, out RanchKind kind) ? TellAsync(kind, account, news) : client.SendAsync(news));
    }

    /// <summary>Somebody lets one of its creatures go, from the reserve or from a paddock: the client offers it for both.</summary>
    private Task FreeAsync(WakfuConnection client, long uid) => client.Character is { AccountId: var account } ? EndAsync(client, account, uid, _ => true) : Task.CompletedTask;

    private async Task EndAsync(WakfuConnection client, long account, long uid, Func<Creature, bool> when)
    {
        CreatureMemory memory;
        CreatureSheet sheet;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            if (book.Creatures.Find(each => each.Uid == uid) is not { } creature || !when(creature))
                return;
            sheet = SheetOf(book, creature);
            memory = new CreatureMemory(uid, creature.Kind, creature.Born.ToUnixTimeMilliseconds(), clock.GetUtcNow().ToUnixTimeMilliseconds(), creature.Alive ? CreatureEnd.Freed : CreatureEnd.OldAge, creature.Cycles, creature.Name, creature.Gave);
            book.Creatures.Remove(creature);
            book.Gone.Add(memory);
            store.Save(book);
        }

        IToClient[] news = [memory, new CreaturesChange(false, [sheet])];
        if (IsAtHome(client, out RanchKind kind))
            await TellAsync(kind, account, news);
        else
            foreach (IToClient what in news)
                await client.SendAsync(what);
    }

    internal bool IsBusy(long creature) => _busy.TryGetValue(creature, out DateTimeOffset until) && until > clock.GetUtcNow();

    /// <summary>Tells those in a ranch that a creature is in the middle of something, and later that it is not.</summary>
    private async Task BeBusyAsync(RanchKind kind, long account, long uid, TimeSpan time)
    {
        DateTimeOffset until = _busy[uid] = clock.GetUtcNow() + time;
        await TellAsync(kind, account, new CreatureBusy(kind.World, uid, true));
        _ = LaterAsync(time, async () =>
        {
            if (_busy.GetValueOrDefault(uid) == until)
                await TellAsync(kind, account, new CreatureBusy(kind.World, uid, false));
        });
    }

    private async Task LaterAsync(TimeSpan time, Func<Task> what)
    {
        try
        {
            await Task.Delay(time, clock, _stop.Token);
            await what();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            log($"a ranch could not be told: {e.Message}");
        }
    }

    /// <summary>Somebody does something with a creature, which says how it takes it once it is over; or it is buried.</summary>
    private async Task CareAsync(WakfuConnection client, long uid, int action)
    {
        if (KindAt(client.Character?.Place) is not { } kind || client.Character is not { } character || IsBusy(uid))
            return;
        long account = -character.Place.Copy;
        if (store.Of(account).Creatures.Find(each => each.Uid == uid && each.Ranch == kind.Id) is not { } creature
            || _creatures.GetValueOrDefault(creature.Kind) is not { } sort || sort.Cares.FirstOrDefault(each => each.Id == action) is not { Milliseconds: > 0 } care || creature.Alive == care.Label is Bury or Cry)
            return;
        Reaction? reaction = care.Label is Bury or Cry or Call ? null : WellBeing.To(care.Label, sort, creature.Done, WellBeing.WantsTreat(creature));
        if (care.Item != 0)
        {
            // One treat a cycle: whoever insists keeps it.
            if (reaction is Reaction.Indifferent)
            {
                await BeBusyAsync(kind, account, uid, TimeSpan.FromMilliseconds(care.Milliseconds));
                await TellAsync(kind, account, new CreatureReacts(kind.World, uid, (int)reaction));
                return;
            }

            if (!await items.TakeAsync(client, care.Item, Math.Max(1, care.Quantity)))
                return;
        }

        if (reaction is { } taken)
            lock (_gate)
            {
                RanchBook book = store.Of(account);
                if (book.Creatures.FindIndex(each => each.Uid == uid) is >= 0 and var at)
                {
                    Creature now = book.Creatures[at];
                    book.Creatures[at] = now with
                    {
                        Cared = now.Cared || taken is not (Reaction.Unhappy or Reaction.Indifferent), Done = [.. now.Done.Append(care.Label).Distinct()], Dirty = now.Dirty && care.Label != WellBeing.Wash,
                    };
                    store.Save(book);
                }
            }

        TimeSpan time = TimeSpan.FromMilliseconds(care.Milliseconds);
        await BeBusyAsync(kind, account, uid, time);
        // Its client turns the creature to whoever cares for it, and leaves the character looking where it did.
        if (store.Of(account).Creatures.Find(each => each.Uid == uid) is { } there && Step.Towards(there.X - character.Place.X, there.Y - character.Place.Y) is { } way)
        {
            client.Character = client.Character! with { Direction = way };
            await TellAsync(kind, account, new ActorTurns(character.Id, way));
        }

        await TellAsync(kind, account, new CreatureCare(kind.World, character.Id, uid, action));
        Place where = character.Place;
        DateTimeOffset since = _gestures[character.Id] = clock.GetUtcNow();
        _ = LaterAsync(time, async () =>
        {
            // Whoever has walked away, or is with another creature, does something else already; and a call takes longer to show than to do.
            if (care.Label != Call && client.Character?.Place == where && _gestures.GetValueOrDefault(character.Id) == since)
                await TellAsync(kind, account, new GestureEnds(character.Id, care.Label));
            if (care.Label == Bury)
                await EndAsync(client, account, uid, each => !each.Alive);
            if ((care.Label == Call ? WellBeing.ToCall(creature) : reaction) is { } bubble)
                await TellAsync(kind, account, new CreatureReacts(kind.World, uid, (int)bubble));
            if (care.Label == WellBeing.Wash && store.Of(account).Creatures.Find(each => each.Uid == uid) is { } washed)
                await TellAsync(kind, account, TraitNews(kind, washed), new CreatureReacts(kind.World, uid, (int)Reaction.Clean));
        });
        if (care.Label == Call)
            await WalkAsync(kind, account, uid, (character.Place.X, character.Place.Y));
    }

    // Time

    /// <summary>When the owner of a ranch was last in it, for one kept before that was written down: at the latest of what is known to have been then.</summary>
    private DateTimeOffset LastVisitTo(RanchBook book, RanchKind kind, Ranch ranch) =>
        book.Creatures.Where(creature => creature.Ranch == kind.Id && _creatures.ContainsKey(creature.Kind))
            .Select(creature => creature.Since - TimeSpan.FromSeconds(_creatures[creature.Kind].Cycle) * creature.Alone)
            .Append(ranch.Littered ?? DateTimeOffset.MinValue).Max();

    /// <summary>
    /// Goes through the cycles that have ended since the last time, by the moments that are kept and whether the server was on or not: the creatures
    /// eat, drink, feel some way and give something for it. Those whose owner has been away for too long are in the reserve since then.
    /// </summary>
    /// <param name="comes">Whether their owner is with them.</param>
    private List<IToClient> Settle(RanchBook book, RanchKind kind, bool comes)
    {
        List<IToClient> news = [];
        if (book.Ranches.GetValueOrDefault(kind.Id) is not { } ranch)
            return news;
        DateTimeOffset now = clock.GetUtcNow();
        ranch.Visited ??= LastVisitTo(book, kind, ranch);
        if (ranch.Visited > now)                         // the clock of the machine has gone back
            ranch.Visited = now;
        DateTimeOffset until = ranch.Visited.Value + Unvisited;
        bool forsaken = until <= now;
        DateTimeOffset end = forsaken ? until : now;
        if (comes)
            ranch.Visited = now;
        List<RanchReward> gifts = [];
        List<(Creature Creature, int Leaves)> dirty = [];
        for (int at = 0; at < book.Creatures.Count; at++)
        {
            Creature creature = book.Creatures[at];
            if (creature is not { Alive: true } || creature.Ranch != kind.Id || !_creatures.TryGetValue(creature.Kind, out RanchCreature? sort))
                continue;
            TimeSpan cycle = TimeSpan.FromSeconds(Math.Max(1, sort.Cycle));
            if (creature.Since > now)
                creature = creature with { Since = now };
            while (creature.Alive && creature.Since + cycle <= end)
            {
                int mood = Feel(kind, ranch, creature, sort, news);
                DateTimeOffset when = creature.Since + cycle;
                bool ends = creature.Cycles + 1 >= Lifetime;
                foreach (var (item, quantity) in _loot.GetValueOrDefault(sort.LootList) is { } list
                    ? WellBeing.Gifts(list, mood, creature.Cycles + 1, _luck).Concat(ends ? WellBeing.Remains(list, mood, _luck) : []) : [])
                {
                    gifts.Add(new RanchReward(NewUid(book), item, quantity, creature.Uid, when.ToUnixTimeMilliseconds()));
                    creature.Gave[item] = creature.Gave.GetValueOrDefault(item) + quantity;
                }

                creature = creature with { Since = when, Cycles = creature.Cycles + 1, Cared = false, Done = [], Dirty = creature.Dirty || WellBeing.GetsDirty(creature), Mood = mood, Alive = !ends };
                news.Add(TraitNews(kind, creature));
                dirty.Add((creature, mood > 1 ? Dung : Vomit));
                if (!creature.Alive)
                    news.Add(new CreatureDies(kind.World, creature.Uid));
            }

            if (forsaken && creature.Alive)
            {
                creature = InTheReserve(creature, end);
                news.Add(new CreatureTaken(kind.World, CreatureBack.Done, creature.Uid));
            }
            book.Creatures[at] = creature;
        }

        ranch.Rewards.AddRange(gifts);
        if (gifts.Count > 0)
            news.Add(new RanchRewards(kind.World, gifts));
        if (dirty.Count > 0)
            _ = DirtyAsync(kind, book.Account, dirty);
        return news;
    }

    /// <summary>What creatures leave beside them at the end of a cycle.</summary>
    private async Task DirtyAsync(RanchKind kind, long account, IReadOnlyList<(Creature Creature, int Leaves)> all)
    {
        await Task.Yield();                              // whoever asks for it holds what this needs
        foreach (var (creature, leaves) in all)
        {
            Ranch ranch = store.Of(account).Ranches[kind.Id];
            if (PaddockAt(PaddocksOf(kind, ranch, SectorAt(kind, creature.X, creature.Y)), creature.X, creature.Y) is not { } paddock)
                continue;
            HashSet<(int, int)> kept = [.. ranch.Buildings.SelectMany(CellsOf), .. store.Of(account).Creatures.Where(each => each.Ranch == kind.Id).Select(each => (each.X, each.Y))];
            var place = new Place(kind.World, 0, 0, 0) { Copy = HavenBag.CopyOf(account) };
            await _fields!.ScatterAsync(leaves, 1, [.. paddock.Inside.Where(cell => !kept.Contains(cell)).Select(cell => _fields.FloorAt(place with { X = cell.X, Y = cell.Y })).OfType<Place>()], 1, _luck);
        }
    }

    /// <summary>A creature eats and drinks of what there is in its paddock, and feels according to all it has there.</summary>
    private int Feel(RanchKind kind, Ranch ranch, Creature creature, RanchCreature sort, List<IToClient> news)
    {
        PaddockSheet? paddock = PaddockAt(PaddocksOf(kind, ranch, SectorAt(kind, creature.X, creature.Y)), creature.X, creature.Y);
        List<PlacedBuilding> beside = paddock is null ? [] : [.. ranch.Buildings.Where(building => CellsOf(building).Any(paddock.Inside.Contains))];
        var food = beside.Where(building => building.Quantity > 0 && _buildings[building.Kind].Category == RanchBuilding.Feeder)
            .Select(building => (building.Uid, Supply: _buildings[building.Kind].Supplies.FirstOrDefault(supply => supply.Slot == building.Supply)))
            .Where(each => each.Supply is not null && sort.Traits.Contains(each.Supply.Diet)).OrderByDescending(each => each.Supply!.Quality).FirstOrDefault();
        PlacedBuilding? water = beside.Find(building => building.Quantity > 0 && _buildings[building.Kind].Category == RanchBuilding.Trough);
        foreach (long uid in new[] { food.Uid, water?.Uid ?? 0 }.Where(uid => uid != 0))
            news.AddRange(Change(kind, ranch, uid, each => each with { Quantity = each.Quantity - 1 }));
        bool kennel = beside.Exists(building => _buildings[building.Kind] is { Category: RanchBuilding.Kennel } home && home.VersionFor().Effects.Any(effect => WellBeing.IsFor(effect, sort)));
        int mood = WellBeing.Of(food.Supply?.Quality, water is not null, kennel, creature.Cared);
        return paddock is not null && IsCrowded(ranch, paddock) ? Math.Max(0, mood - 1) : mood;
    }

    private async Task LiveAsync()
    {
        using var timer = new PeriodicTimer(Between, clock);
        try
        {
            await timer.EachAsync(async () =>
            {
                foreach (var (world, copy) in population.Everybody().Where(IsIn).Select(each => (each.Character!.Place.World, each.Character.Place.Copy)).Distinct().ToList())
                    await LiveAsync(_ranches.Values.First(ranch => ranch.World == world), -copy);
            }, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>A moment in the life of a ranch that somebody sees.</summary>
    private async Task LiveAsync(RanchKind kind, long account)
    {
        List<IToClient> news;
        List<Creature> all;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            // Those who are visiting do not count: it is its owner that the creatures wait for.
            bool isHome = In(kind, account).Any(client => client.Account?.Id == account);
            DateTimeOffset? before = book.Ranches.GetValueOrDefault(kind.Id)?.Visited;
            news = Settle(book, kind, comes: isHome);
            if (news.Count > 0 || isHome && !(clock.GetUtcNow() - before < VisitKept))
                store.Save(book);
            all = [.. book.Creatures.Where(creature => creature.Ranch == kind.Id && creature.Alive && !IsBusy(creature.Uid))];
        }

        await TellAsync(kind, account, [.. news]);
        foreach (Creature creature in all)
            if (_luck.Next(2) == 0)
                await WalkAsync(kind, account, creature.Uid, null);
            else
                await BehaveAsync(kind, account, creature, all);
    }

    private async Task BehaveAsync(RanchKind kind, long account, Creature creature, List<Creature> all)
    {
        if (IsBusy(creature.Uid))
            return;
        PaddockSheet? paddock = store.Of(account).Ranches.GetValueOrDefault(kind.Id) is { } ranch ? PaddockAt(PaddocksOf(kind, ranch, SectorAt(kind, creature.X, creature.Y)), creature.X, creature.Y) : null;
        bool IsNear(int x, int y, int cells) => paddock?.Inside.Contains((x, y)) == true && Math.Max(Math.Abs(x - creature.X), Math.Abs(y - creature.Y)) <= cells;
        Creature? other = all.Find(each => each.Uid != creature.Uid && !IsBusy(each.Uid) && IsNear(each.X, each.Y, FarthestWalk));
        bool rivals = other is not null && WellBeing.AreRivals(_creatures[creature.Kind].Family, _creatures[other.Kind].Family);
        WakfuCharacter? player = population.Everybody().Select(each => each.Character).OfType<WakfuCharacter>()
            .FirstOrDefault(each => (each.Place.World, each.Place.Copy) == (kind.World, HavenBag.CopyOf(account)) && IsNear(each.Place.X, each.Place.Y, FarthestWalk));
        RanchBehaviour[] can = [.. _creatures[creature.Kind].Behaviours.Where(each => each.Sort switch
        {
            PlaysAlone or Sleeps => true,
            PlaysWithAnother => other is not null && !rivals,
            Fights => rivals,
            PlaysWithPlayer => player is not null,
            _ => false,
        })];
        if (can.Length == 0)
            return;
        RanchBehaviour chosen = can[_luck.Next(can.Length)];
        // It comes to the player first, and plays with it another time that it finds itself there.
        if (chosen.Sort == PlaysWithPlayer && !IsNear(player!.Place.X, player.Place.Y, Beside))
        {
            await WalkAsync(kind, account, creature.Uid, (player.Place.X, player.Place.Y));
            return;
        }

        if (chosen.Sort == PlaysAlone && WellBeing.WantsTreat(creature))
        {
            await TellAsync(kind, account, new CreatureReacts(kind.World, creature.Uid, (int)Reaction.WantsTreat));
            return;
        }

        TimeSpan time = TimeSpan.FromMilliseconds(BehaviourTime);
        await BeBusyAsync(kind, account, creature.Uid, time);
        if (chosen.Sort is PlaysWithAnother or Fights)
            await BeBusyAsync(kind, account, other!.Uid, time);
        long with = chosen.Sort switch { PlaysWithAnother or Fights => other!.Uid, PlaysWithPlayer => player!.Id, _ => 0 };
        await TellAsync(kind, account, new CreatureBehaves(kind.World, SectorAt(kind, creature.X, creature.Y), creature.Uid, chosen.Id, BehaviourTime, with));
        if (chosen.Sort == PlaysWithPlayer)
            _ = LaterAsync(time, async () =>
            {
                lock (_gate)
                {
                    RanchBook book = store.Of(account);
                    if (book.Creatures.FindIndex(each => each.Uid == creature.Uid) is >= 0 and var at)
                    {
                        book.Creatures[at] = book.Creatures[at] with { Cared = true };
                        store.Save(book);
                    }
                }

                await TellAsync(kind, account, new CreatureReacts(kind.World, creature.Uid, (int)Reaction.Happy));
            });
    }

    /// <summary>A creature walks inside its paddock: towards somebody, or wherever it likes.</summary>
    private async Task WalkAsync(RanchKind kind, long account, long uid, (int X, int Y)? towards)
    {
        CreatureWalk walk;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            int at = book.Creatures.FindIndex(each => each.Uid == uid);
            if (at < 0 || book.Creatures[at] is not { Alive: true } creature || book.Ranches.GetValueOrDefault(kind.Id) is not { } ranch
                || PaddockAt(PaddocksOf(kind, ranch, SectorAt(kind, creature.X, creature.Y)), creature.X, creature.Y) is not { } paddock)
                return;
            HashSet<(int, int)> closed = [.. ranch.Buildings.SelectMany(CellsOf), .. book.Creatures.Where(each => each.Uid != uid && each.Ranch == kind.Id).Select(each => (each.X, each.Y))];
            if (towards is { } there)
                closed.Add(there);
            Dictionary<(int X, int Y), (int X, int Y)> from = new() { [(creature.X, creature.Y)] = (creature.X, creature.Y) };
            Queue<(int X, int Y)> next = new(from.Keys);
            while (next.TryDequeue(out var cell))
                foreach (var beside in new Step[] { new(1, 0), new(3, 0), new(5, 0), new(7, 0) }.Select(step => (cell.X + step.Way.X, cell.Y + step.Way.Y)))
                    if (paddock.Inside.Contains(beside) && !closed.Contains(beside) && from.TryAdd(beside, cell))
                        next.Enqueue(beside);
            (int X, int Y)[] ends = [.. from.Keys.Where(cell => cell != (creature.X, creature.Y))];
            if (ends.Length == 0)
                return;
            (int X, int Y) end = towards is { } goal ? ends.MinBy(cell => Math.Abs(cell.X - goal.X) + Math.Abs(cell.Y - goal.Y)) : ends[_luck.Next(ends.Length)];
            List<(int X, int Y)> way = [end];
            while (way[0] != (creature.X, creature.Y))
                way.Insert(0, from[way[0]]);
            if (towards is null && way.Count > FarthestWalk + 1)
                way.RemoveRange(FarthestWalk + 1, way.Count - FarthestWalk - 1);
            Step[] steps = [.. way.Zip(way.Skip(1), (one, other) => new Step((byte)Enumerable.Range(0, 8).First(turn => new Step((byte)turn, 0).Way == (other.X - one.X, other.Y - one.Y)), (sbyte)(AltitudeAt(kind, other.X, other.Y) - AltitudeAt(kind, one.X, one.Y))))];
            walk = new CreatureWalk(kind.World, uid, new WalkPath(creature.X, creature.Y, AltitudeAt(kind, creature.X, creature.Y), steps), towards is not null, steps[^1].Direction);
            book.Creatures[at] = creature with { X = way[^1].X, Y = way[^1].Y };
            store.Save(book);
        }

        await TellAsync(kind, account, walk);
    }

    // Rewards

    private async Task CollectAsync(WakfuConnection client, Func<RanchReward, bool> which)
    {
        if (!IsAtHome(client, out RanchKind kind))
            return;
        long account = client.Character!.AccountId;
        List<RanchReward> taken;
        lock (_gate)
        {
            RanchBook book = store.Of(account);
            if (book.Ranches.GetValueOrDefault(kind.Id) is not { } ranch)
                return;
            taken = [.. ranch.Rewards.Where(which).Take(short.MaxValue)];
            ranch.Rewards.RemoveAll(taken.Contains);
            store.Save(book);
        }

        List<RanchReward> left = [];
        foreach (RanchReward reward in taken)
            if (await items.GiveAsync(client, reward.Item, reward.Quantity, waits: false) is var given && given < reward.Quantity)
                left.Add(reward with { Quantity = reward.Quantity - given });
        if (left.Count > 0)
            lock (_gate)
            {
                RanchBook book = store.Of(account);
                book.Ranches[kind.Id].Rewards.AddRange(left);
                store.Save(book);
            }

        if (taken.Count > 0)
            await TellAsync(kind, account, new RanchRewards(kind.World, [.. taken.Where(reward => !left.Exists(each => each.Uid == reward.Uid)).Select(reward => reward with { Taken = true }), .. left]));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _living;
        _stop.Dispose();
    }

    [GeneratedRegex(@"GetItemQuantity\((\d+)\)")]
    private static partial Regex Key();
}
