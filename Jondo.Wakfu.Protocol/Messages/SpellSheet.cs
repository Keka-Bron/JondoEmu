using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The spells that are ready to be used in one build.</summary>
/// <param name="Active">In the order of the bar; 0 is a place without one.</param>
/// <param name="Mechanic">Which of the ways of its breed it plays, for those that have several.</param>
public sealed record DeckSheet(int Build, int Level, IReadOnlyList<int> Active, IReadOnlyList<int> Passive, int Mechanic = 0)
{
    private const int MostSpells = 64;

    internal void Write(WireWriter writer)
    {
        foreach (IReadOnlyList<int> spells in new[] { Active, Passive })
        {
            writer.Int(spells.Count);
            foreach (int spell in spells)
                writer.Int(spell);
        }

        writer.Int(Level).Byte(Mechanic);
    }

    internal static DeckSheet Read(int build, WireReader body)
    {
        int[] Many()
        {
            int count = body.Int();
            return count is >= 0 and <= MostSpells
                ? [.. Enumerable.Range(0, count).Select(_ => body.Int())] : throw new InvalidDataException("too many spells in a deck");
        }

        int[] active = Many(), passive = Many();
        return new DeckSheet(build, body.Int(), active, passive, body.Left > 0 ? body.Byte() : 0);
    }
}

/// <summary>How far a Bellaphone has gone with each dragon, and the one it follows; 0 leaves it to the client.</summary>
public sealed record LineageSheet(IReadOnlyDictionary<int, int> Levels, int Active)
{
    internal void Write(WireWriter writer)
    {
        writer.Byte(Levels.Count);
        foreach (var (lineage, level) in Levels)
            writer.Byte(lineage).Int(level);
        writer.Byte(Active);
    }
}

/// <summary>The same once it has changed, alone: BREED_SPECIFIC among the client's forms of a character, which begins with the Gobgob of the Osamodas.</summary>
public sealed record LineageNow(long CharacterId, LineageSheet Lineage) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter part = new WireWriter().Byte((int)CharacterForm.OfItsBreed).Bool(false).Bool(true);
        Lineage.Write(part);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }
}

/// <summary>The spells a character did not have before. Its client says so in the chat, and lets them be put at hand.</summary>
public sealed record SpellsLearned(long CharacterId, int Level, IReadOnlyList<int> Spells) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId);
        foreach (int spell in Spells)
            writer.Int(spell).Long(spell).Short(Level);
    }
}

/// <summary>The spells a character has, all at one level, and which of them are ready to be used in each build.</summary>
/// <param name="All">Every one it has; each goes by its own number, which is also what the client says to cast it.</param>
public sealed record SpellSheet(int Level, IReadOnlyList<int> All)
{
    public static readonly SpellSheet None = new(1, []);

    public IReadOnlyList<DeckSheet> Decks { get; init; } = [new(0, 1, [], [])];

    internal void WriteAll(WireWriter writer)
    {
        writer.Short(All.Count);
        foreach (int spell in All)
            writer.Long(spell).Int(spell).Short(Level);
        writer.Bool(false).Bool(false);                  // they do not have to be given again
    }

    internal void WriteDecks(WireWriter writer)
    {
        var all = new WireWriter().Int(Decks.Count);
        foreach (DeckSheet deck in Decks)
            deck.Write(all.Byte(deck.Build));
        byte[] bytes = all.ToArray();
        writer.Short(bytes.Length).Raw(bytes);
    }
}
