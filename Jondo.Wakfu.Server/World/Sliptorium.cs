using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.World;

/// <summary>The piano leads to a library shared only by the players of one Sliptorium run.</summary>
internal sealed class Sliptorium
{
    internal const int World = 325, Chest = 27553;
    private const int Book = 28959, Powder = 27093, Price = 50;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), byte> _books = new();
    private volatile bool _open;

    // Trigger cells 16129–16132, in the order A M E N. Only the leading
    // character of each connection occupies a cell outside combat.
    internal static bool Ready(Place user, IEnumerable<Place> players, IEnumerable<(int, int)> books)
    {
        if (user is not { World: World, Copy: not 0, X: 144, Y: -61 })
            return false;
        var held = players.Where(user.IsWith).Select(p => (p.X, p.Y)).Concat(books).ToHashSet();
        return held.Contains((143, -58)) && held.Contains((145, -59)) && held.Contains((146, -61));
    }

    internal ElementState? State(WorldElement e)
    {
        bool? shown = e.Id == Chest ? _open : e.Parameter switch
        {
            "1460" => !_books.ContainsKey((e.X, e.Y)),
            "1461" => _books.ContainsKey((e.X, e.Y)),
            _ => null
        };
        return shown is bool visible ? Scenery.AsMade(e) with { Visible = visible, Usable = visible } : null;
    }

    internal async Task UseAsync(WakfuConnection client, Place room, WorldElement e, int action,
        Scenery scenery, Population population, ItemHandler items)
    {
        await _turn.WaitAsync();
        try
        {
            if (client.Character is not { Place: var here } who || !here.IsWith(room)
                || client.Belongings is not { } bag || scenery.Elements is not { } data)
                return;
            var elements = data.Of(World);
            if (e.Id == 33061)
            {
                // The installed client sends the zero-based index (1 to borrow, 2 to read).
                if (action == 2)
                    await client.SendAsync(new ElementScript(e.Id, 3307));
                else if (action is 0 or 1)
                {
                    if (bag.Count(Powder) < Price)
                        await client.SendAsync(new ElementScript(e.Id, 3305));
                    else if (bag.Manufacture(new Dictionary<int, int> { [Powder] = Price }, [(Book, 1)], out var news, out var pending))
                    {
                        await client.SendAsync(new InventoryChanges(news, true));
                        if (pending.Count != 0)
                            await WaitingItems.ShowAsync(client, pending);
                        else
                            await items.GrantedAsync(client, who.Id, Book);
                    }
                }
                return;
            }
            if (e.Id == 27554)
            {
                if (!_open && action == 0 && elements.TryGetValue(Chest, out var chest)
                    && Ready(here, population.Everybody().Select(c => c.Character?.Place ?? default), _books.Keys))
                {
                    _open = true;
                    await scenery.ChangeAsync(room, chest, Scenery.AsMade(chest), appears: true);
                }
                return;
            }
            bool place = e.Parameter == "1460";
            if (action != 0 || State(e)?.Usable != true)
                return;
            var other = elements.Values.FirstOrDefault(x => x.X == e.X && x.Y == e.Y && x.Parameter == (place ? "1461" : "1460"));
            if (other is null)
                return;
            if (place)
            {
                if (!await items.TakeAsync(client, Book, 1))
                    return;
                _books[(e.X, e.Y)] = 1;
            }
            else
            {
                if (await items.GiveAsync(client, Book, 1, waits: false) != 1)
                    return;
                _books.TryRemove((e.X, e.Y), out _);
            }
            await scenery.ChangeAsync(room, e, Scenery.AsMade(e) with { Visible = false, Usable = false }, appears: false);
            await scenery.ChangeAsync(room, other, Scenery.AsMade(other), appears: true);
        }
        finally
        {
            _turn.Release();
        }
    }
}
