using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What there is in a place of a bar: a spell, an item, an emote… and the picture it is shown with.</summary>
public sealed record Shortcut(byte Kind, long Uid, int Id, int Picture)
{
    /// <summary>The kind of those that cast a spell; the others use items, do gestures and the like.</summary>
    public const byte OfSpell = 0;

    internal static Shortcut Read(WireReader body) => new(body.Byte(), body.Long(), body.Int(), body.Int());

    internal void Write(WireWriter writer) => writer.Byte(Kind).Long(Uid).Int(Id).Int(Picture);

    /// <summary>How many bars there are of each kind: those of the world, those of the fights and the one of a creature.</summary>
    private static readonly int[] Bars = [4, 4, 1];

    /// <summary>A place in one number, as the client says it: the kind of bar, which one of them, and where in it.</summary>
    public static int PlaceOf(int kind, int bar, int slot) => (kind << 16) + (bar << 8) + slot;

    public static bool IsPlace(int place) => place >> 16 is var kind and >= 0 && kind < Bars.Length && (place >> 8 & 0xFF) < Bars[kind];

    /// <summary>Every bar in order, the empty ones too: the client takes them one after another.</summary>
    public static void WriteAll(WireWriter writer, IReadOnlyDictionary<int, Shortcut> all)
    {
        writer.Short(Bars.Sum());
        for (int kind = 0; kind < Bars.Length; kind++)
            for (int bar = 0; bar < Bars[kind]; bar++)
            {
                var here = all.Where(each => each.Key >> 8 == PlaceOf(kind, bar, 0) >> 8).OrderBy(each => each.Key).ToList();
                writer.Byte(kind).Short(here.Count);
                foreach (var (place, shortcut) in here)
                {
                    writer.Short(place & 0xFF);
                    shortcut.Write(writer);
                }
            }
    }
}

/// <summary>What the player has changed in the bars of one of its characters since the last time it said so.</summary>
public sealed record ShortcutsRequest(long CharacterId, IReadOnlyList<int> Gone, IReadOnlyDictionary<int, Shortcut> Put)
{
    public static ShortcutsRequest Read(WireReader body)
    {
        long character = body.Long();
        int[] gone = [.. Enumerable.Range(0, (ushort)body.Short()).Select(_ => body.Int()).ToList()];
        Dictionary<int, Shortcut> put = [];
        for (int left = (ushort)body.Short(); left > 0; left--)
        {
            int place = body.Int();
            put[place] = Shortcut.Read(body);
        }

        return new(character, gone, put);
    }
}

/// <summary>A bag that is carried goes to another place, and the one that was there to where it was.</summary>
public sealed record BagMoved(long Uid, int Place, (long Uid, int Place)? Other) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(Uid).Byte(Place).Bool(Other is not null);
        if (Other is { } other)
            writer.Long(other.Uid).Byte(other.Place);
    }
}

/// <summary>The spells at hand of a character, for a client that has asked for one more.</summary>
public sealed record DeckNow(long CharacterId, DeckSheet Deck) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Int(Deck.Build).Short(Deck.Level);
        foreach (IReadOnlyList<int> spells in new[] { Deck.Active, Deck.Passive })
        {
            writer.Int(spells.Count);
            foreach (int spell in spells)
                writer.Int(spell);
        }

        writer.Byte(Deck.Mechanic);
    }
}

public sealed record DeckRefused : IToClient
{
    public void Write(WireWriter writer)
    {
    }
}
