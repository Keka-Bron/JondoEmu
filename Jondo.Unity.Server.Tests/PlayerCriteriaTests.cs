using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerCriteriaTests
{
    [Theory]
    [InlineData(true, '=', "1", Answer.True)]
    [InlineData(false, '=', "1", Answer.False)]
    [InlineData(false, '=', "0", Answer.True)]
    [InlineData(true, '!', "1", Answer.False)]
    [InlineData(false, '!', "1", Answer.True)]
    [InlineData(true, '>', "0", Answer.True)]
    [InlineData(false, '>', "0", Answer.False)]
    [InlineData(true, '<', "1", Answer.False)]
    [InlineData(false, '<', "1", Answer.True)]
    public void Ga_compares_the_post_fight_player_outcome(bool alive, char op, string value, Answer expected)
    {
        var facts = Facts(alive);

        Assert.Equal(expected, PlayerCriteria.Resolve(new Condition("Ga", op, [value]), facts));
    }

    [Theory]
    [InlineData('=', "1")]
    [InlineData('!', "1")]
    [InlineData('>', "0")]
    public void Ga_is_unknown_without_a_post_fight_outcome_even_with_session_state(char op, string value)
    {
        // Session state is not a source for the player's post-fight combatant outcome.
        var facts = Facts(null, new SessionState { IsInFight = true });

        Assert.Equal(Answer.Unknown, PlayerCriteria.Resolve(new Condition("Ga", op, [value]), facts));
    }

    [Theory]
    [InlineData(2999, '<', "3000", Answer.True)]
    [InlineData(3000, '<', "3000", Answer.False)]
    [InlineData(3000, '>', "2999", Answer.True)]
    [InlineData(0, '>', "2999", Answer.False)]
    public void PK_compares_the_kamas_the_character_carries(long kamas, char op, string value, Answer expected)
    {
        var facts = Facts(null, new SessionState { Kamas = kamas });

        Assert.Equal(expected, PlayerCriteria.Resolve(new Condition("PK", op, [value]), facts));
    }

    [Theory]
    [InlineData(144, '=', Answer.True)]
    [InlineData(144, '!', Answer.False)]
    [InlineData(90, '=', Answer.False)]
    [InlineData(90, '!', Answer.True)]
    public void PC_is_the_cell_the_player_stands_on(int cell, char op, Answer expected)
    {
        var facts = Facts(null, new SessionState { CellId = cell });

        Assert.Equal(expected, PlayerCriteria.Resolve(new Condition("PC", op, ["144"]), facts));
    }

    [Fact]
    public void GP_counts_the_players_of_the_party_and_one_for_who_goes_alone()
    {
        const long leader = 9_100_000_001, guest = 9_100_000_002;
        var alone = Facts(null, new SessionState { CharacterId = leader });
        Assert.Equal(Answer.True, PlayerCriteria.Resolve(new Condition("GP", '<', ["2"]), alone));

        var party = Parties.Create(leader);
        try
        {
            Parties.Invite(party, guest, leader);
            Assert.Equal(Answer.True, PlayerCriteria.Resolve(new Condition("GP", '<', ["2"]), alone));
            Parties.Accept(party, guest);
            Assert.Equal(Answer.False, PlayerCriteria.Resolve(new Condition("GP", '<', ["2"]), alone));
            Assert.Equal(Answer.True, PlayerCriteria.Resolve(new Condition("GP", '>', ["1"]), alone));
        }
        finally { Parties.Leave(party, guest); Parties.Leave(party, leader); }
    }

    [Theory]
    [InlineData(true, 86340, Answer.False)]
    [InlineData(true, 86460, Answer.True)]
    [InlineData(true, 0, Answer.True)]
    [InlineData(false, 86460, Answer.False)]
    public void Qe_uses_the_completed_quest_timestamp(bool finished, int age, Answer expected)
    {
        var catalogue = new QuestCatalogue();
        var log = new QuestLog(catalogue, () => 200, () => 0);
        var timestamp = age == 0 ? default : QuestLog.Clock().AddSeconds(-age);
        log.Restore(2189, 0, "", finished, timestamp);
        var facts = new PlayerCriteria.Facts(null, log, catalogue, 0, _ => 0);

        Assert.Equal(expected, Criterion.Evaluate("Qe>2189,86399", c => PlayerCriteria.Resolve(c, facts)));
    }

    private static PlayerCriteria.Facts Facts(bool? playerAlive, SessionState? state = null)
        => new(state ?? new SessionState(), null, null, 0, _ => 0, PlayerAlive: playerAlive);
}
