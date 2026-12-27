using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The traps of the Sram, as the client has them.</summary>
public sealed class TrapTests
{
    private const int Sram = 4, Repulsion = 5182, Middle = 3;

    /// <summary>A Sram far from its trap, and somebody who comes to a cell of it.</summary>
    private static (Fight Fight, Fighter Sram, Fighter Foe)? Stepped(string client, int trap, Cell at, int spent = 0)
    {
        var book = new SpellBook(client);
        var spells = new FightSpells(book, Monster.All(client));
        var place = new Place(1, 0, 0, 0);
        Breed breed = Breed.All(client)[Sram];
        Challenger Who(long id, int x, bool player) => new(id, player ? ActorKind.Player : ActorKind.Monster, Sram, 200, place with { X = x })
        {
            Health = 5000, ActionPoints = 6, MovementPoints = 6, WakfuPoints = 6,
            Passives = player ? [.. breed.States.Select(each => spells.Being(each.State, each.Level))] : [],
        };
        var fight = new Fight(1, new Arena(place, null), [Who(1, 0, true)], [Who(-2, 7, false)], new HandClock(), _ => Task.CompletedTask);
        (Fighter me, Fighter foe) = (fight.Fighters[0], fight.Fighters[1]);
        foreach (FightSpell passive in me.Who.Passives)
            new SpellRun(fight, passive).Stand(me);
        me.Cell = new Cell(0, 6, 0);
        me.Give(FighterStat.ActionPoints, -spent);
        new SpellRun(fight, spells.Of([trap], 200)[0]).Go(me, new Cell(Middle, 0, 0));
        Assert.Single(fight.Zones);
        fight.Teleport(foe, foe, at, SpellRunTests.Does(EffectAction.TeleportTarget, EffectTargets.InArea, 1));
        return (fight, me, foe);
    }

    [Theory]
    [InlineData(4, 0, 6, 0)]
    [InlineData(2, 0, 0, 0)]
    [InlineData(3, 1, 3, 3)]
    [InlineData(3, -1, 3, -3)]
    public void The_trap_of_repulsion_pushes_away_from_itself(int x, int y, int toX, int toY)
    {
        if (MapTests.Client is not { } client || Stepped(client, Repulsion, new Cell(x, y, 0)) is not var (fight, _, foe))
            return;
        Assert.Equal(new Cell(toX, toY, 0), foe.Cell);
        Assert.Empty(fight.Zones);
    }

    [Theory]
    [InlineData(5182)]
    [InlineData(5183)]
    [InlineData(8505)]
    [InlineData(8506)]
    public void A_trap_that_goes_off_leaves_the_ground_and_gives_back_its_cost(int trap)
    {
        if (MapTests.Client is not { } client || Stepped(client, trap, new Cell(Middle, 0, 0), spent: 4) is not var (fight, me, _))
            return;
        Assert.Empty(fight.Zones);
        Assert.Equal(4, me.ActionPoints);
    }

    [Fact]
    public void The_client_is_told_that_what_goes_was_there_to_stay()
    {
        // Without that mark it keeps drawn whatever has no turns, such as a trap that has gone off.
        var effect = new EffectExecution(1, 2, EffectAction.State, 3, 4, 5, 6);
        byte[] gone = Written(new EffectRemoval(effect)), stays = Written(new EffectRemoval(effect with { Stays = true }));
        Assert.Equal(stays, gone);
    }

    private static byte[] Written(FightAction action)
    {
        WireWriter writer = new();
        action.Write(writer);
        return writer.ToArray();
    }
}
