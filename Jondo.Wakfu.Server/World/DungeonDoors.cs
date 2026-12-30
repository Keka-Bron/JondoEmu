using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// What is shut and what is open in each copy of a dungeon. A room lets go on once its group has been beaten, the last
/// one lets out, and for those who play it at its level it has the altar where an archmonster can be called.
/// </summary>
public sealed class DungeonDoors(Scenery scenery, Population population, Action<string> log)
{
    private const short Opened = 0, Asleep = 0, Spent = 1;

    /// <summary>Ours: how many go with an archmonster, and how near its altar they come.</summary>
    private const int WithArchmonster = 4, BesideAltar = 3;

    private sealed class Stay
    {
        public HashSet<int> Beaten { get; } = [];
        public bool BossGone { get; set; }
        public Sliptorium? Library { get; set; }

        /// <summary>The altar is there, and somebody has used it.</summary>
        public bool Altar { get; set; }
        public bool Called { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<(long World, long Copy), Stay> _stays = [];

    private Dungeons? Dungeons => population.Monsters?.Dungeons;

    /// <summary>Whether a calling keeps a gate of a copy shut, whatever has been beaten in it; null for the gates it has nothing to do with.</summary>
    public Func<Place, DungeonGate, bool?> Keeps { get; set; } = (_, _) => null;

    private (HashSet<int> Rooms, HashSet<int> Gates) OpenIn(DungeonPlan plan, Place place) => plan.Open(StayOf(place).Beaten, gate => Keeps(place, gate));

    /// <summary>Whether what waited in a room of a copy has been beaten.</summary>
    public bool IsDone(Place place, int room)
    {
        lock (_gate)
            return StayOf(place).Beaten.Contains(room);
    }

    private Stay StayOf(Place place)
    {
        if (!_stays.TryGetValue((place.World, place.Copy), out Stay? stay))
            _stays[(place.World, place.Copy)] = stay = new Stay();
        return stay;
    }

    /// <summary>How something of a dungeon is in the copy of somebody; null when no room has anything to do with it.</summary>
    public ElementState? StateOf(Place place, WorldElement element)
    {
        if (place.Copy == 0 || Dungeons?.PlanOf(place.World) is not { } plan)
            return null;
        lock (_gate)
            return StateIn(plan, place, element);
    }

    private ElementState? StateIn(DungeonPlan plan, Place place, WorldElement element)
    {
        Stay stay = StayOf(place);
        if (place.World == Sliptorium.World && element.Kind == ElementKind.Activable
            && (stay.Library ??= new()).State(element) is { } library)
            return library;
        if (element is { Kind: ElementKind.Activable, Parameter: DungeonPlan.Altar })
            return Scenery.AsMade(element) with { State = stay.Called ? Spent : Asleep, Visible = stay.Altar, Usable = stay.Altar && !stay.Called };
        if (plan.GatesOf(element.Id).ToList() is not { Count: > 0 } gates)
            return null;
        HashSet<int> open = OpenIn(plan, place).Gates;
        bool passes = gates.Any(gate => open.Contains(gate.Id));
        return element.Kind switch
        {
            // An open door is seen open, if the client has a picture of it; some gates have only that of the bars down, and go away.
            ElementKind.Door or ElementKind.Activable => Scenery.AsMade(element) with
            {
                State = passes ? Opened : element.State, Visible = !passes || scenery.Looks?.HasItsOwn(element, Opened) == true, Usable = false, Blocks = !passes,
            },
            ElementKind.Teleporter => Scenery.AsMade(element) with { Visible = passes || element.Visible, Usable = passes },
            _ => null,
        };
    }

    /// <summary>Whether somebody can go through a teleporter: those that lead on wait for their room.</summary>
    public bool Lets(WakfuConnection client, WorldElement element) => client.Character is not { } character || StateOf(character.Place, element) is not { Usable: false };

    /// <summary>A group may be in sight across a locked gate. Use its assigned room even if a monster has wandered.</summary>
    public bool CanFight(MonsterGroup group)
    {
        Place place = group.Middle;
        if (group.Area is not { Dungeon: > 0, Passing: false } area || place.Copy == 0 || Dungeons?.PlanOf(place.World) is not { } plan)
            return true;
        lock (_gate)
            return OpenIn(plan, place).Rooms.Contains(area.Room);
    }

    /// <summary>Whether a walk stays where its player may be: it goes over nothing that is shut, nor into a room not yet open.</summary>
    public bool Lets(WakfuConnection client, IReadOnlyList<Place> cells)
    {
        if (client.Character is not { Place: { Copy: not 0 } place } || Dungeons?.PlanOf(place.World) is not { } plan)
            return true;
        lock (_gate)
        {
            (HashSet<int> rooms, HashSet<int> gates) = OpenIn(plan, place);
            // Whoever is already where it should not be can still walk about there.
            bool astray = plan.RoomOf(cells[0]) is >= 0 and var own && !rooms.Contains(own);
            return cells.Skip(1).All(cell => (plan.GatesAt(cell.X, cell.Y).ToList() is not { Count: > 0 } here || here.Any(gate => gates.Contains(gate.Id)))
                && (astray || plan.RoomOf(cell) is not (>= 0 and var room) || rooms.Contains(room)));
        }
    }

    /// <summary>The cells that are shut in the copy of somebody, for the ground of a fight; null when there are none.</summary>
    public Func<int, int, bool>? ShutAt(Place place)
    {
        if (place.Copy == 0 || Dungeons?.PlanOf(place.World) is not { } plan)
            return null;
        HashSet<int> gates;
        lock (_gate)
            gates = OpenIn(plan, place).Gates;
        return (x, y) => plan.GatesAt(x, y).ToList() is { Count: > 0 } here && !here.Any(gate => gates.Contains(gate.Id));
    }

    /// <summary>Tells a player something, once it is through with its fight.</summary>
    public Func<WakfuConnection, IToClient, Task> TellAsync { get; set; } = (client, news) => client.SendAsync(news);

    private async Task TellAllAsync(Place place, IToClient news)
    {
        foreach (WakfuConnection client in population.Everybody().Where(client => client.Character?.Place.IsWith(place) == true).ToList())
            await TellAsync(client, news);
    }

    /// <summary>A fight begins in a room: whoever has to do more in it than to win is told so.</summary>
    public async Task BegunAsync(MonsterGroup group)
    {
        if (group.Middle is { Copy: not 0 } place && group.Area is { Dungeon: > 0, Passing: false } area && Dungeons?.VowOf(area) is var (vow, at))
            foreach (WakfuConnection client in population.Everybody().Where(client => client.Character?.Place.IsWith(place) == true).ToList())
                await client.SendAsync(new SceneMoment(vow.Scene, vow.Asks[at]));
    }

    /// <summary>A group of a dungeon has been beaten for good: what waited for it comes, or its room lets go on.</summary>
    public async Task BeatenAsync(MonsterGroup group)
    {
        Place place = group.Middle;
        if (group.Area is not { Dungeon: > 0, Passing: false } area || place.Copy == 0 || population.Monsters is not { } monsters || Dungeons?.PlanOf(place.World) is not { } plan)
            return;
        IReadOnlyList<MonsterArea> rooms = Dungeons.AreasOf(place.World);
        if (Dungeons.VowOf(area) is var (vow, at))
        {
            await TellAllAsync(place, new SceneMoment(vow.Scene, (group.SomebodyFell ? vow.Broken : vow.Kept)[at]));
            if (group.SomebodyFell)
            {
                // "Challenge failed, retrace your steps": how one tries again the client does not say. Ours: those of the room come once more.
                log($"room {area.Room} of dungeon {area.Dungeon} stays shut: somebody fell in it");
                await monsters.BringAsync(area, place.Copy);
                return;
            }
        }

        if (monsters.With(place, fighting: true).Any(other => other.Area is { Passing: false } here && here.Room == area.Room && here.Dungeon == area.Dungeon))
            return;
        if (rooms.FirstOrDefault(each => each.Room == area.Room && each.Order == area.Order + 1) is { } next)
        {
            await monsters.BringAsync(next, place.Copy);
            return;
        }

        IReadOnlyList<string> changed = await ChangeAsync(place, () =>
        {
            Stay stay = StayOf(place);
            stay.Beaten.Add(area.Room);
            stay.BossGone |= area.Boss != 0;
            stay.Altar |= stay.BossGone && Dungeons.ArchmonsterOf(plan.Dungeon) is not null
                && population.Everybody().Any(client => client.Character?.Place.IsWith(place) == true && client.Run is { Competitive: true });
        });
        log($"room {area.Room} of dungeon {area.Dungeon} is done: {string.Join(", ", changed)}");
    }

    /// <summary>Does something that may open or shut some of what there is in a copy, and shows it to those who are there.</summary>
    /// <returns>What has changed.</returns>
    public async Task<IReadOnlyList<string>> ChangeAsync(Place place, Action what)
    {
        if (Dungeons?.PlanOf(place.World) is not { } plan)
            return [];
        List<(WorldElement Element, ElementState? Before, ElementState? Now)> news;
        lock (_gate)
        {
            List<(WorldElement Element, ElementState? State)> before = [.. ElementsOf(plan).Select(element => (element, StateIn(plan, place, element)))];
            what();
            news = [.. before.Select(each => (each.Element, each.State, StateIn(plan, place, each.Element))).Where(each => each.State != each.Item3)];
        }

        foreach (var (element, was, now) in news)
            if (now is not null)
                await scenery.ChangeAsync(place, element, now, appears: was?.Visible != true);
        return [.. news.Select(each => $"{each.Element.Kind} {each.Element.Id}")];
    }

    private IEnumerable<WorldElement> ElementsOf(DungeonPlan plan) => scenery.Elements?.Of(plan.Dungeon.World).Values
        .Where(element => element is { Kind: ElementKind.Activable, Parameter: DungeonPlan.Altar } || plan.GatesOf(element.Id).Any()) ?? [];

    /// <summary>Intercept library interactions before the generic activable scripts, including hidden chest requests.</summary>
    internal async Task<bool> LibraryAsync(WakfuConnection client, WorldElement element, int action, Items.ItemHandler items)
    {
        if (client.Character?.Place is not { World: Sliptorium.World } place || element.Kind != ElementKind.Activable
            || element.Id is not (33061 or 27554 or Sliptorium.Chest) && element.Parameter is not ("1460" or "1461"))
            return false;
        Sliptorium library;
        lock (_gate)
        {
            if (place.Copy == 0 || !StayOf(place).BossGone)
                return true;
            library = StayOf(place).Library ??= new();
        }
        // Once revealed, let the regular quest conditions and account item grant handle the chest.
        if (element.Id == Sliptorium.Chest)
            return library.State(element)?.Usable != true;
        await library.UseAsync(client, place, element, action, scenery, population, items);
        return true;
    }

    /// <summary>Whether an altar is there to be used; null for everything else.</summary>
    public bool? Wakes(WakfuConnection client, WorldElement element) => element is not { Kind: ElementKind.Activable, Parameter: DungeonPlan.Altar } ? null
        : client.Character is { } character && StateOf(character.Place, element) is { Usable: true };

    /// <summary>Somebody has given an archisphere to the altar: the archmonster of the family comes, with some of its own.</summary>
    public async Task CallAsync(WakfuConnection client, WorldElement element)
    {
        if (client.Character is not { Place: { Copy: not 0 } place } || population.Monsters is not { } monsters || Dungeons?.PlanOf(place.World) is not { } plan
            || Dungeons.ArchmonsterOf(plan.Dungeon) is not { } archmonster)
            return;
        lock (_gate)
        {
            Stay stay = StayOf(place);
            if (!stay.Altar || stay.Called)
                return;
            stay.Called = true;
        }

        int boss = Dungeons.BossOf(plan.Dungeon);
        int[] others = [.. plan.Dungeon.Monsters.Where(kind => kind != boss && kind != archmonster.Id && monsters.KindOf(kind) is { Rank: MonsterRank.Common or MonsterRank.Dominant })];
        Place[] ground = [.. plan.Rooms[plan.Last].Cells.Keys.Where(cell => Math.Max(Math.Abs(cell.X - element.X), Math.Abs(cell.Y - element.Y)) is > 1 and <= BesideAltar)];
        var encounter = new MonsterArea(place.World, element.X, element.Y, BesideAltar, 1, others.Length > 0 ? others : [archmonster.Id])
        {
            Name = $"Archmonster of dungeon {plan.Dungeon.Id}", Dungeon = plan.Dungeon.Id, Border = monsters.Dungeons?.BorderOf(place.World) ?? 0, Passing = true, Leader = archmonster.Id, Ground = ground, Within = cell => plan.RoomOf(cell) == plan.Last,
            Smallest = Math.Min(WithArchmonster, others.Length + 1), Biggest = Math.Min(WithArchmonster, others.Length + 1),
        };
        await monsters.BringAsync(Jondo.Wakfu.Server.World.Dungeons.AltarGroup(plan, encounter), place.Copy);
        log($"character {client.Character.Id} calls archmonster {archmonster.Id} in dungeon {plan.Dungeon.Id}");
        if (StateOf(place, element) is { } spent)
            await scenery.ChangeAsync(place, element, spent, appears: false);
    }

    /// <summary>Where somebody goes on in a copy that has just been made: at its door, for the rooms beyond are shut again.</summary>
    public Place? DoorOf(long world) => Dungeons?.PlanOf(world)?.Door;

    /// <summary>A copy is gone, with all that was done in it.</summary>
    public void Forget(long world, long copy)
    {
        lock (_gate)
            _stays.Remove((world, copy));
        foreach (var key in scenery.Changed.Keys.Where(key => key.Copy == copy).ToList())
            scenery.Changed.TryRemove(key, out _);
    }
}
