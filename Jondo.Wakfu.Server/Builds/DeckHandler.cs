using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>Changes the spells at hand while everybody takes place in a fight, which is the last moment for it.</summary>
public sealed class DeckHandler(FightHandler fights, BuildHandler owners, Action<string> log)
{
    public SpellBook? Spells { get; set; }

    public void AddTo(Dictionary<string, WakfuHandler> handlers) => handlers["DeckSpellRequest"] = PutAsync;

    private async Task PutAsync(WakfuConnection client, WireReader body)
    {
        (int spell, long who, int index, int place) = (body.Int(), body.Long(), body.Int(), body.Int());
        if (Spells is not { } book || owners.Of(client, who) is not { Character: var character, Builds: var builds } owner)
            return;
        Build build = builds.Current;
        int level = build.LevelAt(Experience.LevelAt(character.Experience));
        bool passive = book.Spell(spell)?.IsPassive == true;
        if (index != build.Index || place < 0 || place >= SpellDeck.PlacesFor(character.Breed, level, passive)
            || fights.Of(client) is not { } fight || !fight.CanPlace(client)
            || owner.IsHero && !fight.Fighters.Any(each => each.Present && each.Who.Client == client && each.Who.Hero?.Id == who)
            || spell != 0 && !book.Of(character.Breed, level, owners.LineagesOf(character)).Any(known => known.Id == spell))
        {
            log($"character {character.Id} cannot put spell {spell} at {place} now");
            await client.SendAsync(new DeckRefused());
            return;
        }

        // Only the edited list becomes explicit. Its hidden slots still belong to the saved build.
        var saved = passive ? build.Passive : build.Active;
        if (saved is null)
        {
            DeckSheet defaults = SpellDeck.Of(book, character.Breed, level, build, owners.LineagesOf(character));
            saved = passive ? defaults.Passive : defaults.Active;
        }
        var changed = With(saved, spell, place);
        Build updated = passive ? build with { Passive = changed } : build with { Active = changed };
        DeckSheet deck = SpellDeck.Of(book, character.Breed, level, updated, owners.LineagesOf(character));
        builds.Save(updated);
        await fights.RearmAsync(client, character.Id);
        await client.SendAsync(new DeckNow(character.Id, deck));
    }

    /// <summary>A deck with a spell in a place; it leaves the one it had, and whatever was there leaves the deck.</summary>
    private static IReadOnlyList<int> With(IReadOnlyList<int> deck, int spell, int place)
    {
        int[] all = new int[Math.Max(deck.Count, place + 1)];
        for (int at = 0; at < deck.Count; at++)
            all[at] = deck[at] == spell ? 0 : deck[at];
        all[place] = spell;
        return all;
    }
}
