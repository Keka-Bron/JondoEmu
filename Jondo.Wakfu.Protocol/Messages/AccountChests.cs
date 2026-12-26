using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>A place of a chest. A kept place may hold none of an item: it waits for more of it.</summary>
/// <param name="Item">Null is nothing.</param>
public sealed record ChestCell(int Place, ItemSheet? Item, bool Kept)
{
    internal ProtoWriter Pack()
    {
        ProtoWriter cell = new ProtoWriter().Number(1, Place);
        return Item is null ? cell : cell.Message(2, Item.Pack()).Flag(3, Kept);
    }

    internal ProtoWriter PackFull() => new ProtoWriter().Message(1, Item!.Pack()).Number(2, Place).Flag(3, Kept);
}

/// <summary>One of the tabs of the chest of an account.</summary>
/// <param name="Order">Which it is, from 0.</param>
/// <param name="Name">Null is the one the client gives it.</param>
/// <param name="Colour">Red, green and blue in hexadecimal; null is the client's.</param>
/// <param name="Icon">Null is none.</param>
public sealed record ChestTabSheet(string Id, long Account, int Order, int Size, string? Name, string? Colour, int? Icon, IReadOnlyList<ChestCell> Cells)
{
    internal ProtoWriter Pack()
    {
        ProtoWriter tab = new ProtoWriter().Text(1, Id).Number(2, Account);
        if (Name is not null)
            tab.Text(3, Name);
        if (Colour is not null)
            tab.Text(4, Colour);
        tab.Number(5, Order).Number(6, Size - Cells.Count).Number(7, Size).Flag(8, false);
        var items = new ProtoWriter();
        foreach (ChestCell cell in Cells)
            items.Message(1, cell.PackFull());
        tab.Message(9, items);
        return Icon is { } icon ? tab.Number(10, icon) : tab;
    }
}

/// <summary>Some tabs of the chest of the account, whole.</summary>
/// <param name="Last">The chest is complete and can be opened.</param>
public sealed record AccountChestTabs(IReadOnlyList<ChestTabSheet> Tabs, bool Last) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Tabs.Count);
        foreach (ChestTabSheet tab in Tabs)
            writer.Block(tab.Pack().ToArray());
        writer.Bool(Last);
    }
}

/// <summary>How some places of the chest are now.</summary>
public sealed record AccountChestCells(IReadOnlyDictionary<string, IReadOnlyList<ChestCell>> Cells) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Cells.Count);
        foreach (var (tab, cells) in Cells)
        {
            var all = new ProtoWriter();
            foreach (ChestCell cell in cells)
                all.Message(1, cell.Pack());
            writer.ShortText(tab).Block(all.ToArray());
        }
    }
}

public sealed record AccountChestTabLook(string Tab, string? Name, string? Colour, int? Icon) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.ShortText(Tab);
        Maybe(Name);
        Maybe(Colour);
        writer.Int(Icon ?? -1);

        void Maybe(string? text)
        {
            if (text is null)
                writer.Byte(-1);
            else
                writer.ShortText(text);
        }
    }
}

public sealed record AccountChestOrder(IReadOnlyDictionary<string, int> Places) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Places.Count);
        foreach (var (tab, place) in Places)
            writer.ShortText(tab).Int(place);
    }
}

/// <summary>Ends a request that has changed nothing.</summary>
public sealed record AccountChestAnswer(byte Why) : IToClient
{
    public const byte Silent = 0, Closed = 1, Failed = 2;

    public void Write(WireWriter writer) => writer.Byte(Why);
}

/// <summary>Things of the bags for places of the chest.</summary>
public sealed record ChestPutRequest(IReadOnlyList<(string Tab, long Uid, int Place, int Quantity)> Items)
{
    public static ChestPutRequest Read(WireReader body)
    {
        List<(string, long, int, int)> items = [];
        for (int tabs = body.Short(); tabs > 0; tabs--)
        {
            string tab = body.ShortText();
            for (int left = body.Short(); left > 0; left--)
                items.Add((tab, body.Long(), body.Short(), body.Short()));
        }

        return new(items);
    }
}

/// <summary>Things of the chest for places of the bags.</summary>
public sealed record ChestTakeRequest(long Character, string Tab, IReadOnlyList<(int Place, int Quantity, long Bag, int BagPlace)> Items)
{
    public static ChestTakeRequest Read(WireReader body)
    {
        long character = body.Long();
        string tab = body.ShortText();
        return new(character, tab, [.. Enumerable.Range(0, body.Short()).Select(_ =>
        {
            body.Int();                                  // the kind of item, which is known
            return ((int)body.Short(), (int)body.Short(), body.Long(), (int)body.Short());
        })]);
    }
}

/// <summary>Things that change place inside of the chest.</summary>
public sealed record ChestMoveRequest(string Tab, IReadOnlyList<(int Place, int Quantity, string To, int ToPlace)> Items)
{
    public static ChestMoveRequest Read(WireReader body)
    {
        string tab = body.ShortText();
        return new(tab, [.. Enumerable.Range(0, body.Short()).Select(_ =>
        {
            int place = body.Short(), quantity = body.Short(), length = body.Byte();
            return (place, quantity, length == byte.MaxValue ? tab : System.Text.Encoding.UTF8.GetString(body.Raw(length)), body.Int());
        })]);
    }
}

/// <summary>Keeps places of a tab for what they have, or lets them go.</summary>
public sealed record ChestKeepRequest(string Tab, bool Kept, IReadOnlyList<int> Places)
{
    public static ChestKeepRequest Read(WireReader body) =>
        new(body.ShortText(), body.Bool(), [.. Enumerable.Range(0, body.Short()).Select(_ => body.Int())]);
}

/// <summary>Keeps empty places of a tab for some kinds of items.</summary>
public sealed record ChestPlanRequest(string Tab, IReadOnlyList<(int Place, int Kind)> Places)
{
    public static ChestPlanRequest Read(WireReader body) =>
        new(body.ShortText(), [.. Enumerable.Range(0, body.Short()).Select(_ => (body.Int(), body.Int()))]);
}

public enum ChestOrder : byte
{
    Kind = 0,
    Name = 1,
    Rarity = 2,
    Type = 3,
    Level = 4,
    Quantity = 5,
    Sockets = 6,
    Sublimations = 7,
}

public sealed record ChestSortRequest(string Tab, ChestOrder Order, bool Ascending, int Language)
{
    public static ChestSortRequest Read(WireReader body) => new(body.ShortText(), (ChestOrder)body.Byte(), body.Bool(), body.Byte());
}

/// <summary>Gives a tab another look; null is the client's own.</summary>
public sealed record ChestLookRequest(string Tab, string? Name, string? Colour, int? Icon)
{
    public static ChestLookRequest Read(WireReader body)
    {
        string tab = body.ShortText();
        int length = body.Byte();
        string? name = length == byte.MaxValue ? null : System.Text.Encoding.UTF8.GetString(body.Raw(length));
        string? colour = body.Bool() ? $"{body.Byte():X2}{body.Byte():X2}{body.Byte():X2}" : null;
        return new(tab, name, colour, body.Bool() ? body.Int() : null);
    }
}
