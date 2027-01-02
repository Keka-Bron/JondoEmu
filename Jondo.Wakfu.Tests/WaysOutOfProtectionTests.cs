using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>Bosses that nothing hurts until something is done, each with the client's own rules and the one thing that it says the players have to do.</summary>
public sealed class WaysOutOfProtectionTests
{
    private static readonly FightSpell Blow = Spell(Does(EffectKind.FireDamage, Enemy, 300));

    /// <summary>A fight against those monsters of the client, with all that they have on them, as at the beginning of it.</summary>
    private static (Fight Fight, Fighter[] Players, Fighter Boss)? Meet(int boss, int players, params int[] others)
    {
        if (MapTests.Client is not { } folder)
            return null;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var origin = new Place(1, 0, 0, 0);
        var group = new MonsterGroup(-1, new MonsterArea(1, 0, 0, 5, 1, [boss]), [.. new[] { boss }.Concat(others).Select((kind, at) => new WorldMonster(-2 - at, kinds[kind], kinds[kind].MaxLevel, origin))]);
        var challengers = Challengers.From(folder);
        var fight = new Fight(1, new Arena(origin, null), [.. Enumerable.Range(1, players).Select(id => new Challenger(id, ActorKind.Player, 8, 200, origin) { Health = 50_000, ActionPoints = 12, MovementPoints = 6 })],
            challengers.Of(group, null), new HandClock(), _ => Task.CompletedTask) { Against = group, Being = challengers.BeingIn, Lots = new Random(1) };
        for (int at = 0; at < players; at++)
            fight.Fighters[at].Cell = new Cell(-6, 3 * at, 0);
        Fighter[] foes = [.. fight.Fighters.Skip(players)];
        for (int at = 0; at < foes.Length; at++)
            foes[at].Cell = new Cell(at == 0 ? 0 : 6, 3 * at, 0);
        foreach (Fighter member in fight.Fighters.ToArray())
            foreach (FightSpell passive in member.Who.Passives)
                new SpellRun(fight, passive).Stand(member);
        fight.Broadcast(FightEvent.FightStart);
        fight.NewRound();
        return (fight, [.. fight.Fighters.Take(players)], foes[0]);
    }

    private static int Hit(Fight fight, Fighter who, Fighter foe)
    {
        int before = foe.Health;
        who.Rest();
        who.StartTurn();
        Assert.True(fight.Cast(who, Blow, foe.Cell));
        return before - foe.Health;
    }

    private static void Turn(Fight fight, Fighter who, Action? does = null)
    {
        who.Rest();
        who.StartTurn();
        fight.Raise(FightEvent.TurnStart, who);
        fight.Raise(FightEvent.AnyTurnStart, who);
        does?.Invoke();
        fight.Raise(FightEvent.TurnEnding, who);
        fight.Raise(FightEvent.TurnEnd, who);
    }

    /// <summary>Icy Armor: nothing of what comes from the front, and all of what comes from behind.</summary>
    [Fact]
    public void The_Steely_Brrrbli_is_hurt_from_behind()
    {
        const int steely = 2361;
        if (Meet(steely, 1) is not var (fight, players, boss))
            return;
        (players[0].Cell, boss.Cell) = (new Cell(-1, 0, 0), new Cell(0, 0, 0));
        boss.Direction = Fight.Towards(boss.Cell, players[0].Cell);
        Assert.Equal(0, Hit(fight, players[0], boss));
        boss.Direction = (boss.Direction + 2) % 8;
        int side = Hit(fight, players[0], boss);
        boss.Direction = (Fight.Towards(boss.Cell, players[0].Cell) + 4) % 8;
        int behind = Hit(fight, players[0], boss);
        Assert.True(side > 0 && behind > side, $"side {side}, behind {behind}");
    }

    /// <summary>
    /// Two with a bomb on them, one of whom ends its turn in line with the other, raise a wall of powder; Remington is hurt once it has touched him. Whoever plays alone
    /// has enough with a hero or a companion: the bomb goes to an ally with a blow from within three cells.
    /// </summary>
    [Theory]
    [InlineData(ActorKind.Player)]
    [InlineData(ActorKind.Companion)]
    public void Remington_loses_his_invulnerability_on_the_powder_wall_of_two_of_a_team(byte second)
    {
        const int remington = 2018, bombified = 7409, invulnerable = 7426, wall = 1734;
        if (Meet(remington, 2) is not var (fight, players, boss))
            return;
        var (me, other) = (players[0], players[1]);
        other.Who = other.Who with { Kind = second };
        Assert.NotNull(boss.InState(invulnerable));
        Assert.Equal(0, Hit(fight, me, boss));
        var spells = new FightSpells(new SpellBook(MapTests.Client!), Monster.All(MapTests.Client!));
        new SpellRun(fight, spells.With(Spell(Does(EffectAction.PutState, EffectTargets.InArea, bombified, 1, -1)))).Go(me, me.Cell);
        (me.Cell, other.Cell, boss.Cell) = (new Cell(-3, 0, 0), new Cell(-3, 2, 0), new Cell(0, 0, 0));
        Assert.Null(other.InState(bombified));
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, EffectTargets.InArea, 10))).Go(me, other.Cell);
        Assert.NotNull(other.InState(bombified));

        other.Cell = new Cell(3, 1, 0);                  // not in line
        Turn(fight, me);
        Assert.NotNull(boss.InState(invulnerable));
        other.Cell = new Cell(3, 0, 0);
        Turn(fight, me);
        Assert.Contains(fight.Zones, zone => zone.Row.Id == wall);
        Assert.Null(boss.InState(invulnerable));
        Assert.True(Hit(fight, me, boss) > 0);
    }

    /// <summary>
    /// "Vulnerable only to damage increased by a corruption": whoever knocks out one of the three of Vaal'Enthia gets its Corruption, and hurts her with it as it says,
    /// close to her, from afar or from behind.
    /// </summary>
    [Theory]
    [InlineData(5274, 6949, 1, false)]
    [InlineData(5275, 6950, 6, false)]
    [InlineData(5276, 6951, 1, true)]
    public void Vaal_Enthia_is_hurt_with_the_corruption_of_one_of_her_three(int bearer, int corruption, int from, bool behind)
    {
        const int queen = 5277;
        if (Meet(queen, 1, 5274, 5275, 5276) is not var (fight, players, boss))
            return;
        Fighter me = players[0], other = fight.Fighters.Single(each => each.Who.Breed == bearer);
        boss.Cell = new Cell(0, 0, 0);
        void Stand(int away, bool back)
        {
            me.Cell = new Cell(-away, 0, 0);
            boss.Direction = (Fight.Towards(boss.Cell, me.Cell) + (back ? 4 : 0)) % 8;
        }

        Stand(from, behind);
        Assert.Equal(0, Hit(fight, me, boss));
        Assert.NotNull(other.InState(corruption));
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, Enemy, 500_000))).Go(me, other.Cell);
        Assert.False(other.Alive);
        Assert.NotNull(me.InState(corruption));
        Assert.True(Hit(fight, me, boss) > 0);
        Stand(behind ? 1 : 7 - from, false);             // and not in another way
        Assert.Equal(0, Hit(fight, me, boss));
    }

    /// <summary>The Viziew's trapped carrots blow up in the fourth of his turns, three cells around; he can be hurt for a turn if that catches him, and not otherwise.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(5, false)]
    public void The_Gwand_Viziew_is_hurt_when_a_carrot_blows_up_beside_him(int away, bool hurt)
    {
        const int viziew = 2570, protects = 8154, ripens = 8156, ripe = 4;
        if (Meet(viziew, 1) is not var (fight, players, boss))
            return;
        players[0].Cell = new Cell(-20, -20, 0);         // away from what he does to those with no carrot near
        for (int round = 1; round <= 8; round++)
        {
            if (fight.Fighters.FirstOrDefault(each => each.Present && each.InState(ripens)?.Level == ripe) is { } carrot)
            {
                Cell[] near = [.. fight.Arena.All.Where(cell => fight.IsFree(cell) && fight.Fighters.Where(each => each.Present && each.InState(ripens)?.Level == ripe).Min(each => Arena.Distance(each.Cell, cell)) == away)];
                boss.Cell = near.MinBy(cell => Arena.Distance(cell, carrot.Cell));
                Turn(fight, boss, () => Assert.Equal(hurt, boss.InState(protects) is null));
                players[0].Cell = fight.Arena.All.First(cell => fight.IsFree(cell) && Arena.Distance(cell, boss.Cell) == 1);
                Assert.Equal(hurt, Hit(fight, players[0], boss) > 0);
                return;
            }
            Assert.NotNull(boss.InState(protects) ?? (round == 1 ? new object() : null));
            Turn(fight, boss);
            fight.NewRound();
        }
        Assert.Fail("no carrot has ripened");
    }
}
