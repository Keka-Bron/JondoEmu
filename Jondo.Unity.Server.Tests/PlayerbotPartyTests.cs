using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotPartyPolicyTests
{
    [Theory]
    [InlineData(104, 100, true)]
    [InlineData(105, 100, false)]
    [InlineData(99, 100, true)]
    [InlineData(100, 100, true)]
    [InlineData(5, 1, true)]
    [InlineData(6, 1, false)]
    [InlineData(200, 196, true)]
    [InlineData(200, 195, false)]
    [InlineData(0, 100, false)]
    [InlineData(100, 0, false)]
    public void Invitation_uses_the_inviter_level_and_the_strict_five_level_boundary(
        int bot, int inviter, bool expected)
        => Assert.Equal(expected, PlayerbotPartyRules.CanAcceptInvitation(bot, inviter));

    [Fact]
    public void Every_supported_level_accepts_plus_four_and_refuses_plus_five()
    {
        for (int inviter = 1; inviter <= 200; inviter++)
        {
            Assert.True(PlayerbotPartyRules.CanAcceptInvitation(inviter + 4, inviter));
            Assert.False(PlayerbotPartyRules.CanAcceptInvitation(inviter + 5, inviter));
        }
        Assert.True(PlayerbotPartyRules.CanAcceptInvitation(int.MaxValue, int.MaxValue));
    }

    [Theory]
    [InlineData(104, 100, 80, true)]
    [InlineData(105, 100, 80, false)]
    [InlineData(80, 100, 80, true)]
    [InlineData(79, 100, 50, false)]
    [InlineData(90, 100, 95, false)]
    [InlineData(1, 1, 0, true)]
    public void Dungeon_selection_respects_access_and_a_usable_level_bracket(
        int bot, int human, int minimum, bool expected)
        => Assert.Equal(expected, PlayerbotPartyRules.DungeonLevelFits(bot, human, minimum));

    [Fact]
    public void A_bot_follows_its_leader_only_into_fights_against_monsters()
    {
        Assert.True(PlayerbotPartyRules.CanFollowIntoFight(new FightInstance(1, 2)));
        Assert.True(PlayerbotPartyRules.CanFollowIntoFight(new FightInstance(1, 2) { Reglas = FightRules.EnUnSueno }));
        Assert.False(PlayerbotPartyRules.CanFollowIntoFight(null));
        foreach (var people in new[] { FightRules.Agresion, FightRules.Desafio, FightRules.Koliseo,
                                       FightRules.ContraRecaudador, FightRules.ContraPrisma })
            Assert.False(PlayerbotPartyRules.CanFollowIntoFight(new FightInstance(1, 2) { Reglas = people }));
        Assert.False(PlayerbotPartyRules.CanFollowIntoFight(new FightInstance(1, 2) { TaxCollectorUuid = "t" }));
        Assert.False(PlayerbotPartyRules.CanFollowIntoFight(new FightInstance(1, 2) { DefendingAllianceId = 3 }));
    }

    [Theory]
    [InlineData(700, 20, 140)]
    [InlineData(10_000, 20, 2_000)]
    [InlineData(3, 20, 1)]
    [InlineData(700, 0, 0)]
    [InlineData(0, 20, 0)]
    [InlineData(700, 200, 700)]
    [InlineData(int.MaxValue, 100, int.MaxValue)]
    public void Reserve_stays_inside_the_real_population_without_overflow(int population, int percent, int expected)
        => Assert.Equal(expected, PlayerbotPartyRules.ReserveSize(population, percent));

    [Theory]
    [InlineData(4, 1, 0, 3)]
    [InlineData(4, 3, 0, 1)]
    [InlineData(4, 3, 1, 0)]
    [InlineData(4, 1, 2, 1)]
    [InlineData(4, 4, 0, 0)]
    [InlineData(4, 8, 4, 0)]
    public void A_group_search_only_reserves_its_missing_places(int size, int present, int reserved, int expected)
        => Assert.Equal(expected, PlayerbotPartyRules.MissingPlaces(size, present, reserved));

    [Fact]
    public void Exhausting_warm_standby_does_not_cap_recruitment_from_the_existing_population()
    {
        int population = 700;
        int alreadyCommitted = PlayerbotPartyRules.ReserveSize(population, 20);
        Assert.Equal(140, alreadyCommitted);
        int remaining = population - alreadyCommitted;
        for (int humanSearch = 0; humanSearch < 180; humanSearch++)
        {
            int joined = PlayerbotPartyRules.RecruitCount(4, 1, 0, remaining);
            Assert.Equal(3, joined);
            remaining -= joined;
        }
        Assert.Equal(20, remaining);
        Assert.Equal(2, PlayerbotPartyRules.RecruitCount(4, 1, 0, 2));
        Assert.Equal(0, PlayerbotPartyRules.RecruitCount(4, 1, 0, 0));
    }

    [Fact]
    public void A_hero_without_a_client_cannot_keep_an_orphaned_group_alive_or_become_human_leader()
    {
        var hero = GameSession.SinSocket();
        hero.BindAccount(8_000_000_001, 1);
        hero.State.CharacterId = 8_000_000_002;
        hero.EnterWorld();
        Assert.False(PlayerbotDungeonReserve.IsHuman(hero));

        var human = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        human.BindAccount(8_000_000_001, 1);
        human.State.CharacterId = 8_000_000_003;
        Assert.False(PlayerbotDungeonReserve.IsHuman(human));
        human.EnterWorld();
        Assert.True(PlayerbotDungeonReserve.IsHuman(human));
    }
}

[CollectionDefinition("Playerbot matchmaking", DisableParallelization = true)]
public sealed class PlayerbotMatchmakingCollection { }

[Collection("Playerbot matchmaking")]
public sealed class PlayerbotDungeonQueueTests : IDisposable
{
    public PlayerbotDungeonQueueTests() => Matchmaking.Clear();
    public void Dispose() => Matchmaking.Clear();

    private static SimulatedPlayer ConnectedCharacter(long id, bool managed = true)
    {
        // Login normally fills this private transport identity. These lifecycle tests exercise
        // the same commitment gates without opening a live server or client socket.
        var bot = new SimulatedPlayer(1, 8_100_000_001) { IsPlayerbotManaged = managed };
        typeof(SimulatedPlayer).GetField("_characterId", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(bot, id);
        return bot;
    }

    [Fact]
    public void Pending_invitation_and_membership_prevent_random_session_retirement()
    {
        const long human = 8_100_000_010, character = 8_100_000_020;
        var bot = ConnectedCharacter(character);
        var party = Parties.Create(human);
        try
        {
            Assert.True(Parties.Invite(party, character, human));
            Assert.True(bot.HasPartyCommitment);
            bot.LeaveSoon();
            Assert.False(bot.Leaving);
            Assert.True(Parties.Accept(party, character));
            bot.LeaveSoon();
            Assert.True(bot.HasPartyCommitment);
            Assert.False(bot.Leaving);
        }
        finally { Parties.Dissolve(party); }
        Assert.False(bot.HasPartyCommitment);
        bot.LeaveSoon();
        Assert.True(bot.Leaving);
    }

    [Fact]
    public void Native_search_and_ready_check_keep_a_managed_bot_online()
    {
        const long character = 8_100_000_030;
        var bot = ConnectedCharacter(character);
        Matchmaking.Join(new Matchmaking.Seeker { LeaderId = character, Members = [character], Dungeons = [7] });
        Assert.True(bot.HasPartyCommitment);
        bot.LeaveSoon();
        Assert.False(bot.Leaving);
        Matchmaking.Join(new Matchmaking.Seeker { LeaderId = 10, Members = [10, 11, 12], Dungeons = [7] });
        Assert.NotNull(Matchmaking.TryMatch(4, DateTime.UtcNow));
        Assert.Null(Matchmaking.SeekerOf(character));
        Assert.True(bot.HasPartyCommitment);
        bot.LeaveSoon();
        Assert.False(bot.Leaving);
    }

    [Fact]
    public void A_human_already_offered_a_full_group_does_not_recruit_surplus_reserved_bots()
    {
        const long character = 8_100_000_050;
        var human = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        human.BindAccount(8_100_000_051, 1);
        human.State.CharacterId = character;
        human.EnterWorld();
        Assert.True(SessionRegistry.Register(human));
        try
        {
            Matchmaking.Join(new Matchmaking.Seeker { LeaderId = character, Members = [character], Dungeons = [7] });
            var assignment = new PlayerbotDungeonReserve.Assignment(character, 7, DateTime.UtcNow);
            Assert.True(PlayerbotDungeonReserve.SearchStillNeeds(assignment));
            Matchmaking.Join(new Matchmaking.Seeker { LeaderId = 20, Members = [20, 21, 22], Dungeons = [7] });
            Assert.NotNull(Matchmaking.TryMatch(4, DateTime.UtcNow));
            Assert.NotNull(Matchmaking.MatchOf(character));
            Assert.False(PlayerbotDungeonReserve.SearchStillNeeds(assignment));
        }
        finally { SessionRegistry.Unregister(human); }
    }

    [Fact]
    public void Optional_playerbot_lifecycle_does_not_change_legacy_simulated_players()
    {
        const long character = 8_100_000_040;
        var legacy = ConnectedCharacter(character, managed: false);
        Matchmaking.Join(new Matchmaking.Seeker { LeaderId = character, Members = [character], Dungeons = [7] });
        Assert.False(legacy.HasPartyCommitment);
        legacy.LeaveSoon();
        Assert.True(legacy.Leaving);
    }

    [Fact]
    public void Hero_uses_one_slot_and_accepts_only_with_its_controller()
    {
        Matchmaking.Join(new Matchmaking.Seeker { LeaderId = 10, Members = [10, 11],
            HeroControllers = new() { [11] = 10 }, Dungeons = [7] });
        foreach (long bot in new long[] { 12, 13 })
            Matchmaking.Join(new Matchmaking.Seeker { LeaderId = bot, Members = [bot], Dungeons = [7] });
        var match = Matchmaking.TryMatch(4, DateTime.UtcNow);
        Assert.NotNull(match);
        Assert.False(Matchmaking.Accept(12, match).AllAccepted);
        Assert.DoesNotContain(11L, match.Accepted);
        Assert.False(Matchmaking.Accept(10, match).AllAccepted);
        Assert.Contains(11L, match.Accepted);
        Assert.True(Matchmaking.Accept(13, match).AllAccepted);
    }

    [Fact]
    public void The_reserve_snapshot_cannot_mutate_or_keep_the_live_queue_locked()
    {
        var since = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        Matchmaking.Join(new Matchmaking.Seeker
        {
            LeaderId = 10, Members = [10, 11], Dungeons = [7, 8], Since = since, CompletingParty = 77,
        });
        var snapshot = Matchmaking.WaitingSeekers();
        var copy = Assert.Single(snapshot);
        Assert.Equal(since, copy.Since);
        Assert.Equal(77, copy.CompletingParty);
        copy.Members.Clear();
        copy.Dungeons.Add(999);
        Assert.Equal(new long[] { 10, 11 }, Matchmaking.SeekerOf(10).Members);
        Assert.Equal(new[] { 7, 8 }, Matchmaking.SeekerOf(10).Dungeons);
        Assert.True(Matchmaking.Leave(10));
        Assert.Empty(Matchmaking.WaitingSeekers());
        Assert.Single(snapshot);
    }

    [Fact]
    public void A_native_search_completes_an_existing_group_without_creating_extra_places()
    {
        Matchmaking.Join(new Matchmaking.Seeker
        {
            LeaderId = 10, Members = [10, 11, 12], Dungeons = [7], CompletingParty = 77,
            Since = DateTime.UtcNow.AddMinutes(-1),
        });
        Assert.Equal(1, PlayerbotPartyRules.MissingPlaces(4, Matchmaking.WaitingSeekers()[0].Members.Count, 0));
        Matchmaking.Join(new Matchmaking.Seeker { LeaderId = 20, Members = [20], Dungeons = [7] });
        var match = Matchmaking.TryMatch(4, DateTime.UtcNow);
        Assert.NotNull(match);
        Assert.Equal(77, match.Completing!.CompletingParty);
        Assert.Equal(7, match.DungeonId);
        Assert.Equal(new long[] { 10, 11, 12, 20 }, match.Members);
        Assert.Equal(new long[] { 10, 11, 12 }, match.Accepted.Order());
        Assert.Empty(Matchmaking.WaitingSeekers());
        var accepted = Matchmaking.Accept(20);
        Assert.True(accepted.AllAccepted);
        Assert.Same(match, accepted.Match);
        Assert.Null(Matchmaking.MatchOf(20));
    }
}
