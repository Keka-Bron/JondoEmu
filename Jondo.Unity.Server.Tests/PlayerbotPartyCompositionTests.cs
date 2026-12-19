using System.Linq;
using Jondo.Unity.Server.Bots;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotPartyCompositionTests
{
    private sealed record Candidate(int Id, int Breed);

    [Fact]
    public void Damage_dealer_human_gets_specialist_healer_tank_and_different_damage_class()
    {
        var pool = new[] {
            new Candidate(1, 8), new Candidate(2, 8), new Candidate(3, 11),
            new Candidate(4, 15), new Candidate(5, 7), new Candidate(6, 9)
        };
        var chosen = PlayerbotPartyComposition.Select(pool, new[] { 8 }, 3, x => x.Breed);
        Assert.Equal(new[] { 7, 11, 9 }, chosen.Select(x => x.Breed));
    }

    [Fact]
    public void A_human_healer_does_not_consume_a_second_healing_slot()
    {
        var pool = new[] { new Candidate(1, 8), new Candidate(2, 11),
            new Candidate(3, 9), new Candidate(4, 7) };
        var chosen = PlayerbotPartyComposition.Select(pool, new[] { 7 }, 3, x => x.Breed);
        Assert.Equal(new[] { 11, 8, 9 }, chosen.Select(x => x.Breed));
    }

    [Fact]
    public void With_no_healer_to_be_had_the_group_still_forms_tank_first()
    {
        // A healer is a preference: without one in the bracket the player's search must not wait for ever.
        var pool = new[] { new Candidate(1, 8), new Candidate(2, 9),
            new Candidate(3, 11), new Candidate(4, 1) };
        var chosen = PlayerbotPartyComposition.Select(pool, new[] { 8 }, 3, x => x.Breed);
        Assert.Equal(new[] { 11, 9, 1 }, chosen.Select(x => x.Breed));
    }

    [Fact]
    public void Existing_committed_healer_is_respected_when_search_still_needs_one_member()
    {
        var pool = new[] { new Candidate(1, 8), new Candidate(2, 9) };
        var chosen = PlayerbotPartyComposition.Select(pool, new[] { 8, 7, 11 }, 1, x => x.Breed);
        Assert.Equal(9, Assert.Single(chosen).Breed);
    }

    [Fact]
    public void Secondary_healing_class_fills_the_last_slot_if_no_eniripsa_is_available()
    {
        var pool = new[] { new Candidate(1, 8), new Candidate(2, 10),
            new Candidate(3, 15) };
        Assert.Equal(15, Assert.Single(
            PlayerbotPartyComposition.Select(pool, new[] { 8, 11, 9 }, 1, x => x.Breed)).Breed);
        Assert.True(PlayerbotPartyComposition.IsHealer(7));
        Assert.False(PlayerbotPartyComposition.IsHealer(8));
    }
}
