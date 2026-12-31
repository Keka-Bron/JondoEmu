using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>One of the builds a character changes between: its own equipment, spells and characteristics.</summary>
/// <param name="Level">The level it is played at, for who wants a lower one than its own.</param>
public sealed record BuildSheet(int Index, string Name, int Level = BuildSheet.OwnLevel, int Icon = 0)
{
    public const int OwnLevel = -1;

    /// <summary>It is one of those that everybody has for each bracket of levels: it is not deleted, and its level stays.</summary>
    public bool IsFixed { get; init; }

    internal ProtoWriter Pack()
    {
        ProtoWriter sheet = new ProtoWriter().Number(1, Index).Text(2, Name).Number(3, Level).Number(7, Icon);
        return IsFixed ? sheet.Flag(8, true) : sheet;
    }

    internal static BuildSheet Read(byte[] bytes)
    {
        var sheet = new ProtoReader(bytes);
        return new BuildSheet((int)(sheet.Number(1) ?? 0), sheet.Text(2) ?? "", (int)(sheet.Number(3) ?? OwnLevel), (int)(sheet.Number(7) ?? 0));
    }
}

/// <summary>The builds of a character and which one it wears.</summary>
public sealed record BuildSheets(int Active, IReadOnlyList<BuildSheet> Sheets)
{
    public byte[] Pack()
    {
        ProtoWriter all = new ProtoWriter().Number(1, Active);
        foreach (BuildSheet sheet in Sheets)
            all.Message(2, sheet.Pack());
        return all.ToArray();
    }
}

/// <summary>
/// A build as the player has left it. What it has not touched does not come: then that part stays as it was. A build
/// with a new number is a new one.
/// </summary>
public sealed record BuildSaveRequest(long CharacterId, BuildSheet Sheet)
{
    public IReadOnlyDictionary<int, long>? Worn { get; init; }
    public DeckSheet? Deck { get; init; }
    public IReadOnlyDictionary<int, int>? Points { get; init; }

    public static BuildSaveRequest Read(WireReader body)
    {
        long character = body.Long();
        BuildSheet sheet = BuildSheet.Read(body.Block());
        byte[] worn = body.Block(), deck = body.Block(), points = body.Block();
        return new BuildSaveRequest(character, sheet)
        {
            Worn = worn.Length > 0 ? EquipmentSheet.WornIn(new ProtoReader(worn)) : null,
            Deck = deck.Length > 0 ? DeckSheet.Read(sheet.Index, new WireReader(deck)) : null,
            Points = points.Length > 0 ? AptitudeSheet.PointsIn(new ProtoReader(points)) : null,
        };
    }
}

/// <summary>How the saving of a build has gone, by the client's codes.</summary>
public enum BuildSaved
{
    /// <summary>The first after all is a second build before its level; the next, one saved once the places of a fight are taken.</summary>
    Ok = 0, SomeItemsLeftOut = 1, TooSoon = 2, InFight = 3, FixedLevel = 4, WrongLevel = 6, WrongItems = 7, WrongSpells = 8, WrongPoints = 9, CannotBeMade = 10,
}

/// <summary>A build is now like this, saved or not: the client cannot do without the sheets when it is refused.</summary>
public sealed record BuildNow(long CharacterId, int Index, BuildSaved Result) : IToClient
{
    public BuildSheet? Sheet { get; init; }
    public EquipmentSheet Worn { get; init; } = new(0);
    public DeckSheet Deck { get; init; } = new(0, 1, [], []);
    public AptitudeSheet Points { get; init; } = new(0, BuildSheet.OwnLevel);

    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Int(Index).Byte((int)Result).Bool(Sheet is not null);
        if (Sheet is null)
            return;
        writer.Block(Sheet.Pack().ToArray());
        WriteParts(writer, Worn, Deck, Points);
    }

    internal static void WriteParts(WireWriter writer, EquipmentSheet worn, DeckSheet deck, AptitudeSheet points)
    {
        var spells = new WireWriter();
        deck.Write(spells);
        writer.Block(worn.PackItems().ToArray()).Block(spells.ToArray()).Block(points.PackPoints().ToArray());
    }
}

/// <summary>Somebody who is taking its place in a fight comes to it at another level.</summary>
/// <param name="Level">What the others read in its window (cIQ), so its own as well when it is back at it.</param>
public sealed record FighterLevelNow(int FightId, long CharacterId, int Level) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(FightId).Long(CharacterId).Int(Level);
}

/// <summary>A character has the build of a bracket of levels from now on.</summary>
public sealed record LevelBuildOpened(long CharacterId, BuildSheet Sheet, EquipmentSheet Worn, DeckSheet Deck, AptitudeSheet Points) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Byte(Sheet.Index).Short(Sheet.Level).Int(Sheet.Icon).Bool(true);
        BuildNow.WriteParts(writer, Worn, Deck, Points);
    }
}

/// <summary>Which build of a character: the one it plays from now on, or the one to be forgotten.</summary>
public readonly record struct BuildRequest(long CharacterId, int Index)
{
    public static BuildRequest Read(WireReader body) => new(body.Long(), body.Byte());
}

public sealed record BuildInUse(long CharacterId, int Index) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Byte(Index);
}

public sealed record BuildGone(long CharacterId, int Index, bool Failed) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Byte(Index).Bool(Failed);
}

/// <summary>To take an item off every build that has it.</summary>
public readonly record struct TakeOffAllRequest(long CharacterId, long Uid)
{
    public static TakeOffAllRequest Read(WireReader body) => new(body.Long(), body.Long());
}

/// <summary>What the builds of a character wear, now that one item is in none of them.</summary>
public sealed record WornInNone(long CharacterId, long Uid, IReadOnlyList<EquipmentSheet> Sheets) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] set = new ProtoWriter().Message(1, AccountEquipment.PackSet(CharacterId, Sheets)).ToArray();
        writer.Long(CharacterId).Long(Uid).Short(set.Length).Raw(set).Int(Sheets.Count);
    }
}
