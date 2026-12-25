using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>What a character has of its breed's spells, and which are at hand in each of its builds.</summary>
public static class SpellDeck
{
    /// <summary>From which level each place of the deck can be used, as the client has it.</summary>
    private static readonly int[] ActivePlaces = [0, 0, 0, 0, 0, 0, 10, 20, 30, 40, 60, 80];
    private static readonly int[] PassivePlaces = [10, 30, 50, 100, 150, 200];

    /// <summary>The one breed with all its places from the start, and more of them.</summary>
    private const int Bellaphone = 20, BellaphonePlaces = 18;

    public static SpellSheet Of(SpellBook book, int breed, int level, IReadOnlyList<Build> builds) =>
        new(level, [.. book.Of(breed, level).Select(spell => spell.Id)]) { Decks = [.. builds.Select(build => Of(book, breed, level, build))] };

    /// <summary>The spells of a build: those the player has chosen, else the first of its breed.</summary>
    public static DeckSheet Of(SpellBook book, int breed, int level, Build build)
    {
        List<Spell> spells = [.. book.Of(breed, level)];
        return new DeckSheet(build.Index, level,
            build.Active ?? [.. spells.Where(spell => !spell.IsPassive).Take(PlacesFor(breed, level)).Select(spell => spell.Id)],
            build.Passive ?? [.. spells.Where(spell => spell.IsPassive).Take(PassivePlaces.Count(from => from <= level)).Select(spell => spell.Id)],
            build.Mechanic);
    }

    /// <summary>Whether a character could have those spells at hand, each in a place it can already use.</summary>
    public static bool Allows(SpellBook book, int breed, int level, DeckSheet deck)
    {
        Dictionary<int, Spell> own = book.Of(breed, level).ToDictionary(spell => spell.Id);
        bool Fit(IReadOnlyList<int> chosen, bool passive, Func<int, bool> open) =>
            chosen.Where(spell => spell != 0).Distinct().Count() == chosen.Count(spell => spell != 0)
            && chosen.Select((spell, place) => spell == 0 || (open(place) && own.TryGetValue(spell, out Spell? known) && known.IsPassive == passive)).All(fine => fine);
        return Fit(deck.Active, false, place => breed == Bellaphone ? place < BellaphonePlaces : place < ActivePlaces.Length && ActivePlaces[place] <= level)
            && Fit(deck.Passive, true, place => place < PassivePlaces.Length && PassivePlaces[place] <= level);
    }

    private static int PlacesFor(int breed, int level) => breed == Bellaphone ? BellaphonePlaces : ActivePlaces.Count(from => from <= level);
}
