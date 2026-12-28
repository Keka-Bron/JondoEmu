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

    /// <param name="lineageAt">How far the character has gone with each dragon, for the passives that are earned so.</param>
    public static SpellSheet Of(SpellBook book, int breed, int level, IReadOnlyList<Build> builds, Func<int, int>? lineageAt = null) =>
        new(level, [.. book.Of(breed, level, lineageAt).Select(spell => spell.Id)]) { Decks = [.. builds.Select(build => Of(book, breed, level, build, lineageAt))] };

    /// <summary>
    /// The spells of a build: those the player has chosen, else the first of its breed. It goes with the level the build is
    /// kept at, if any: with a number there the client opens no more spells nor places when the character gains a level.
    /// </summary>
    public static DeckSheet Of(SpellBook book, int breed, int level, Build build, Func<int, int>? lineageAt = null)
    {
        level = build.LevelAt(level);
        Dictionary<int, Spell> own = book.Of(breed, level, lineageAt).ToDictionary(spell => spell.Id);
        // A saved build may have been made at another level, or with what had not been earned. Keep the slots
        // and the saved build intact so a later change can restore the deck.
        int[] Choose(IReadOnlyList<int>? saved, bool passive)
        {
            int open = PlacesFor(breed, level, passive);
            if (saved is null)
                return [.. own.Values.Where(spell => spell.IsPassive == passive).Take(open).Select(spell => spell.Id)];
            HashSet<int> seen = [];
            return [.. saved.Select((id, slot) => Fits(own, passive, open, seen, id, slot) ? id : 0)];
        }
        return new DeckSheet(build.Index, build.Level > 0 ? level : build.Level, Choose(build.Active, false), Choose(build.Passive, true), build.Mechanic);
    }

    /// <summary>Whether a character could have those spells at hand, each in a place it can already use.</summary>
    public static bool Allows(SpellBook book, int breed, int level, DeckSheet deck, Func<int, int>? lineageAt = null)
    {
        Dictionary<int, Spell> own = book.Of(breed, level, lineageAt).ToDictionary(spell => spell.Id);
        bool Valid(IReadOnlyList<int> chosen, bool passive)
        {
            int open = PlacesFor(breed, level, passive);
            HashSet<int> seen = [];
            return chosen.Select((id, slot) => Fits(own, passive, open, seen, id, slot)).All(ok => ok);
        }
        return Valid(deck.Active, false) && Valid(deck.Passive, true);
    }

    /// <summary>A deck whose places with a passive of the breed that has not been earned yet are empty.</summary>
    internal static DeckSheet WithoutUnearned(SpellBook book, int breed, DeckSheet deck, Func<int, int>? lineageAt)
    {
        HashSet<int> earned = [.. book.Of(breed, int.MaxValue, lineageAt).Select(spell => spell.Id)];
        return deck with { Passive = [.. deck.Passive.Select(id => id == 0 || earned.Contains(id) || book.Spell(id)?.Breed != breed ? id : 0)] };
    }

    private static bool Fits(Dictionary<int, Spell> own, bool passive, int open, HashSet<int> seen, int id, int slot) =>
        id == 0 || slot < open && own.TryGetValue(id, out Spell? known) && known.IsPassive == passive && seen.Add(id);

    internal static int PlacesFor(int breed, int level, bool passive) => passive ? PassivePlaces.Count(from => from <= level)
        : breed == Bellaphone ? BellaphonePlaces : ActivePlaces.Count(from => from <= level);
}
