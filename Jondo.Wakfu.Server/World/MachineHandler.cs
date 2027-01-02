using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>The machines, chests, lamps and seats of the worlds, and the breaking of items.</summary>
public sealed class MachineHandler(ItemHandler items, QuestHandler quests, Travels travels, Scenery scenery, Population population, TimeProvider clock, Action<string> log)
{
    private const int MostTimes = 999, Off = 0, On = 1;
    private const short Opened = 0;

    /// <summary>Ours: how long a chest stays open when its row does not say, or says for ever; and from how many groups of monsters what is in it may come.</summary>
    private static readonly TimeSpan _shortest = TimeSpan.FromSeconds(30), _forEver = TimeSpan.FromMinutes(30);
    private const int Draws = 6, FewestKamas = 5, MostKamas = 25;

    internal static double RecycledValue(Item kind, OwnedItem item) =>
        (double)kind.Worth * item.Quantity * (kind.BreaksInto == Item.Shard && kind.MostSockets > 0 && item.Sockets.Count == 0 ? 1.2 : 1);

    private readonly ConcurrentDictionary<WakfuConnection, (Place Here, WorldElement Seat)> _seated = [];
    private IReadOnlyDictionary<int, ExchangeMachine> _machines = new Dictionary<int, ExchangeMachine>();
    private IReadOnlyDictionary<int, LootChest> _chests = new Dictionary<int, LootChest>();

    /// <summary>By their entrances.</summary>
    public IReadOnlyDictionary<int, Rift> Rifts { get; private set; } = new Dictionary<int, Rift>();

    /// <summary>Whether somebody may go into a rift; who may not has been told why.</summary>
    public Func<WakfuConnection, Rift, Task<bool>> MayEnter { get; set; } = (_, _) => Task.FromResult(true);

    public void UseClient(string folder) => (_machines, _chests, Rifts) = (ExchangeMachine.All(folder), LootChest.All(folder), Rift.All(folder));

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["MachineExchangeRequest"] = (client, body) => ExchangeAsync(client, MachineExchangeRequest.Read(body));
        handlers["WaitingBreakRequest"] = (client, body) =>
        {
            body.Long();                                 // whose they are
            return handlers["RecycleRequest"](client, body);
        };
        handlers["RecycleRequest"] = (client, body) =>
        {
            long[] uids = new long[body.Short()];
            for (int at = 0; at < uids.Length; at++)
                uids[at] = body.Long();
            return BreakAsync(client, uids);
        };
    }

    /// <summary>The rewards of the ranks of a troupe, whose machine stands nowhere: its client asks for them in its own window, and gives no element (daP.b).</summary>
    private const int RankRewards = 150, Nowhere = -1;

    /// <summary>The machine somebody asks for, if it is at one like that.</summary>
    private int? MachineOf(WakfuConnection client, MachineExchangeRequest asked) => asked is { ElementId: Nowhere, Machine: RankRewards } ? RankRewards
        : travels.AtHand(client, asked.ElementId) is { Kind: ElementKind.ExchangeMachine } element && int.TryParse(element.Parameter, out int id) && id == asked.Machine ? id : null;

    private async Task ExchangeAsync(WakfuConnection client, MachineExchangeRequest asked)
    {
        if (client is not { Character: { } character, Account: { } account } || asked.Times is < 1 or > MostTimes || items.IsBusy(client)
            || MachineOf(client, asked) is not { } id
            || _machines.GetValueOrDefault(id)?.Exchanges.GetValueOrDefault(asked.Exchange) is not { } exchange
            || items.BagsOf(client, asked.CharacterId) is not { } belongings || !Qualifies())
        {
            log($"character {client.Character?.Id} cannot make exchange {asked.Exchange} of machine {asked.Machine}");
            return;
        }

        // Its window lets the player choose which of those that are together makes the exchange: that one has to meet what it asks for, and pays.
        bool Qualifies() => asked.CharacterId == character.Id ? quests.QuestionsOf(client)?.Holds(exchange.When) != false
            : quests.AskHeroes(client, questions => questions.Holds(exchange.When)).GetValueOrDefault(asked.CharacterId);

        int times = asked.Times;
        var inputs = new Dictionary<int, int>();
        foreach (var (kind, quantity) in exchange.Wants)
        {
            long sum = inputs.GetValueOrDefault(kind) + (long)quantity * times;
            if (quantity < 0 || sum > int.MaxValue)
                return;
            if (sum > 0)                                 // one of them, the way to the Temple of Scriptures, costs no token at all
                inputs[kind] = (int)sum;
        }
        if (exchange.Gives.Any(g => g.Quantity <= 0 || (long)g.Quantity * times > int.MaxValue))
            return;
        var output = exchange.Gives.Select(g => (g.Item, g.Quantity * times)).ToArray();
        long debit = (long)Math.Max(exchange.Kamas, 0) * times, credit = (long)Math.Max(exchange.GivesKamas, 0) * times, orbs = (long)Math.Max(exchange.Orbs, 0) * times;
        if (!belongings.Manufacture(inputs, output, out var changes, out var waiting, account.Id, debit, credit, orbs: orbs))
            return;
        if (debit != 0 || credit != 0)
            await client.SendAsync(new PurseChanged(items.Kamas(account.Id)));
        if (orbs != 0)
            await items.TellWorthAsync(client, belongings.Owner);
        foreach (var change in changes)
            await client.SendAsync(new InventoryChanges([change], Announced: true) { CharacterId = belongings.Owner });
        await WaitingItems.ShowAsync(client, waiting);
        log($"character {belongings.Owner} makes exchange {exchange.Id} of machine {id}, {times} times");
    }

    /// <summary>Gets rid of items: those that can be broken leave shards and powder.</summary>
    private async Task BreakAsync(WakfuConnection client, IEnumerable<long> uids)
    {
        long[] asked = [.. uids.Distinct()];             // all of one character, who may be a hero
        if ((asked.Select(uid => items.With(client, uid)).FirstOrDefault(each => each is not null) ?? client.Belongings) is not { } belongings || items.IsBusy(client))
            return;
        Dictionary<int, double> pieces = [];
        List<OwnedItem> inputs = [];
        foreach (long uid in asked)
        {
            if ((belongings.Find(uid) ?? client.Waiting.Find(each => each.Uid == uid)) is not { Locked: false } item
                || (item.Bag <= 0 && item.Bag != OwnedItem.Pending) || belongings.KindOf(item) is not { BreaksInto: > 0 } kind)
                continue;
            inputs.Add(item);
            pieces[kind.BreaksInto] = pieces.GetValueOrDefault(kind.BreaksInto) + RecycledValue(kind, item);
        }
        if (inputs.Count == 0 || inputs.Sum(i => (long)i.Quantity) > int.MaxValue || pieces.Values.Sum() >= int.MaxValue - pieces.Count)
            return;
        List<(int Item, int Quantity)> output = [];
        foreach (var (piece, worth) in pieces)
        {
            int whole = (int)worth + (Random.Shared.NextDouble() < worth % 1 ? 1 : 0);
            if (whole > 0)
                output.Add((piece, whole));
        }
        if (!belongings.Manufacture(new Dictionary<int, int>(), output, out var news, out var pending, recycled: inputs))
            return;
        var taken = inputs.Where(i => i.Bag == OwnedItem.Pending).Select(i => (i, 0)).ToList();
        if (taken.Count > 0)
            await WaitingItems.TakenAsync(client, taken);
        if (news.Count > 0)
            await client.SendAsync(new InventoryChanges(news, Announced: false));
        await WaitingItems.ShowAsync(client, pending);
        await client.SendAsync(new ItemsRecycled(inputs.Sum(i => i.Quantity), output.Sum(p => p.Quantity)));
    }

    /// <summary>Somebody does something with one of them.</summary>
    /// <returns>False when it is none of these.</returns>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        const int sits = 6, stands = 7, enters = 11, opens = 22;
        switch (element.Kind)
        {
            case ElementKind.Stool when action == sits:
                await SitAsync(client, element);
                return true;
            case ElementKind.Stool when action == stands:
                await StandAsync(client);
                return true;
            case ElementKind.StreetLight:
                await ChangeAsync(client.Character!.Place, element, StateOf(element, client.Character.Place) == On ? Off : On);
                return true;
            case ElementKind.RiftEntrance when action == enters && int.TryParse(element.Parameter, out int id) && Rifts.GetValueOrDefault(id) is { } rift:
                if (await MayEnter(client, rift))
                    await travels.ThroughAsync(client, rift.Teleporter);
                return true;
            case ElementKind.LootChest when action == opens:
                await OpenAsync(client, element);
                return true;
            default:
                return false;
        }
    }

    private int StateOf(WorldElement element, Place here) => scenery.Changed.TryGetValue((element.Id, here.Copy), out ElementState? now) ? now.State : element.State;

    /// <summary>Something is in another state, and everybody around sees it.</summary>
    private Task ChangeAsync(Place here, WorldElement element, int state, long? sitter = null)
    {
        ElementState now = Scenery.AsMade(element) with { State = (short)state, Sitter = sitter };
        scenery.Changed[(element.Id, here.Copy)] = now;
        Place place = here with { X = element.X, Y = element.Y, Altitude = element.Altitude };
        return Population.TellAsync(population.Everybody().Where(client => client.Character is { } character && Population.InSight(character.Place, place))
            .Select(client => (client, (IToClient)new ElementChanges(now))));
    }

    private async Task SitAsync(WakfuConnection client, WorldElement seat)
    {
        await StandAsync(client);
        if (client.Character is not { } character || _seated.Values.Any(each => each.Seat.Id == seat.Id) || !_seated.TryAdd(client, (character.Place, seat)))
            return;
        await ChangeAsync(character.Place, seat, seat.State, character.Id);
        var sits = new SitsDown(character.Id, seat.Id);
        await client.SendAsync(sits);
        await population.TellAroundAsync(client, sits);
    }

    /// <summary>Somebody gets up, or is not there any more.</summary>
    /// <param name="slowly">Its client waits to be told that it may.</param>
    public async Task StandAsync(WakfuConnection client, bool slowly = false)
    {
        _drawing.TryRemove(client, out _);
        if (!_seated.TryRemove(client, out var seated))
            return;
        await ChangeAsync(seated.Here, seated.Seat, seated.Seat.State, 0);
        if (client.Character is not { } character)
            return;
        var up = new GetsUp(character.Id, slowly);
        await Population.TellAsync([(client, up)]);
        await population.TellAroundAsync(client, up);
    }

    /// <summary>
    /// Those that the client calls by the name of what they give: the wells, fountains and pumps have water in them, and so on.
    /// It says how long each takes to have some more; what has always some stays as it is.
    /// </summary>
    internal static readonly IReadOnlyDictionary<int, int> Named = new Dictionary<int, int>
    {
        [51] = Water, [52] = Water, [54] = Water, [55] = Water, [56] = Water, [67] = Water, [102] = Water,
        [53] = Pebbles, [57] = 7353, [260] = 16071, [314] = 17832, [318] = 18247, [360] = 14539, [364] = 28966,
    };

    /// <summary>How much water comes at a time is in the client too, in a list that has nothing else (2508).</summary>
    private const int Water = 2340, Buckets = 100, Pebbles = 8202;

    /// <summary>Told of whoever has broken a rock of a prison.</summary>
    public Func<WakfuConnection, Task> Broke { get; set; } = _ => Task.CompletedTask;

    /// <summary>What each one is taking something out of, and from when on it may have it.</summary>
    private readonly ConcurrentDictionary<WakfuConnection, (WorldElement From, DateTimeOffset Over)> _drawing = [];

    /// <summary>The chest that something is, if somebody may open it now.</summary>
    private LootChest? ChestFor(WakfuConnection client, WorldElement element) =>
        client is { Character: { } character, Account: { } account, Belongings: { } belongings } && int.TryParse(element.Parameter, out int id) && _chests.GetValueOrDefault(id) is { } chest
            && StateOf(element, character.Place) == element.State && quests.QuestionsOf(client)?.Holds(chest.When) != false
            && (chest.Item == 0 || belongings.Count(chest.Item) >= chest.Quantity) && (chest.Kamas <= 0 || items.Kamas(account.Id) >= chest.Kamas) ? chest : null;

    /// <summary>Somebody begins to open one, or to draw from it: it has what is in it once it has been busy for as long as the client says.</summary>
    private async Task OpenAsync(WakfuConnection client, WorldElement element)
    {
        _drawing.TryRemove(client, out _);
        if (ChestFor(client, element) is not { } chest)
            log($"character {client.Character?.Id} cannot open chest {element.Id}");
        else if (chest.Lasts <= 0)
            await OpenedAsync(client, element, chest);
        else
        {
            TimeSpan lasts = TimeSpan.FromSeconds(chest.Lasts);
            _drawing[client] = (element, clock.GetUtcNow() + lasts - TimeSpan.FromMilliseconds(CraftHandler.Hurry));
            await client.SendAsync(new DrawStarts(client.Character!.Id, element.Id, (long)lasts.TotalMilliseconds));
        }
    }

    /// <summary>Its client says that it is done with one, or that it has left it.</summary>
    internal async Task DrawnAsync(WakfuConnection client, bool done)
    {
        if (!_drawing.TryRemove(client, out var drawing) || !done || clock.GetUtcNow() < drawing.Over || items.IsBusy(client) || travels.AtHand(client, drawing.From.Id) is null)
            return;
        if (ChestFor(client, drawing.From) is { } chest)     // somebody else may have been quicker
            await OpenedAsync(client, drawing.From, chest);
        else
            log($"character {client.Character?.Id} cannot open chest {drawing.From.Id} any more");
    }

    private async Task OpenedAsync(WakfuConnection client, WorldElement element, LootChest chest)
    {
        if (client is not { Character: { } character, Belongings: { } belongings } || (chest.Kamas > 0 && !await items.PayAsync(client, -chest.Kamas)))
            return;
        int id = chest.Id;
        if (chest.Item != 0 && chest.TakesIt)
            await items.TakeAsync(client, chest.Item, chest.Quantity);
        if (Named.TryGetValue(id, out int own))
        {
            if (chest.Rest != 0)
            {
                await ChangeAsync(character.Place, element, OpenedOf(element));
                CloseAsync(character.Place, element, TimeSpan.FromSeconds(chest.Rest));
            }

            await items.GiveAsync(client, own, own == Water ? Buckets : 1);
            if (id == 314)
                await quests.WildWoolAsync(client, belongings.Count(own));
            if (id is 260 or 318)                        // the ice cores of Chillberg Island, and the sap
                await quests.DrawnAsync(client, id, own, chest.When);
            if (own == Pebbles)
                await Broke(client);
            return;
        }

        await ChangeAsync(character.Place, element, OpenedOf(element));
        TimeSpan rest = chest.Rest < 0 ? _forEver : TimeSpan.FromSeconds(Math.Max(chest.Rest, _shortest.TotalSeconds));
        CloseAsync(character.Place, element, rest);
        IReadOnlyList<(int Item, int Quantity)> inside = Inside(client, character, element);
        foreach (var (item, quantity) in inside)
            await items.GiveAsync(client, item, quantity);
        if (inside.Count == 0)
            await items.PayAsync(client, Random.Shared.Next(FewestKamas, MostKamas + 1));
        log($"character {character.Id} opens chest {element.Id}: {inside.Count} things");
    }

    /// <summary>
    /// How a chest is once open. The client only opens those in state 1 and leaves them in 0 (bEM.dVH), but has no picture of that for
    /// most: these are left as it has them while they are being opened, and only what has no other picture at all goes away.
    /// </summary>
    private short OpenedOf(WorldElement chest)
    {
        if (scenery.Looks is not { } looks)
            return Opened;
        HashSet<short> drawn = [.. looks.DrawingsOf(chest).SelectMany(drawing => looks.StillsOf(drawing)).Where(still => still.Value.Length > 0).Select(still => still.Key)];
        return drawn.Contains(Opened) ? Opened : _open.Where(state => looks.HasItsOwn(chest, state)).Concat(_open.Where(drawn.Contains)).FirstOrDefault(Opened);
    }

    private static readonly short[] _open = [3, 2];

    private async void CloseAsync(Place here, WorldElement element, TimeSpan after)
    {
        await Task.Delay(after, clock);
        await ChangeAsync(here, element, element.State);
    }

    /// <summary>
    /// Ours, for the client does not say what the chests have in them: something of what the monsters that live nearest
    /// leave, each kind with its own luck. Where none lives there are some kamas.
    /// </summary>
    private IReadOnlyList<(int Item, int Quantity)> Inside(WakfuConnection client, WakfuCharacter who, WorldElement element)
    {
        (Place place, DungeonRun? run) = (who.Place, client.Run);
        bool May(int item) => quests.MayFall(client, who.Id, item);
        Monster[] around = [.. (population.Monsters?.In(place.World) ?? []).SelectMany(group => group.Monsters)
            .OrderBy(monster => Math.Abs(monster.Place.X - element.X) + Math.Abs(monster.Place.Y - element.Y)).Take(Draws).Select(monster => monster.Kind)];
        IReadOnlyList<(int, int)> found = Loot.Of(around, 0, Random.Shared, gain: 200, run, may: May);
        return found.Count > 0 ? found : [.. around.SelectMany(kind => kind.Drops).Where(drop => !drop.Stele && Loot.Allows(drop, run, rift: false) && (!drop.Conditional || May(drop.Item))).OrderByDescending(drop => drop.Rate).Take(1).Select(drop => (drop.Item, 1))];
    }
}
