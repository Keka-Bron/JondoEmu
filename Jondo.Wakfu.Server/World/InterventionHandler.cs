using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The stones of intervention: for a key, one boss more comes to the group of the boss of a dungeon, in the place of one of its own. Each copy of the dungeon has its own, and they
/// can be used again when the fight is lost.
/// </summary>
public sealed class InterventionHandler(Scenery scenery, Population population, ItemHandler items, DeviceHandler devices, Action<string> log)
{
    /// <summary>A stone in a copy of its dungeon.</summary>
    private sealed class Stone
    {
        public int Level { get; set; }

        /// <summary>Somebody is paying for it.</summary>
        public bool Taken { get; set; }
        public bool Done { get; set; }

        /// <summary>Who has paid, for when the keys come back.</summary>
        public List<WakfuConnection> Paid { get; } = [];
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<(long World, long Copy, long Element), Stone> _stones = [];

    /// <summary>The group as it was before anybody was brought to it, by the one that there is now.</summary>
    private readonly Dictionary<MonsterGroup, MonsterGroup> _before = [];
    private Interventions _all = new([]);

    public void UseClient(string? content) => _all = Interventions.Load(content);

    /// <summary>Tells a player something, once it is through with its fight.</summary>
    public Func<WakfuConnection, IToClient, Task> TellAsync { get; set; } = (client, news) => client.SendAsync(news);

    private IEnumerable<InterventionStone> In(Place place) => place.Copy == 0 ? [] : _all.Stones.Where(stone => stone.World == place.World);

    private InterventionStone? Of(Place place, long element) => In(place).FirstOrDefault(stone => stone.Element == element);

    private Stone StoneOf(Place place, InterventionStone stone)
    {
        if (!_stones.TryGetValue((place.World, place.Copy, stone.Element), out Stone? own))
            _stones[(place.World, place.Copy, stone.Element)] = own = new Stone();
        return own;
    }

    /// <summary>How a stone is in the copy of somebody; null for all the rest.</summary>
    public ElementState? StateOf(Place place, WorldElement element)
    {
        if (Of(place, element.Id) is not { } stone)
            return null;
        lock (_gate)
            return Scenery.AsMade(element) with { Visible = true, Usable = StoneOf(place, stone) is { Done: false } own && own.Level < stone.Levels };
    }

    /// <summary>Somebody looks at a stone or uses it; false for all the rest.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        if (client.Character is not { Place: var place } character || Of(place, element.Id) is not { } stone || devices.RowsOf(element) is not [var looks, var uses, ..])
            return false;
        if (action == looks.Id)
        {
            int level;
            lock (_gate)
                level = StoneOf(place, stone).Level;
            await client.SendAsync(stone.Levels > 1 ? new SceneMoment(stone.Scene, stone.Look, level) : new SceneMoment(stone.Scene, stone.Look));
            return true;
        }

        if (action != uses.Id)
            return false;
        if (!devices.May(client, uses))
        {
            log($"character {character.Id} may not use stone {element.Id} in its dungeon as it is");
            return true;
        }

        lock (_gate)
        {
            Stone own = StoneOf(place, stone);
            if (own.Taken || own.Done || own.Level >= stone.Levels)
                return true;
            own.Taken = true;
        }

        try
        {
            if (population.Monsters?.OfBoss(place) is not { Fighting: false } group || (!IsIn(stone, group) && _all.WhoGoes(stone, group) < 0)
                || !await items.TakeAsync(client, uses.Item, Math.Max(1, uses.Quantity)))
                return true;
            await BringAsync(client, place, stone, group);
        }
        finally
        {
            lock (_gate)
                StoneOf(place, stone).Taken = false;
        }

        return true;
    }

    private static bool IsIn(InterventionStone stone, MonsterGroup group) => group.Guests.Any(guest => guest.Kind == stone.Boss);

    private async Task BringAsync(WakfuConnection client, Place place, InterventionStone stone, MonsterGroup group)
    {
        int level;
        lock (_gate)
        {
            Stone own = StoneOf(place, stone);
            own.Paid.Add(client);
            level = ++own.Level;
        }

        var guest = new Guest(stone.Boss, level, stone.State, _all.Barred(stone, level));
        if (IsIn(stone, group))
            group.Guests = [.. group.Guests.Where(each => each.Kind != stone.Boss), guest];
        else if (await population.Monsters!.ReplaceAsync(group, _all.WhoGoes(stone, group), stone.Boss, guest) is { } now)
        {
            lock (_gate)
                _before[now] = _before.Remove(group, out MonsterGroup? first) ? first : group;
            group = now;
        }
        else
        {
            // It has gone into a fight, or nobody knows who should come: the key is for another time.
            lock (_gate)
            {
                StoneOf(place, stone).Level--;
                StoneOf(place, stone).Paid.Remove(client);
            }

            await GiveBackAsync([client], stone);
            return;
        }

        log($"stone {stone.Element} of world {place.World} brings {stone.Boss} at level {level}");
        await ShowAsync(place, stone);
        await client.SendAsync(new SceneMoment(stone.Scene, stone.Use, stone.Levels > 1 ? [level] : [.. stone.Tells.Select(whom =>
            group.Monsters.First(monster => monster.Kind.Id == (whom == InterventionStone.Guest ? stone.Boss : group.Area.Boss)).Id)]));
    }

    /// <summary>A fight begins: their music stops, as the scenes have it.</summary>
    public async Task BegunAsync(MonsterGroup group)
    {
        foreach (InterventionStone stone in In(group.Middle).Where(stone => stone.MusicOff != 0 && IsIn(stone, group)).ToList())
            foreach (WakfuConnection client in Here(group.Middle))
                await client.SendAsync(new SceneMoment(stone.Scene, stone.MusicOff));
    }

    /// <summary>A group has been beaten for good: the stones of its room have nobody else to bring.</summary>
    public async Task BeatenAsync(MonsterGroup group)
    {
        Place place = group.Middle;
        if (group.Area is not { Boss: not 0, Dungeon: > 0, Passing: false })
            return;
        foreach (InterventionStone stone in In(place).ToList())
        {
            lock (_gate)
            {
                StoneOf(place, stone).Done = true;
                _before.Remove(group);
            }

            await ShowAsync(place, stone);
        }
    }

    /// <summary>A fight has been lost: whoever had come goes, and for another key it comes again.</summary>
    public Task LostAsync(MonsterGroup group) => OutAsync(group, lost: true);

    /// <summary>The dungeon is harder or easier than it was: the stones go out.</summary>
    public async Task StasisChangedAsync(Place place)
    {
        if (!In(place).Any() || population.Monsters?.OfBoss(place) is not { Guests: { Count: > 0 } guests } group)
            return;
        await OutAsync(group, lost: false);
        foreach (InterventionStone stone in In(place).Where(stone => stone.StasisChanged != 0 && guests.Any(guest => guest.Kind == stone.Boss)).ToList())
            foreach (WakfuConnection client in Here(place))
                await TellAsync(client, new SceneMoment(stone.Scene, stone.StasisChanged));
    }

    private async Task OutAsync(MonsterGroup group, bool lost)
    {
        Place place = group.Middle;
        MonsterGroup? before;
        lock (_gate)
            if (!_before.Remove(group, out before))
                return;
        await population.Monsters!.PutBackAsync(group, before);
        foreach (InterventionStone stone in In(place).Where(stone => IsIn(stone, group)).ToList())
        {
            WakfuConnection[] paid;
            lock (_gate)
            {
                Stone own = StoneOf(place, stone);
                paid = [.. own.Paid];
                own.Paid.Clear();
                own.Level = 0;
            }

            if (lost && _all.KeyBack == Interventions.WhenLost)
                await GiveBackAsync(paid, stone);
            await ShowAsync(place, stone);
        }
    }

    private async Task GiveBackAsync(IEnumerable<WakfuConnection> paid, InterventionStone stone)
    {
        if (scenery.Elements?.Of(stone.World).GetValueOrDefault(stone.Element) is { } element && devices.RowsOf(element) is [_, var uses, ..])
            foreach (WakfuConnection client in paid.Where(client => client.Character is not null))
                await items.GiveAsync(client, uses.Item, Math.Max(1, uses.Quantity));
    }

    private List<WakfuConnection> Here(Place place) => [.. population.Everybody().Where(client => client.Character?.Place.IsWith(place) == true)];

    private async Task ShowAsync(Place place, InterventionStone stone)
    {
        if (scenery.Elements?.Of(place.World).GetValueOrDefault(stone.Element) is { } element && StateOf(place, element) is { } state)
            await scenery.ChangeAsync(place, element, state, appears: false);
    }

    /// <summary>A copy is gone, with all that was done in it.</summary>
    public void Forget(long world, long copy)
    {
        lock (_gate)
        {
            foreach (var key in _stones.Keys.Where(key => key.World == world && key.Copy == copy).ToList())
                _stones.Remove(key);
            foreach (MonsterGroup group in _before.Keys.Where(group => group.Middle.World == world && group.Middle.Copy == copy).ToList())
                _before.Remove(group);
        }
    }
}
