using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Spells that players have told of, out of the client's own tables.</summary>
public sealed class SpellsOfPlayersTests
{
    private static (Fight Fight, Fighter Me, Fighter Foe) Met(string folder, int breed, int spell)
    {
        var book = new SpellBook(folder);
        FightSpell cast = new FightSpells(book, Monster.All(folder)).Of(book.Spell(spell)!, 200);
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null),
            [new Challenger(1, ActorKind.Player, breed, 200, new Place(1, 0, 0, 0)) { Health = 5000, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 6, Spells = [cast] }],
            [new Challenger(-2, ActorKind.Monster, 1, 200, new Place(1, 3, 0, 0)) { Health = 90_000, ActionPoints = 12 }],
            new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        (fight.Fighters[0].Cell, fight.Fighters[1].Cell) = (new Cell(0, 0, 0), new Cell(3, 0, 0));
        return (fight, fight.Fighters[0], fight.Fighters[1]);
    }

    /// <summary>Hand "consumes up to 4 AP": its cost goes by the points of who casts it, whatever its target has.</summary>
    [Theory]
    [InlineData(12, 4)]
    [InlineData(4, 4)]
    [InlineData(3, 3)]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    public void The_Hand_of_a_Xelor_is_cast_with_the_points_there_are(int points, int cost)
    {
        if (MapTests.Client is not { } folder)
            return;
        (Fight fight, Fighter me, Fighter foe) = Met(folder, 5, 754);
        me.ActionPoints = points;
        Assert.True(fight.Cast(me, me.Who.Spells[0], foe.Cell));
        Assert.Equal(points - cost, me.ActionPoints);
        Assert.True(foe.Health < 90_000);
    }

    /// <summary>The claw goes from the cat to its Ecaflip and from there to the target, also when the Ecaflip is up on something.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Black_Bow_Meow_lowers_resistance_wherever_its_Ecaflip_is(bool perched)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int blackBowMeow = 7944, claw = 5231, lowered = 120;
        (Fight fight, Fighter me, Fighter foe) = Met(folder, 6, blackBowMeow);
        Assert.True(fight.Cast(me, me.Who.Spells[0], new Cell(2, 0, 0)));
        Fighter cat = fight.Fighters[2];
        if (perched)
        {
            var tree = new Fighter(new Challenger(-9, ActorKind.Monster, 1, 1, default) { Health = 1 }, 0, me.Cell);
            (tree.Carries, me.CarriedBy) = (me, tree);
        }

        Assert.True(fight.Cast(cat, cat.Castable.First(each => each.Id == claw), foe.Cell));
        Assert.Equal(-lowered, foe.Stat(FighterStat.ElementalResistance));
    }
}
