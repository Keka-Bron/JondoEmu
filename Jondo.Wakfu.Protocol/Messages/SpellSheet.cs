using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The spells a character has, all at one level, and which of them are ready to be used in its build.</summary>
/// <param name="All">Every one it has; each goes by its own number, which is also what the client says to cast it.</param>
public sealed record SpellSheet(int Level, IReadOnlyList<int> All)
{
    public static readonly SpellSheet None = new(1, []);

    /// <summary>In the order of the bar.</summary>
    public IReadOnlyList<int> Active { get; init; } = [];
    public IReadOnlyList<int> Passive { get; init; } = [];

    private const int OnlyDeck = 1, FirstBuild = 0, NoColour = 0;

    internal void WriteAll(WireWriter writer)
    {
        writer.Short(All.Count);
        foreach (int spell in All)
            writer.Long(spell).Int(spell).Short(Level);
        writer.Bool(false).Bool(false);                  // they do not have to be given again
    }

    internal void WriteDeck(WireWriter writer)
    {
        var deck = new WireWriter().Int(OnlyDeck).Byte(FirstBuild);
        foreach (IReadOnlyList<int> spells in new[] { Active, Passive })
        {
            deck.Int(spells.Count);
            foreach (int spell in spells)
                deck.Int(spell);
        }

        byte[] bytes = deck.Int(Level).Byte(NoColour).ToArray();
        writer.Short(bytes.Length).Raw(bytes);
    }
}
