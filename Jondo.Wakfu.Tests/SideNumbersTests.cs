using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// The number of a side is all the client goes by to colour it: orange cells and rings for 0, blue ones for 1. Against
/// monsters these are 0 and the players 1; between players whoever attacks is 0.
/// </summary>
public sealed class SideNumbersTests
{
    private static Challenger Who(long id) =>
        new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, 1, 1, new Place(1, 0, id > 0 ? 0 : 5, 0)) { Health = 10 };

    private static Fight Met(FightKind kind) =>
        new(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1)], [Who(-2)], new HandClock(), _ => Task.CompletedTask) { Kind = kind };

    [Theory]
    [InlineData(FightKind.Monsters, 1, 0)]
    [InlineData(FightKind.Duel, 0, 1)]
    [InlineData(FightKind.Players, 0, 1)]
    public void The_client_is_told_each_side_by_its_own_number(FightKind kind, int ours, int theirs)
    {
        Fight fight = Met(kind);
        Fighter me = fight.Fighters[0], enemy = fight.Fighters[1];
        FightCreation told = fight.Creation();
        Assert.Equal([(me.Id, ours), (enemy.Id, theirs)], told.Members.Select(each => (each.Id, each.Team)));
        Assert.Equal((me.Id, enemy.Id), (told.AttackerId, told.AttackedId));
        OutsideFight outside = fight.Outside();
        Assert.Equal([(me.Id, ours), (enemy.Id, theirs)], outside.Members);
        foreach (FightGround ground in new[] { told.Ground, outside.Ground })
        {
            Assert.Equal((ours, theirs), (ground.Sides[fight.Arena.IndexOf(me.Cell)], ground.Sides[fight.Arena.IndexOf(enemy.Cell)]));
            Assert.All(fight.Arena.All, cell => Assert.Equal(
                fight.Arena.SideOf(cell) switch { 0 => ours, 1 => theirs, _ => FightGround.NoSide }, ground.Sides[fight.Arena.IndexOf(cell)]));
        }
    }

    [Theory]
    [InlineData(FightKind.Monsters, 1, 0)]
    [InlineData(FightKind.Duel, 0, 1)]
    public void The_report_names_the_winners_as_the_fight_did(FightKind kind, int ours, int theirs)
    {
        Fight fight = Met(kind);
        FightReport report = FightHandler.ReportOf(fight, 0, [.. fight.Fighters.Select(each => new FightShare(each.Id, each.Team, 1) { IsPlayer = each.Id > 0 })]);
        Assert.Equal((ours, ours), (report.WinnerTeam, report.FirstTeam));
        Assert.Equal([ours, theirs], report.Shares.Select(each => each.Team));
    }

    /// <summary>As the data write it: whoever GetTeamId says is of 1 goes over to 0, and the other way about.</summary>
    [Theory]
    [InlineData(FightKind.Monsters)]
    [InlineData(FightKind.Duel)]
    public void A_side_in_the_values_of_an_effect_is_the_one_of_its_condition(FightKind kind)
    {
        Fight fight = Met(kind);
        Fighter me = fight.Fighters[0], enemy = fight.Fighters[1];
        int its = fight.NumberOf(enemy.Team);
        FightSpell charm = Spell(Does(EffectAction.ChangeSide, Enemy, 1 - its) with { Criterion = $"GetTeamId(\"target\") == {its}" });
        new SpellRun(fight, charm).Go(me, enemy.Cell);
        Assert.Equal(me.Team, enemy.Team);
    }
}
