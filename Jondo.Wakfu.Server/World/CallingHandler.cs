using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.World;

/// <summary>What is looked at in a fight besides the fight itself.</summary>
/// <param name="Opens">What the players are told as it begins.</param>
/// <param name="TurnOver">Told of each turn that ends; what it answers is for all of them.</param>
internal sealed record FightWatch(IReadOnlyList<IToClient> Opens, Func<Fighter, IToClient?> TurnOver);

/// <summary>
/// The archmonsters that are in a dungeon only when the players call them: by a seed, by an offering, by a vote or by some
/// levers. Each copy of the dungeon has its own, once.
/// </summary>
public sealed class CallingHandler(Scenery scenery, Population population, ItemHandler items, Travels travels, DungeonDoors doors, Action<string> log)
{
    /// <summary>How far from the place it comes to those who come with it may be.</summary>
    private const int Beside = 3;
    private const short Up = 1, Down = 2;

    /// <summary>What has been done in a copy.</summary>
    private sealed class Visit
    {
        public HashSet<int> Lost { get; } = [];
        public HashSet<int> Won { get; } = [];
        public HashSet<long> Emptied { get; } = [];
        public HashSet<long> Open { get; } = [];
        public Dictionary<int, int> Given { get; } = [];
        public List<long> Pulled { get; } = [];
        public long[] Order { get; set; } = [];
        public int ForCall { get; set; }
        public int ForTreasure { get; set; }
        public bool Decided { get; set; }
        public bool Called { get; set; }
        public GrowingResource? Shoal { get; set; }
        public MonsterGroup? Group { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<(long World, long Copy), Visit> _visits = [];
    private IReadOnlyDictionary<long, Calling> _callings = new Dictionary<long, Calling>();
    private IReadOnlyDictionary<int, Offering> _offerings = new Dictionary<int, Offering>();
    private ResourceFields? _fields;

    /// <summary>In which order the levers have to be pulled.</summary>
    internal Action<long[]> Shuffle { get; set; } = Random.Shared.Shuffle;

    /// <summary>Tells a player something, once it is through with its fight.</summary>
    public Func<WakfuConnection, IToClient, Task> TellAsync { get; set; } = (client, news) => client.SendAsync(news);

    public void UseClient(string folder, string? content, ResourceFields fields)
    {
        (_callings, _offerings, _fields) = (Calling.Load(content), Offering.All(folder), fields);
        Func<Place, bool> before = fields.IsApart;
        fields.IsApart = place => before(place) || _callings.GetValueOrDefault(place.World)?.Levers is not null;
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers) =>
        handlers["ReceptacleFillRequest"] = (client, body) => GiveAsync(client, ReceptacleFillRequest.Read(body));

    private Calling? Of(Place place) => place.Copy == 0 ? null : _callings.GetValueOrDefault(place.World);

    private Visit VisitOf(Place place)
    {
        if (!_visits.TryGetValue((place.World, place.Copy), out Visit? visit))
            _visits[(place.World, place.Copy)] = visit = new Visit();
        return visit;
    }

    /// <summary>Whether a gate stays shut for a calling, whatever rooms have been beaten; null for those that none has.</summary>
    public bool? Keeps(Place place, DungeonGate gate)
    {
        if (Of(place) is not { } calling || !gate.Elements.Any(each => calling.Opens.Contains(each.Id) || calling.Behind.Contains(each.Id) || calling.Urn?.Treasure.Contains(each.Id) == true))
            return null;
        lock (_gate)
            return !gate.Elements.Any(each => VisitOf(place).Open.Contains(each.Id));
    }

    /// <summary>How something of a calling is in the copy of somebody; null for all the rest.</summary>
    public ElementState? StateOf(Place place, WorldElement element)
    {
        if (Of(place) is not { } calling)
            return null;
        lock (_gate)
            return StateIn(calling, VisitOf(place), element);
    }

    private static ElementState? StateIn(Calling calling, Visit visit, WorldElement element)
    {
        if (calling.Ordeal is { } ordeal && IndexOf(ordeal.Chests, element.Id) is >= 0 and var chest)
        {
            bool there = visit.Won.Contains(ordeal.Rooms[chest]), empty = visit.Emptied.Contains(element.Id);
            return Scenery.AsMade(element) with { State = empty ? ordeal.Empty : ordeal.Shut, Visible = there, Usable = there && !empty, Blocks = there };
        }

        if (element.Id == calling.Urn?.Element)
            return Scenery.AsMade(element) with { Visible = true, Usable = !visit.Decided };
        if (element.Id == calling.Offering?.Element)
            return Scenery.AsMade(element) with { Visible = true, Usable = !visit.Called };
        return calling.Levers?.Elements.Contains(element.Id) != true ? null
            : Scenery.AsMade(element) with { State = visit.Pulled.Contains(element.Id) ? Down : Up, Visible = true, Usable = !visit.Pulled.Contains(element.Id) };
    }

    private static int IndexOf<T>(IReadOnlyList<T> all, T one) => Enumerable.Range(0, all.Count).FirstOrDefault(at => Equals(all[at], one), -1);

    /// <summary>What a fight of a room asks for besides winning it; null when nothing.</summary>
    internal FightWatch? WatchOf(MonsterGroup group)
    {
        Place place = group.Middle;
        if (group.Area is not { Dungeon: > 0, Passing: false } area || Of(place) is not { Ordeal: { } ordeal } calling || IndexOf(ordeal.Rooms, area.Room) is not (>= 0 and var at))
            return null;
        lock (_gate)
            VisitOf(place).Lost.Remove(area.Room);
        return new FightWatch([new SceneMoment(calling.Scene, ordeal.Begins[at])], fighter =>
        {
            // Those who come with the players, the ones they summon and the monsters are under no orders.
            if (fighter is not { Summoner: null, Gone: false } || !(fighter.Who.IsPlayer || fighter.Who.Hero is not null) || Keeps(ordeal, fighter))
                return null;
            lock (_gate)
                return VisitOf(place).Lost.Add(area.Room) ? new SceneMoment(calling.Scene, ordeal.Lost) : null;
        });
    }

    internal static bool Keeps(CallingOrdeal ordeal, Fighter fighter) => ordeal.Stat == CallingOrdeal.Health
        ? fighter.Health * 100L >= ordeal.Least * (long)fighter.MostHealth : fighter.WakfuPoints >= ordeal.Least;

    /// <summary>A group has been beaten for good.</summary>
    public async Task BeatenAsync(MonsterGroup group)
    {
        Place place = group.Middle;
        if (Of(place) is not { } calling)
            return;
        bool called;
        lock (_gate)
            called = VisitOf(place).Group == group;
        if (called)
        {
            await OpenAsync(place, calling.Behind);
            return;
        }

        if (group.Area is not { Dungeon: > 0, Passing: false } area || calling.Ordeal is not { } ordeal || IndexOf(ordeal.Rooms, area.Room) is not (>= 0 and var at))
            return;
        lock (_gate)
            if (VisitOf(place).Lost.Contains(area.Room) || !VisitOf(place).Won.Add(area.Room))
                return;
        log($"the ordeal of room {area.Room} of world {place.World} is won");
        await ShowAsync(place, ordeal.Chests[at], appears: true);
        await ToAllAsync(place, new SceneMoment(calling.Scene, ordeal.Won, at + 2, ordeal.Chests[at]));
    }

    /// <summary>Somebody uses a chest, the urn or a lever; false for all the rest.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        if (client.Character is not { Place: var place } || Of(place) is not { } calling)
            return false;
        if (calling.Ordeal is { } ordeal && IndexOf(ordeal.Chests, element.Id) is >= 0 and var chest)
        {
            lock (_gate)
                if (!VisitOf(place).Won.Contains(ordeal.Rooms[chest]) || !VisitOf(place).Emptied.Add(element.Id))
                    return true;
            await ToAllAsync(place, new SceneMoment(calling.Scene, ordeal.Opened[chest], element.Id));
            await ShowAsync(place, element.Id);
            await items.GiveAsync(client, ordeal.Gives[chest], 1);
            return true;
        }

        if (calling.Urn is { } urn && urn.Element == element.Id)
        {
            await VoteAsync(client, calling, urn, action);
            return true;
        }

        if (calling.Levers is not { } levers || !levers.Elements.Contains(element.Id))
            return false;
        await PullAsync(place, calling, levers, element.Id);
        return true;
    }

    private async Task VoteAsync(WakfuConnection client, Calling calling, CallingUrn urn, int action)
    {
        Place place = client.Character!.Place;
        bool forCall = action == urn.ForCall;
        if (!forCall && action != urn.ForTreasure)
            return;
        lock (_gate)
            if (VisitOf(place).Decided)
                return;
        // Whoever has voted for the archmonster cannot want the treasure any more: the client says so of the paper it is left with.
        if (!forCall && client.Belongings?.Count(urn.Voted) > 0 || !await items.TakeAsync(client, urn.Paper, 1))
        {
            await client.SendAsync(new SceneMoment(calling.Scene, urn.NoPaper[forCall ? 0 : 1]));
            return;
        }

        if (forCall)
            await items.GiveAsync(client, urn.Voted, 1);
        bool decided;
        lock (_gate)
        {
            Visit visit = VisitOf(place);
            int votes = forCall ? ++visit.ForCall : ++visit.ForTreasure;
            decided = !visit.Decided && votes >= urn.Votes;
            visit.Decided |= decided;
        }

        if (!decided)
            return;
        await OpenAsync(place, forCall ? calling.Opens : urn.Treasure);
        await ShowAsync(place, urn.Element);
        await ToAllAsync(place, new SceneMoment(calling.Scene, urn.Decided[forCall ? 0 : 1]));
        if (forCall)
            await CallAsync(place, calling);
    }

    private async Task PullAsync(Place place, Calling calling, CallingLevers levers, long lever)
    {
        if (!doors.IsDone(place, levers.Room))
            return;
        bool right;
        lock (_gate)
        {
            Visit visit = VisitOf(place);
            if (visit.Shoal is not null || visit.Pulled.Contains(lever))
                return;
            if (visit.Order.Length == 0)
            {
                visit.Order = [.. levers.Elements];
                Shuffle(visit.Order);
            }

            visit.Pulled.Add(lever);
            if (visit.Pulled.Count < visit.Order.Length)
                right = false;
            else if (!(right = visit.Pulled.SequenceEqual(visit.Order)))
                visit.Pulled.Clear();
        }

        log($"lever {lever} of world {place.World} goes down");
        foreach (long each in levers.Elements)
            await ShowAsync(place, each);
        if (!right || _fields is null)
            return;
        GrowingResource? shoal = await _fields.PutAsync(levers.Resource, new Place(place.World, levers.Shoal[0], levers.Shoal[1], (short)levers.Shoal[2]) { Copy = place.Copy }, levers.Step, anywhere: true);
        lock (_gate)
            VisitOf(place).Shoal = shoal;
        log($"the levers of world {place.World} open the way to a shoal");
        await OpenAsync(place, calling.Opens);
        await ToAllAsync(place, new SceneMoment(calling.Scene, levers.Moment));
    }

    /// <summary>Somebody has got what a resource had: the shoal of a calling has more in it than fish.</summary>
    public async Task CollectedAsync(WakfuConnection client, GrowingResource resource)
    {
        if (Of(resource.Place) is not { } calling)
            return;
        lock (_gate)
            if (VisitOf(resource.Place).Shoal != resource)
                return;
        await CallAsync(resource.Place, calling);
    }

    /// <summary>Whether somebody can put a seed where it says.</summary>
    public bool MaySow(WakfuConnection client, int item, Place cell)
    {
        if (Of(cell) is not { Seed: { } seed } || seed.Item != item || !seed.Cells.Any(each => each[0] == cell.X && each[1] == cell.Y))
            return false;
        lock (_gate)
            return VisitOf(cell).Group is not { } group || population.Monsters?.IsAbout(group) != true;
    }

    /// <summary>A seed is in the ground: whoever it is of comes out.</summary>
    public Task SownAsync(Place cell) => Of(cell) is { } calling ? CallAsync(cell, calling) : Task.CompletedTask;

    /// <summary>Whether a kind of item is a seed of this sort.</summary>
    public bool IsSeed(int item) => _callings.Values.Any(each => each.Seed?.Item == item);

    /// <summary>What an offering has been given so far is told to whoever looks into it.</summary>
    public Task LookAsync(WakfuConnection client, bool opens)
    {
        if (!opens)
            return LeaveAsync(client);
        if (OfferingBeside(client) is not var (calling, _))
            return Task.CompletedTask;
        lock (_gate)
            _looking.Add(client);
        return client.SendAsync(ContentOf(client.Character!.Place, calling));
    }

    private readonly HashSet<WakfuConnection> _looking = [];

    /// <summary>Somebody goes on its way, and looks into nothing any more.</summary>
    public Task LeaveAsync(WakfuConnection client)
    {
        lock (_gate)
            if (!_looking.Remove(client))
                return Task.CompletedTask;
        return client.Character is { } character ? client.SendAsync(new LooksAway(character.Id)) : Task.CompletedTask;
    }

    private ReceptacleContent ContentOf(Place place, Calling calling)
    {
        lock (_gate)
            return new ReceptacleContent(calling.Offering!.Element, 0, new Dictionary<int, int>(VisitOf(place).Given));
    }

    private (Calling Calling, Offering Offering)? OfferingBeside(WakfuConnection client) =>
        client.Character is { } character && Of(character.Place) is { Offering: { } wanted } calling && travels.AtHand(client, wanted.Element) is { } element
        && int.TryParse(element.Parameter, out int id) && _offerings.TryGetValue(id, out Offering? offering) ? (calling, offering) : null;

    private async Task GiveAsync(WakfuConnection client, ReceptacleFillRequest asked)
    {
        if (OfferingBeside(client) is not var (calling, offering) || client.Character is not { Place: var place } character)
            return;
        if (!doors.IsDone(place, calling.Offering!.Room))
        {
            log($"character {character.Id} makes its offering before the time");
            return;
        }

        foreach (var (item, quantity) in asked.Items)
        {
            // It is put down before it is taken, so that two players cannot give the same.
            int taken;
            lock (_gate)
            {
                Visit visit = VisitOf(place);
                taken = visit.Called ? 0 : Math.Min(quantity, offering.Wants.GetValueOrDefault(item) - visit.Given.GetValueOrDefault(item));
                if (taken > 0)
                    visit.Given[item] = visit.Given.GetValueOrDefault(item) + taken;
            }

            if (taken > 0 && !await items.TakeAsync(client, item, taken))
                lock (_gate)
                    VisitOf(place).Given[item] -= taken;
        }

        await client.SendAsync(ContentOf(place, calling));
        bool whole;
        lock (_gate)
            whole = !VisitOf(place).Called && offering.Wants.All(each => VisitOf(place).Given.GetValueOrDefault(each.Key) >= each.Value);
        if (!whole)
            return;
        await CallAsync(place, calling);
        await ShowAsync(place, calling.Offering.Element);
        WakfuConnection[] looking;
        lock (_gate)
            looking = [.. _looking.Where(each => each.Character?.Place.IsWith(place) == true)];
        foreach (WakfuConnection each in looking)
            await LeaveAsync(each);
    }

    private async Task CallAsync(Place place, Calling calling)
    {
        if (population.Monsters is not { Dungeons: { } dungeons } monsters || dungeons.PlanOf(place.World) is not { } plan || dungeons.Of(place.World) is not { } dungeon)
            return;
        lock (_gate)
        {
            // Once in each copy; a seed is spent each time, and there may be another.
            if (VisitOf(place).Called && calling.Seed is null)
                return;
            VisitOf(place).Called = true;
        }

        Place at = plan.Rooms.SelectMany(room => room.Cells.Keys).MinBy(cell => (Math.Abs(cell.X - calling.At[0]) + Math.Abs(cell.Y - calling.At[1]), cell.X, cell.Y));
        int room = plan.RoomOf(at);
        MonsterGroup? group = (await monsters.BringAsync(dungeons.InRoom(new MonsterArea(place.World, at.X, at.Y, Beside, 1, [calling.Leader, .. calling.With])
        {
            Name = $"Calling of dungeon {dungeon.Id}", Dungeon = dungeon.Id, Border = dungeons.BorderOf(place.World), Passing = true, Together = true, Ground = [at], Within = cell => plan.RoomOf(cell) == room,
        }, plan, at), place.Copy)).FirstOrDefault();
        lock (_gate)
            VisitOf(place).Group = group;
        log($"archmonster {calling.Leader} comes to world {place.World}");
        if (group is not null && calling.Comes != 0)
            await ToAllAsync(place, new SceneMoment(calling.Scene, calling.Comes, [.. group.Monsters.Select(monster => monster.Id)]));
    }

    private Task OpenAsync(Place place, IReadOnlyList<long> elements) => elements.Count == 0 ? Task.CompletedTask : doors.ChangeAsync(place, () =>
    {
        lock (_gate)
            VisitOf(place).Open.UnionWith(elements);
    });

    private async Task ShowAsync(Place place, long id, bool appears = false)
    {
        if (scenery.Elements?.Of(place.World).GetValueOrDefault(id) is { } element && StateOf(place, element) is { } state)
            await scenery.ChangeAsync(place, element, state, appears);
    }

    private async Task ToAllAsync(Place place, IToClient news)
    {
        foreach (WakfuConnection client in population.Everybody().Where(client => client.Character?.Place.IsWith(place) == true).ToList())
            await TellAsync(client, news);
    }

    /// <summary>What its client has to know of the copy somebody has come to: where the water has gone down it is down.</summary>
    public Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { Place: var place } || Of(place) is not { Levers: { } levers } calling)
            return Task.CompletedTask;
        lock (_gate)
            if (VisitOf(place).Shoal is null)
                return Task.CompletedTask;
        return client.SendAsync(new SceneMoment(calling.Scene, levers.After));
    }

    /// <summary>Whoever goes out of a dungeon, or comes in anew, leaves behind what was only for it.</summary>
    public async Task PartAsync(WakfuConnection client, long world)
    {
        foreach (int item in _callings.GetValueOrDefault(world)?.Things ?? [])
            if (client.Belongings?.Count(item) is > 0 and var count)
                await items.TakeAsync(client, item, count);
    }

    /// <summary>A copy is gone, with all that was done in it.</summary>
    public void Forget(long world, long copy)
    {
        GrowingResource? shoal;
        lock (_gate)
            if (!_visits.Remove((world, copy), out Visit? visit) || (shoal = visit.Shoal) is null)
                return;
        _ = _fields?.ClearAsync([shoal]);
    }
}
