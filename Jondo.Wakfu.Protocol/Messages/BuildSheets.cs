using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>One of the builds a character changes between: its own equipment, spells and aptitudes.</summary>
/// <param name="Level">The level it is played at, for who wants a lower one than its own.</param>
public sealed record BuildSheet(int Index, string Name, int Level = BuildSheet.OwnLevel, int Icon = 0)
{
    private const int OwnLevel = -1;

    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Index).Text(2, Name).Number(3, Level).Number(7, Icon);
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
