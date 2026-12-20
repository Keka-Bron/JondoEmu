using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

/// <summary>
/// A second party on the map of a fight it cannot join is told why, with the reasons client
/// 3.8.2.5 has a chat text for (jyj, fev.bdkz): a click on its swords or its group used to do
/// nothing at all.
/// </summary>
public sealed partial class MapFightPresenceTests
{
    [Theory]
    [InlineData("started", FighterRefusedReason.TooLate)]
    [InlineData("gone", FighterRefusedReason.TooLate)]
    [InlineData("full", FighterRefusedReason.TeamFull)]
    [InlineData("closed", FighterRefusedReason.ChallengeFull)]
    [InlineData("elsewhere", FighterRefusedReason.WrongMap)]
    [InlineData("monsters", null)]
    [InlineData("free", null)]
    public async Task A_join_that_is_refused_says_why_when_the_client_has_a_text_for_it(string scenario, FighterRefusedReason? told)
    {
        using var fixture = new FightFixture();
        var fight = fixture.Fight;
        fight.BluePlacementCells.AddRange([312, 314]);
        using var leader = new Recipient(Person, Arena, Id);
        leader.Session.State.IsInFight = true;
        using var joiner = new Recipient(Person + 1, scenario == "elsewhere" ? Map + 5 : Map);
        if (scenario == "started") fight.StartFight();
        if (scenario == "full") fight.PeopleCap = 1;
        if (scenario == "closed") fight.SetOption(FightInstance.Azules, FightInstance.OptionClosed, true);
        long named = scenario == "monsters" ? fight.DefenderLeaderId : Person;
        int fightId = scenario == "gone" ? (int)Id + 77 : (int)Id;

        await DispatchPlacement(joiner.Session, new FightJoinRequest(named, fightId));

        var refusals = joiner.Sequence.OfType<FightChallengeJoinRefuseEvent>().ToList();
        if (scenario == "free")
        {
            Assert.True(joiner.Session.State.IsInFight);
            Assert.Empty(refusals);
            return;
        }
        Assert.False(joiner.Session.State.IsInFight);
        Assert.Null(fight.Buscar(joiner.Session.CharacterId));
        if (told is { } reason) Assert.Equal(new FightChallengeJoinRefuseEvent(reason), Assert.Single(joiner.Sequence));
        else Assert.Empty(joiner.Sequence);
    }

    [Fact]
    public void Each_refusal_maps_to_the_text_the_client_shows()
    {
        using var fixture = new FightFixture();
        var fight = fixture.Fight;
        var fighting = new SessionState { CharacterId = Person + 1, MapId = Map, FightId = Id + 5 };
        Assert.Equal("already in a fight", FightHandler.WhyNotJoin(fight, Person, fighting, out _, out var shown));
        Assert.Equal(FighterRefusedReason.ImOccupied, shown);

        Assert.Equal(FighterRefusedReason.TooLate, FightHandler.Shown(FightInstance.JoinRefusal.NotInPlacement));
        Assert.Equal(FighterRefusedReason.TeamFull, FightHandler.Shown(FightInstance.JoinRefusal.TeamFull));
        Assert.Equal(FighterRefusedReason.ChallengeFull, FightHandler.Shown(FightInstance.JoinRefusal.Closed));
        Assert.Null(FightHandler.Shown(FightInstance.JoinRefusal.MonsterTeam));
        Assert.Null(FightHandler.Shown(FightInstance.JoinRefusal.None));
    }

    /// <summary>
    /// Two parties in one dungeon room: the group the first is fighting stays the room's until
    /// the fight ends, and the second who still clicks it is told why he does not fight it.
    /// </summary>
    [Theory]
    [InlineData("placement", null)]
    [InlineData("started", FighterRefusedReason.TooLate)]
    [InlineData("full", FighterRefusedReason.TeamFull)]
    public async Task Attacking_a_group_already_fought_says_why_not(string scenario, FighterRefusedReason? told)
    {
        using var fixture = new FightFixture();
        var fight = fixture.Fight;
        fight.BluePlacementCells.AddRange([312, 314]);
        if (scenario == "started") fight.StartFight();
        if (scenario == "full") fight.PeopleCap = 1;
        var group = new MobSpawnManager.MobGroup { MobId = fight.DefenderLeaderId, CellId = 300 };
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var present = (Dictionary<long, List<MobSpawnManager.MobGroup>>)typeof(MobSpawnManager).GetField("_mapMobs", flags)!.GetValue(null)!;
        object sync = typeof(MobSpawnManager).GetField("_candado", flags)!.GetValue(null)!;
        lock (sync) present[Map] = [group];
        try
        {
            using var second = new Recipient(Person + 1, Map);
            Assert.Equal(GameEntryResult.Handled,
                await DispatchPlacement(second.Session, new AttackMonsterRequest(fight.DefenderLeaderId)));

            Assert.False(second.Session.State.IsInFight);
            Assert.Null(fight.Buscar(second.Session.CharacterId));
            Assert.Same(fight, FightHandler.FightOfGroup(fight.DefenderLeaderId));
            if (told is { } reason) Assert.Equal(new FightChallengeJoinRefuseEvent(reason), Assert.Single(second.Sequence));
            else Assert.Empty(second.Sequence);
        }
        finally
        {
            lock (sync) present.Remove(Map);
        }
    }
}
