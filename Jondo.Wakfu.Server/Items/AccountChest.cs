using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Items;

/// <summary>How a player has a tab of its chest.</summary>
public sealed record ChestTab(string Id, int Order)
{
    public string? Name { get; init; }
    public string? Colour { get; init; }
    public int? Icon { get; init; }
}

public interface IWakfuChests
{
    /// <summary>The tabs of an account that are not as they were at first.</summary>
    IReadOnlyList<ChestTab> Of(long accountId);

    void Save(long accountId, params IReadOnlyList<ChestTab> tabs);
}

public sealed class SqliteChests : IWakfuChests
{
    private readonly string _connection;

    public SqliteChests(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuChestTabs (Account INTEGER NOT NULL, Tab TEXT NOT NULL, Place INTEGER NOT NULL, Name TEXT, Colour TEXT, Icon INTEGER, PRIMARY KEY (Account, Tab))";
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ChestTab> Of(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Tab, Place, Name, Colour, Icon FROM WakfuChestTabs WHERE Account = $account";
        command.Parameters.AddWithValue("$account", accountId);
        using SqliteDataReader row = command.ExecuteReader();
        List<ChestTab> tabs = [];
        while (row.Read())
            tabs.Add(new ChestTab(row.GetString(0), row.GetInt32(1))
            {
                Name = row.IsDBNull(2) ? null : row.GetString(2), Colour = row.IsDBNull(3) ? null : row.GetString(3), Icon = row.IsDBNull(4) ? null : row.GetInt32(4),
            });
        return tabs;
    }

    public void Save(long accountId, params IReadOnlyList<ChestTab> tabs)
    {
        using SqliteConnection db = Open();
        foreach (ChestTab tab in tabs)
        {
            using SqliteCommand command = db.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO WakfuChestTabs VALUES ($account, $tab, $place, $name, $colour, $icon)";
            command.Parameters.AddWithValue("$account", accountId);
            command.Parameters.AddWithValue("$tab", tab.Id);
            command.Parameters.AddWithValue("$place", tab.Order);
            command.Parameters.AddWithValue("$name", (object?)tab.Name ?? DBNull.Value);
            command.Parameters.AddWithValue("$colour", (object?)tab.Colour ?? DBNull.Value);
            command.Parameters.AddWithValue("$icon", (object?)tab.Icon ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}

/// <summary>
/// What several characters have together, those of an account or of a guild. Its items are kept with the others, under
/// the number of its owner below zero; the bag of each is its tab.
/// </summary>
public sealed class AccountChest
{
    /// <summary>How many tabs there are when nobody says otherwise, and how many places each has.</summary>
    public const int Tabs = 10, Size = 100;

    /// <summary>Ours: the client has them in a list that scrolls and sets no limit, but is told of all of them on coming in.</summary>
    public const int MostTabs = 50;

    private readonly long _account;
    private readonly int _size;
    private readonly IWakfuItems _items;
    private readonly IWakfuChests _tabStore;
    private readonly ItemBook _book;
    private readonly Dictionary<string, ChestTab> _tabs = [];
    private readonly Dictionary<(string Tab, int Place), OwnedItem> _cells;
    private readonly HashSet<(string Tab, int Place)> _changed = [];
    private readonly HashSet<long> _gone = [];

    public AccountChest(long account, IWakfuItems items, IWakfuChests tabs, ItemBook book, int count = Tabs, int size = Size)
    {
        (_account, _items, _tabStore, _book, _size) = (account, items, tabs, book, size);
        foreach (ChestTab tab in tabs.Of(account))
            _tabs[tab.Id] = tab;
        Grow(count);
        _cells = items.Of(-account).ToDictionary(item => ($"{item.Bag}", item.Place));
        foreach (string tab in _cells.Keys.Select(at => at.Tab).Distinct())
            _tabs.TryAdd(tab, new ChestTab(tab, int.Parse(tab) - 1));    // there were more before: nothing is lost with them
    }

    /// <summary>Gives it the tabs it lacks to have so many; it never loses any.</summary>
    public void Grow(int count)
    {
        for (int tab = 0; tab < count; tab++)
            _tabs.TryAdd($"{tab + 1}", new ChestTab($"{tab + 1}", tab));
    }

    public IReadOnlyList<ChestTabSheet> Sheets =>
    [
        .. _tabs.Values.OrderBy(tab => tab.Order).Select(tab => new ChestTabSheet(tab.Id, _account, tab.Order, _size, tab.Name, tab.Colour, tab.Icon,
            [.. _cells.Where(cell => cell.Key.Tab == tab.Id).OrderBy(cell => cell.Key.Place).Select(cell => CellOf(cell.Key))])),
    ];

    private ChestCell CellOf((string Tab, int Place) at) =>
        _cells.GetValueOrDefault(at) is { } item ? new(at.Place, item.Sheet, item.Locked) : new(at.Place, null, false);

    private bool IsPlace(string tab, int place) => _tabs.ContainsKey(tab) && place >= 0 && place < _size;

    /// <summary>What has changed since the last time, for the client; it is kept before.</summary>
    public AccountChestCells? Changes()
    {
        if (_changed.Count == 0)
            return null;
        // What was taken whole went with its number, and is already kept as of whoever has it now: only what is still of the chest goes.
        List<long> gone = _gone.Count == 0 ? [] : [.. _items.Of(-_account).Select(item => item.Uid).Where(_gone.Contains).Except(_cells.Values.Select(item => item.Uid))];
        _items.Save(_changed.Select(at => _cells.GetValueOrDefault(at)).OfType<OwnedItem>(), gone);
        var news = new AccountChestCells(_changed.GroupBy(at => at.Tab).ToDictionary(tab => tab.Key, tab => (IReadOnlyList<ChestCell>)[.. tab.OrderBy(at => at.Place).Select(CellOf)]));
        _changed.Clear();
        _gone.Clear();
        return news;
    }

    private void Set((string Tab, int Place) at, OwnedItem? item)
    {
        if (_cells.Remove(at, out OwnedItem? before))
            _gone.Add(before.Uid);
        if (item is not null)
            _cells[at] = item with { Owner = -_account, Bag = long.Parse(at.Tab), Place = at.Place };
        _changed.Add(at);
    }

    /// <summary>How many of something a place would take.</summary>
    public int RoomFor(string tab, int place, OwnedItem item)
    {
        if (!IsPlace(tab, place))
            return 0;
        int stack = _book.Items.GetValueOrDefault(item.Kind)?.Stack ?? 1;
        return _cells.GetValueOrDefault((tab, place)) is not { } there ? stack
            : there.Quantity == 0 ? (there.Kind == item.Kind ? stack : 0)
            : there.Is(item) ? Math.Max(0, stack - there.Quantity) : 0;
    }

    /// <summary>Puts something in a place that has room for it.</summary>
    public void Put(string tab, int place, OwnedItem item)
    {
        (string, int) at = (tab, place);
        OwnedItem? there = _cells.GetValueOrDefault(at);
        Set(at, there is { Quantity: > 0 } ? there with { Quantity = there.Quantity + item.Quantity } : item with { Locked = there?.Locked ?? false });
    }

    /// <summary>Where there is something, by its number.</summary>
    public (string Tab, int Place)? Find(long uid) => _cells.Where(cell => cell.Value.Uid == uid).Select(cell => ((string, int)?)cell.Key).FirstOrDefault();

    public IReadOnlyList<(int Place, OwnedItem Item)> In(string tab) => [.. _cells.Where(cell => cell.Key.Tab == tab).OrderBy(cell => cell.Key.Place).Select(cell => (cell.Key.Place, cell.Value))];

    public OwnedItem? At(string tab, int place) => _cells.GetValueOrDefault((tab, place));

    /// <summary>Takes some of what there is in a place; a kept one stays, even with none.</summary>
    public void Take(string tab, int place, int quantity)
    {
        if (At(tab, place) is not { } item)
            return;
        OwnedItem rest = item with { Quantity = Math.Max(0, item.Quantity - quantity) };
        if (rest.Quantity == 0)
            rest = rest with { Uid = _items.NextUid() };                    // its number has gone with it
        Set((tab, place), rest.Quantity > 0 || item.Locked ? rest : null);
    }

    public void Move(string tab, int place, int quantity, string to, int toPlace)
    {
        if (At(tab, place) is not { Quantity: > 0 } item || !IsPlace(to, toPlace) || (tab, place) == (to, toPlace))
            return;
        quantity = Math.Min(quantity, item.Quantity);
        int room = Math.Min(quantity, RoomFor(to, toPlace, item));
        if (quantity > 0 && room > 0)
        {
            Take(tab, place, room);
            Put(to, toPlace, item with { Uid = room == item.Quantity ? item.Uid : _items.NextUid(), Quantity = room });
        }
        else if (quantity == item.Quantity && At(to, toPlace) is { Quantity: > 0, Locked: false } other && !item.Locked)
        {
            Set((tab, place), other);
            Set((to, toPlace), item);
        }
    }

    public void Keep(string tab, IEnumerable<int> places, bool kept)
    {
        foreach (int place in places)
            if (At(tab, place) is { } item)
                Set((tab, place), item.Quantity > 0 || kept ? item with { Locked = kept } : null);
    }

    public void Plan(string tab, IEnumerable<(int Place, int Kind)> places)
    {
        foreach (var (place, kind) in places)
            if (IsPlace(tab, place) && _book.Items.ContainsKey(kind))
                if (At(tab, place) is not { Quantity: > 0 } item)
                    Set((tab, place), new OwnedItem(_items.NextUid(), -_account, kind) { Quantity = 0, Locked = true });
                else if (item.Kind == kind)
                    Set((tab, place), item with { Locked = true });
    }

    /// <summary>Puts in order what is not kept in its place, and together what can be.</summary>
    public void Sort(string tab, Func<OwnedItem, IComparable> by, bool ascending)
    {
        if (!_tabs.ContainsKey(tab))
            return;
        List<OwnedItem> loose = [];
        foreach (int place in Enumerable.Range(0, _size).Where(place => At(tab, place) is { Locked: false }))
        {
            OwnedItem item = At(tab, place)!;
            int stack = _book.Items.GetValueOrDefault(item.Kind)?.Stack ?? 1;
            for (int each = 0; each < loose.Count && item.Quantity > 0; each++)
                if (loose[each].Is(item) && Math.Min(item.Quantity, stack - loose[each].Quantity) is var more and > 0)
                {
                    loose[each] = loose[each] with { Quantity = loose[each].Quantity + more };
                    item = item with { Quantity = item.Quantity - more };
                }
            if (item.Quantity > 0)
                loose.Add(item);
            Set((tab, place), null);
        }

        IEnumerable<OwnedItem> sorted = ascending ? loose.OrderBy(by).ThenBy(item => item.Kind) : loose.OrderByDescending(by).ThenBy(item => item.Kind);
        foreach (var (item, place) in sorted.Zip(Enumerable.Range(0, _size).Where(place => At(tab, place) is null).ToList()))
            Set((tab, place), item);
    }

    /// <summary>Gives a tab another look; null when there is no such tab.</summary>
    public ChestTab? Change(string tab, string? name, string? colour, int? icon)
    {
        if (!_tabs.TryGetValue(tab, out ChestTab? was))
            return null;
        ChestTab now = _tabs[tab] = was with { Name = name, Colour = colour, Icon = icon };
        _tabStore.Save(_account, now);
        return now;
    }

    /// <summary>A tab takes the place of another, and those between the two move by one: the order of every tab that has changed.</summary>
    public IReadOnlyList<ChestTab> MoveTab(string tab, string onto)
    {
        List<ChestTab> all = [.. _tabs.Values.OrderBy(each => each.Order)];
        int from = all.FindIndex(each => each.Id == tab), to = all.FindIndex(each => each.Id == onto);
        if (from < 0 || to < 0 || from == to)
            return [];
        int[] places = [.. all.Select(each => each.Order)];
        ChestTab moved = all[from];
        all.RemoveAt(from);
        all.Insert(to, moved);
        ChestTab[] now = [.. all.Select((each, at) => each with { Order = places[at] }).Where(each => each != _tabs[each.Id])];
        foreach (ChestTab each in now)
            _tabs[each.Id] = each;
        _tabStore.Save(_account, now);
        return now;
    }
}
