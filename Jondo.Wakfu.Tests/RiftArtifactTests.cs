using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class RiftArtifactTests
{
    private static Fight Encounter(string folder, bool ultimate, Func<RiftArtifact, bool> include)
    {
        var place = new Place(1, 0, 0, 0);
        var book = new SpellBook(folder);
        var artifacts = RiftArtifact.Read(book, new FightSpells(book));
        Assert.Equal(33, artifacts.Count(a => !a.Legendary));
        Assert.Equal(25, artifacts.Count(a => a.Legendary));
        Challenger Who(int id) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, 1, 50, place)
            { Health = 1000, ActionPoints = 6, MovementPoints = 4 };
        return new Fight(7, new Arena(place, null), [Who(1), Who(2)], [Who(-1)], new HandClock(), _ => Task.CompletedTask)
        {
            Lots = new Random(7),
            RiftBattle = new Rift(1, 1, 21, 0, [1]) { Ultimate = ultimate },
            Artifacts = [.. artifacts.Where(include)]
        };
    }

    private static void WalkOn(Fight fight, Fighter who, Zone target)
    {
        who.Cell = fight.Arena.Around(target.Cell).First(cell => fight.IsFree(cell) && !fight.Zones.Any(z => z.Covers(cell)));
        Assert.True(fight.Walk(who, [who.Cell, target.Cell]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pickups_are_paired_and_unclaimed_choices_are_split_between_teams(bool ultimate)
    {
        if (MapTests.Client is not { } folder)
            return;
        var fight = Encounter(folder, ultimate, a => a.Area.Id is >= 1561 and <= 1571);
        fight.OfferArtifacts(0);
        Assert.Empty(fight.Zones);
        fight.OfferArtifacts(1);
        int count = ultimate ? 4 : 2;
        Assert.Equal(count, fight.Zones.Count);
        var pickup = fight.Zones[0];
        var ours = fight.Artifacts.Single(a => a.Area.Id == pickup.Row.Id);
        Fighter hero = fight.Fighters.First(f => f.Team == 0);
        Fighter monster = fight.Fighters.Single(f => f.Team == 1);
        WalkOn(fight, monster, pickup);
        Assert.Equal(count, fight.Zones.Count);
        monster.Cell = fight.Arena.All.First(c => fight.IsFree(c) && !fight.Zones.Any(z => z.Covers(c)) && Arena.Distance(c, pickup.Cell) > 3);
        WalkOn(fight, hero, pickup);
        Assert.Equal(count - 2, fight.Zones.Count);
        Assert.All(fight.Fighters.Where(f => f.Team == 0), player => Assert.NotNull(player.InState(ours.State)));
        Assert.Null(monster.InState(ours.State));
        fight.FinishArtifacts();
        Assert.Empty(fight.Zones);
        Assert.Equal(count / 2, fight.Artifacts.Count(a => monster.InState(a.State) != null));
        Assert.Null(monster.InState(ours.State));
    }

    [Theory]
    [InlineData(1568, 6)]
    [InlineData(1588, 12)]
    [InlineData(1599, 18)]
    public void An_amulet_applies_to_the_party_and_its_cost_is_paid_once(int area, int willpower)
    {
        if (MapTests.Client is not { } folder)
            return;
        var fight = Encounter(folder, false, a => a.Area.Id == area || a.Area.Id == 1561);
        fight.OfferArtifacts(1);
        var pickup = fight.Zones.Single(z => z.Row.Id == area);
        WalkOn(fight, fight.Fighters.First(f => f.Team == 0), pickup);
        Assert.All(fight.Fighters.Where(f => f.Team == 0), member =>
        {
            Assert.Equal(willpower, member.Stat(FighterStat.Willpower));
            Assert.Equal(area == 1588 ? 900 : 1000, member.Health);
            if (area == 1599)
                Assert.Equal(0, member.MovementPoints);
        });
    }

    [Fact]
    public void An_autonomous_party_can_seek_a_free_pickup_without_spending_an_action_point()
    {
        if (MapTests.Client is not { } folder)
            return;
        var fight = Encounter(folder, false, a => a.Area.Id is 1568 or 1581);
        fight.OfferArtifacts(1);
        var pickup = fight.Zones.Single(z => z.Row.Id == 1568);
        var hero = fight.Fighters.First(f => f.Team == 0);
        hero.Cell = fight.Arena.Around(pickup.Cell).First(cell => fight.IsFree(cell) && !fight.Zones.Any(z => z.Covers(cell)));
        int ap = hero.ActionPoints;
        MonsterMind.Play(fight, hero);
        Assert.Equal(ap, hero.ActionPoints);
        Assert.Equal(6, hero.Stat(FighterStat.Willpower));
        Assert.Equal(1000, hero.Health);
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void Every_offered_area_can_grant_its_state_without_reusing_the_same_choice()
    {
        if (MapTests.Client is not { } folder)
            return;
        var catalog = Encounter(folder, false, _ => true).Artifacts;
        foreach (var choice in catalog)
        {
            int alternative = catalog.First(a => a.Legendary == choice.Legendary && a.State != choice.State).Area.Id;
            var fight = Encounter(folder, false, a => a.Area.Id == choice.Area.Id || a.Area.Id == alternative);
            fight.OfferArtifacts(choice.Legendary ? 5 : 1);
            var zone = fight.Zones.Single(z => z.Row.Id == choice.Area.Id);
            var hero = fight.Fighters.First(f => f.Team == 0);
            WalkOn(fight, hero, zone);
            Assert.True(hero.InState(choice.State) != null, $"Missing state {choice.State} from area {choice.Area.Id}");
            Assert.Empty(fight.Zones);
        }
    }

    [Fact]
    public void The_fifth_clear_offers_legendaries_and_the_next_clear_replaces_them()
    {
        if (MapTests.Client is not { } folder)
            return;
        var fight = Encounter(folder, true, a => true);
        fight.OfferArtifacts(5);
        Assert.Equal(4, fight.Zones.Count);
        Assert.All(fight.Zones, z => Assert.InRange(z.Row.Id, 1613, 1637));
        fight.FinishArtifacts();
        fight.OfferArtifacts(6);
        Assert.Equal(4, fight.Zones.Count);
        Assert.All(fight.Zones, z => Assert.InRange(z.Row.Id, 1561, 1602));
    }
}
