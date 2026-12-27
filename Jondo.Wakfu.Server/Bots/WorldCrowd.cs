using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>Lightweight simulation between full sessions. Owned by the population loop.</summary>
internal sealed class WorldCrowd(SimulatedPlayers all, WorldMaps maps, Territories lands, WorldElements elements)
{
    internal const int First = 10000, Regular = 36, Rotating = 12;
    private const int Visible = 48;
    private static readonly long[] Cities = [527, 1134, 1135, 1136, 1137];
    private readonly long[] _worlds = lands.Worlds.Except(Cities).Where(world => world != 1385).Distinct().Order().ToArray();
    private readonly Dictionary<long, Place[]> _hubs = [];
    private readonly List<Walker> _walkers = [];
    private readonly Dictionary<WakfuConnection, View> _views = [];
    private readonly Random _random = new();
    private readonly HashSet<Place> _occupied = [];
    private int _cursor, _rotation;
    private int _target;
    private long _steps, _nextTick;
    public int Walking { get; private set; }
    public long Walks => _steps;

    private sealed class Walker(WakfuCharacter who, CharacterSheet sheet)
    {
        public WakfuCharacter Who = who;
        public CharacterSheet Sheet = sheet;
        public Place Home = who.Place;
        public bool Online;
        public int Direction = who.Direction;
        public long Next;
        public int Version;
        public WalkPath? Path;
    }

    private sealed class View(int visit)
    {
        public int Visit => visit;
        public Dictionary<long, int> Seen { get; } = [];
    }

    private Place[] Hubs(long world)
    {
        if (_hubs.TryGetValue(world, out var known))
            return known;
        var here = elements.Of(world).Values.Where(each => each.Kind is ElementKind.Zaap or ElementKind.Drago
            or ElementKind.Phoenix or ElementKind.MarketBoard or ElementKind.Teleporter)
            .Select(each => (each.X, each.Y)).Concat(lands.All.Where(each => each.World == world)
                .Select(each => (each.Protector.X, each.Protector.Y))).Distinct().Take(120);
        return _hubs[world] = [.. here.Select(at => maps.Nearest(world, at.X, at.Y, 6)).OfType<Place>()
            .Where(cell => maps.Steps(cell).Any()).Distinct()];
    }

    private Place? Start(int index)
    {
        for (int attempt = 0; attempt < 18; attempt++)
        {
            long world = attempt >= 12 || _worlds.Length == 0 ? Cities[_random.Next(Cities.Length)]
                : index % 20 == 0 ? 527 : index % 5 == 1 ? Cities[index / 5 % Cities.Length]
                : _worlds[(index + attempt) % _worlds.Length];
            Place[] anchors = Hubs(world);
            if (anchors.Length == 0)
                continue;
            Place anchor = anchors[_random.Next(anchors.Length)];
            int spread = _random.Next(8, 55);
            if (maps.Nearest(world, anchor.X + _random.Next(-spread, spread + 1), anchor.Y + _random.Next(-spread, spread + 1), 6) is { } location
                && !_occupied.Contains(location) && maps.Steps(location).Take(2).Count() == 2)
                return location;
        }
        return all.Ground!.InTown(_random);
    }

    private CharacterSheet Sheet(WakfuCharacter who) => WorldEntry.SheetOf(who) with
    {
        Worn = all.Seen(who), Outfit = all.Looks.OutfitOf(who.AccountId, who.Id),
    };

    // Amortize the first creation of a roster across population ticks, even on a slow disk.
    public void Grow(int goal, CancellationToken stop)
    {
        _target = goal;
        while (_walkers.Count > goal && !_walkers[^1].Online)
        {
            _occupied.Remove(_walkers[^1].Who.Place);
            _walkers.RemoveAt(_walkers.Count - 1);
            Walking--;
        }
        long until = Environment.TickCount64 + 55;
        for (int batch = 0; batch < 24 && _walkers.Count < goal && !stop.IsCancellationRequested; batch++)
        {
            int index = _walkers.Count;
            long account = SimulatedAccounts.First + First + index;
            var who = all.Storage.Characters.Of(account).FirstOrDefault();
            if (who is null && Start(index) is { } place)
                who = all.Maker!.Of(account, place, _random);
            if (who is null)
                break;
            _occupied.Add(who.Place);
            _walkers.Add(new Walker(who, Sheet(who)) { Next = Environment.TickCount64 + _random.Next(1000, 17000) });
            Walking++;
            if (Environment.TickCount64 >= until)
                break;
        }
    }

    public int? Promote()
    {
        for (int left = _walkers.Count; left > 0; left--)
        {
            int index = _rotation++ % Math.Min(_target, _walkers.Count);
            Walker walker = _walkers[index];
            if (walker.Online || _views.Values.Any(view => view.Seen.ContainsKey(walker.Who.Id)))
                continue;
            all.Storage.Characters.Save(walker.Who);
            walker.Online = true;
            _occupied.Remove(walker.Who.Place);
            Walking--;
            return First + index;
        }
        return null;
    }

    public void Return(int number)
    {
        int index = number - First;
        if ((uint)index >= (uint)_walkers.Count || !_walkers[index].Online)
            return;
        Walker walker = _walkers[index];
        var who = all.Storage.Characters.Of(walker.Who.AccountId).FirstOrDefault() ?? walker.Who;
        _walkers[index] = new Walker(who, Sheet(who));
        _occupied.Add(who.Place);
        Walking++;
    }

    private void Advance(Walker walker, long now)
    {
        Place here = walker.Who.Place, at = here;
        int length = _random.Next(3, 12);
        List<Step> path = new(length);
        for (int i = 0; i < length; i++)
        {
            (Step Step, Place Place) chosen = default;
            int best = int.MinValue;
            foreach (var next in maps.Steps(at))
            {
                if (_occupied.Contains(next.Place))
                    continue;
                int score = _random.Next(10) + (walker.Direction == next.Step.Direction ? 6 : 0)
                    - (Math.Abs(walker.Direction - next.Step.Direction) == 4 ? 18 : 0)
                    - 4 * Math.Max(0, BotGround.Far(next.Place, walker.Home) - 40);
                if (score > best)
                    (chosen, best) = (next, score);
            }
            if (best == int.MinValue)
                break;
            path.Add(chosen.Step);
            walker.Direction = chosen.Step.Direction;
            at = chosen.Place;
        }
        walker.Next = now + _random.Next(4500, 21000) + 300 * path.Count;
        if (at == here)
            return;
        _occupied.Remove(here);
        _occupied.Add(at);
        walker.Path = new WalkPath(here.X, here.Y, here.Altitude, path);
        walker.Who = walker.Who with { Place = at, Direction = walker.Direction };
        walker.Version++;
        _steps++;
    }

    public async Task ClearAsync()
    {
        foreach (var (client, view) in _views)
            if (client.Visit == view.Visit && client.InWorld && view.Seen.Count > 0)
                await Population.TellAsync([(client, new ActorDespawn([.. view.Seen.Keys.Select(id => (ActorKind.Player, id))]))]);
        _views.Clear();
        _walkers.Clear();
        _occupied.Clear();
        Walking = 0;
    }

    public async Task TickAsync()
    {
        long now = Environment.TickCount64;
        if (now < _nextTick)
            return;
        _nextTick = now + 300;
        // A sweep takes about three seconds. Idle walkers do no pathfinding.
        int batch = (_walkers.Count + 9) / 10;
        for (int i = 0; i < batch; i++)
        {
            Walker walker = _walkers[_cursor++ % _walkers.Count];
            if (!walker.Online && walker.Next <= now)
                Advance(walker, now);
        }
        var viewers = all.Population.Everybody().Where(client => !client.IsSimulated && client.InWorld).ToArray();
        foreach (var gone in _views.Keys.Except(viewers).ToList())
            _views.Remove(gone);
        foreach (var client in viewers)
        {
            if (client.Character is not { Place: var here } || client.Changes)
                continue;
            if (!_views.TryGetValue(client, out var view) || view.Visit != client.Visit)
                _views[client] = view = new View(client.Visit);
            if (all.Fights.IsFighting(client))
                continue;
            var near = _walkers.Where(walker => !walker.Online && Population.InSight(here, walker.Who.Place))
                .OrderBy(walker => BotGround.Far(here, walker.Who.Place) - (view.Seen.ContainsKey(walker.Who.Id) ? 8 : 0))
                .Take(Visible).ToDictionary(walker => walker.Who.Id);
            List<(WakfuConnection, IToClient)> news = [];
            long[] left = [.. view.Seen.Keys.Except(near.Keys)];
            if (left.Length != 0)
            {
                news.Add((client, new ActorDespawn([.. left.Select(id => (ActorKind.Player, id))])));
                foreach (long id in left)
                    view.Seen.Remove(id);
            }
            List<SpawnedActor> arrived = [];
            foreach (var (id, walker) in near)
            {
                Place at = walker.Who.Place;
                if (!view.Seen.TryGetValue(id, out int seen))
                {
                    var sheet = walker.Sheet with { X = at.X, Y = at.Y, Altitude = at.Altitude, Direction = walker.Who.Direction };
                    arrived.Add(new SpawnedActor(ActorKind.Player, id, sheet.ForOthers()));
                }
                else if (seen + 1 == walker.Version && walker.Path is { } path)
                    news.Add((client, new ActorWalk(id, path)));
                else if (seen != walker.Version)
                    news.Add((client, new ActorTeleport(id, at.X, at.Y, at.Altitude)));
                view.Seen[id] = walker.Version;
            }
            foreach (var group in arrived.Chunk(8))
                news.Add((client, new ActorSpawn(group)));
            if (client.Visit == view.Visit && client.InWorld)
                await Population.TellAsync(news);
        }
    }
}
