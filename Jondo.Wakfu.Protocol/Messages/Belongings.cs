using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What one build of a character wears: the item worn at each position.</summary>
/// <param name="Level">The level it is played at, for who wants a lower one than its own.</param>
public sealed record EquipmentSheet(int Index, int Level = EquipmentSheet.OwnLevel)
{
    private const int OwnLevel = -1;

    public IReadOnlyDictionary<int, long> Worn { get; init; } = new Dictionary<int, long>();

    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Index).Message(2, PackItems());

    internal ProtoWriter PackItems()
    {
        var sheet = new ProtoWriter();
        foreach (var (position, item) in Worn)
            sheet.Message(1, new ProtoWriter().Number(1, item).Number(2, position));
        return sheet.Number(53, Level);
    }

    internal static IReadOnlyDictionary<int, long> WornIn(ProtoReader sheet)
    {
        Dictionary<int, long> worn = [];
        foreach (ProtoReader each in sheet.Messages(1))
            worn[(int)(each.Number(2) ?? 0)] = each.Number(1) ?? 0;
        return worn;
    }
}

/// <summary>The items a character has among its equipment, worn in one build or another.</summary>
public sealed record CharacterEquipment(long CharacterId) : IToClient
{
    /// <summary>Packed as protobuf; empty is a character with nothing.</summary>
    public byte[] Items { get; init; } = [];

    public void Write(WireWriter writer) =>
        writer.Long(CharacterId).Int(Items.Length).Bool(false).Raw(Items); // not compressed
}

/// <summary>
/// Which of its equipment each character of the account wears in each build. This and <see cref="CharacterEquipment"/>
/// go before the character itself: a client that lacks either cannot even draw it.
/// </summary>
public sealed record AccountEquipment(IReadOnlyDictionary<long, IReadOnlyList<EquipmentSheet>> ByCharacter) : IToClient
{
    public void Write(WireWriter writer)
    {
        var account = new ProtoWriter();
        foreach (var (character, sheets) in ByCharacter)
            account.Message(1, PackSet(character, sheets));
        writer.Block(account.ToArray());
    }

    internal static ProtoWriter PackSet(long character, IReadOnlyList<EquipmentSheet> sheets)
    {
        var set = new ProtoWriter();
        foreach (EquipmentSheet sheet in sheets)
            set.Message(1, sheet.Pack());
        return set.Number(2, character);
    }
}

/// <summary>The kamas in the purse, which every character of the account shares.</summary>
public sealed record AccountKamas(long Amount) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Amount);
}

/// <summary>What there is in the purse after some change; the windows that show it hear of this one.</summary>
public sealed record PurseChanged(long Amount) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Amount);
}
