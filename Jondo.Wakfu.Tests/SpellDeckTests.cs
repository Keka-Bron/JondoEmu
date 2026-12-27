using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Tests;

/// <summary>The spells that go with a character.</summary>
public sealed class SpellDeckTests
{
    private const int Iop = 8, Shaker = 4780;

    [Fact]
    public void A_new_character_has_the_first_spells_of_its_breed_at_hand()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        SpellSheet fresh = SpellDeck.Of(book, Iop, 1, [new Build(0, "One")]);
        Assert.Equal((3, 3, 0), (fresh.All.Count, fresh.Decks[0].Active.Count, fresh.Decks[0].Passive.Count));
        Assert.Contains(Shaker, fresh.Decks[0].Active);

        SpellSheet veteran = SpellDeck.Of(book, Iop, 200, [new Build(0, "One")]);
        Assert.Equal((12, 6), (veteran.Decks[0].Active.Count, veteran.Decks[0].Passive.Count));
        Assert.True(veteran.All.Count > 35);
    }

    [Fact]
    public void The_spells_of_all_the_breeds_are_learnt_with_the_level()
    {
        if (MapTests.Client is not { } client)
            return;
        const int evasion = 4957, weapons = 5622, bellaphone = 20;
        var book = new SpellBook(client);
        Assert.DoesNotContain(evasion, SpellDeck.Of(book, Iop, 9, []).All);
        Assert.Superset(new HashSet<int> { evasion, weapons }, SpellDeck.Of(book, Iop, 30, []).All.ToHashSet());
        Assert.True(SpellDeck.Allows(book, Iop, 30, new DeckSheet(0, 30, [weapons], [evasion], 0)));
        IReadOnlyCollection<int> other = [.. SpellDeck.Of(book, bellaphone, 30, []).All];
        Assert.Contains(weapons, other);
        Assert.DoesNotContain(evasion, other);
    }
}
