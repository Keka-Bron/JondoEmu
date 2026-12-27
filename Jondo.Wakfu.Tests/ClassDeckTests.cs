using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Tests;

public sealed class ClassDeckTests
{
    [Fact]
    public void A_lower_build_filters_only_its_own_slots_for_every_breed()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        foreach (int breed in Breed.All(client).Keys)
        {
            var original = new Build(0, "Default");
            var high = SpellDeck.Of(book, breed, 60, original);
            var scaled = new Build(1, "Lower") { Level = 20, Active = high.Active, Passive = high.Passive };
            var sheet = SpellDeck.Of(book, breed, 60, [original, scaled]);
            Assert.Equal(BuildSheet.OwnLevel, sheet.Decks[0].Level);
            Assert.Equal(20, sheet.Decks[1].Level);
            Assert.True(SpellDeck.Allows(book, breed, 20, sheet.Decks[1]));
            Assert.Equal(high.Active, scaled.Active);
            Assert.Equal(high.Passive, scaled.Passive);
            Assert.Equal(10, SpellDeck.Of(book, breed, 10, scaled).Level);
        }
    }

    [Fact]
    public void Lower_levels_hide_locked_slots_without_losing_the_saved_deck()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        foreach (int breed in Breed.All(client).Keys)
        {
            var empty = new Build(1, "Saved");
            var high = SpellDeck.Of(book, breed, 200, empty);
            var build = empty with { Active = high.Active, Passive = high.Passive };
            foreach (int level in new[] { 1, 9, 10, 20, 29, 30, 40, 50, 60, 80, 99, 100, 150, 199 })
            {
                var low = SpellDeck.Of(book, breed, level, build);
                Assert.True(SpellDeck.Allows(book, breed, level, low));
                Assert.Equal(high.Active.Count, low.Active.Count);
                Assert.Equal(high.Passive.Count, low.Passive.Count);
                if (level < 10)
                    Assert.All(low.Passive, id => Assert.Equal(0, id));
            }
            var back = SpellDeck.Of(book, breed, 200, build);
            Assert.Equal(high.Active, back.Active);
            Assert.Equal(high.Passive, back.Passive);
        }
    }

    [Fact]
    public void Duplicates_unknown_and_misplaced_spells_leave_holes_and_cannot_be_saved()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        var original = SpellDeck.Of(book, 8, 200, new Build(1, "A"));
        int a = original.Active[0], b = original.Active[1], p = original.Passive[0];
        int[] active = [a, a, p, 0, b, int.MaxValue], passive = [p, a, p];
        Assert.False(SpellDeck.Allows(book, 8, 200, original with { Active = active, Passive = passive }));
        var found = SpellDeck.Of(book, 8, 200, new Build(1, "A") { Active = active, Passive = passive });
        Assert.Equal([a, 0, 0, 0, b, 0], found.Active);
        Assert.Equal([p, 0, 0], found.Passive);
        Assert.Equal(a, active[1]);
        Assert.Equal(p, passive[2]);
    }

    [Fact]
    public void A_different_breed_cannot_keep_a_foreign_spell_or_fill_an_explicitly_empty_deck()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        var own = book.Of(8, 200).Select(s => s.Id).ToHashSet();
        int other = book.Of(1, 200).First(s => !s.IsPassive && !own.Contains(s.Id)).Id;
        var build = new Build(1, "A") { Active = [other], Passive = [] };
        var deck = SpellDeck.Of(book, 8, 200, build);
        Assert.Equal([0], deck.Active);
        Assert.Empty(deck.Passive);
    }
}
