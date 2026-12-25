using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>What a character has of its breed's spells, and which are at hand until it chooses them itself.</summary>
public static class SpellDeck
{
    /// <summary>From which level each place of the deck can be used, as the client has it.</summary>
    private static readonly int[] ActivePlaces = [0, 0, 0, 0, 0, 0, 10, 20, 30, 40, 60, 80];
    private static readonly int[] PassivePlaces = [10, 30, 50, 100, 150, 200];

    /// <summary>The one breed with all its places from the start, and more of them.</summary>
    private const int Bellaphone = 20, BellaphonePlaces = 18;

    public static SpellSheet Of(SpellBook book, int breed, int level)
    {
        List<Spell> spells = [.. book.Of(breed, level)];
        int active = breed == Bellaphone ? BellaphonePlaces : ActivePlaces.Count(from => from <= level);
        return new SpellSheet(level, [.. spells.Select(spell => spell.Id)])
        {
            Active = [.. spells.Where(spell => !spell.IsPassive).Take(active).Select(spell => spell.Id)],
            Passive = [.. spells.Where(spell => spell.IsPassive).Take(PassivePlaces.Count(from => from <= level)).Select(spell => spell.Id)],
        };
    }
}
