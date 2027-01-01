using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What stasis makes of the monsters of a dungeon is a state of the client that all of them are in, and not only more health and harder blows.</summary>
public sealed class StasisStateTests
{
    private const int Stabilized = 3434, Tofu = 4, Health = 1_000;

    private static readonly Place Here = new(1, 0, 0, 0);

    private static readonly Lazy<(SpellBook Book, FightSpells Spells, IReadOnlyDictionary<int, Monster> Kinds)?> Client = new(() =>
        MapTests.Client is not { } folder ? null : Monster.All(folder) is var all ? (new SpellBook(folder), new FightSpells(new SpellBook(folder), all), all) : null);

    /// <summary>One of a dungeon as it goes into a fight against a player, in all that it comes with.</summary>
    /// <param name="rooms">How many the dungeon has before its boss: the client has a state for each kind of dungeon.</param>
    private static (Fight Fight, Fighter Monster, Fighter Player) Met(int rooms, int stasis, int extra = 0, int points = 3)
    {
        (SpellBook book, FightSpells spells, IReadOnlyDictionary<int, Monster> kinds) = Client.Value!.Value;
        var factory = new Challengers(book, spells, new Dictionary<int, Breed>(), null!, null!, kinds);
        var group = new MonsterGroup(-2, new MonsterArea(1, 0, 0, 1, 1, [Tofu]), [new WorldMonster(-1, kinds[Tofu], 30, Here)]) { Health = Health };
        Challenger monster = Assert.Single(factory.Of(group, new DungeonRun(new Dungeon(7, 30, 0, 1, rooms, [Tofu]), stasis))) with { ActionPoints = 2 * points, MovementPoints = points, Stat = _ => 0 };
        Challenger Player(int id) => new(id, ActorKind.Player, 8, 30, Here) { Health = 100_000, ActionPoints = 6, MovementPoints = 3 };
        var fight = new Fight(1, new Arena(Here, null), [.. Enumerable.Range(1, 1 + extra).Select(Player)], [monster], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        for (int at = 0; at <= extra; at++)
            fight.Fighters[at].Cell = new Cell(0, at * 2, 0);
        Fighter it = fight.Fighters[^1];
        it.Cell = new Cell(1, 0, 0);
        foreach (FightSpell passive in it.Who.Passives)
            new SpellRun(fight, passive).Stand(it);
        return (fight, it, fight.Fighters[0]);
    }

    public static TheoryData<int, int> All
    {
        get
        {
            var all = new TheoryData<int, int>();
            foreach (int rooms in new[] { 0, 1, 3 })
                for (int level = Stasis.Easy; level <= Stasis.Highest; level++)
                    all.Add(rooms, level);
            return all;
        }
    }

    /// <summary>A player saw a Royal Tofu in stasis 5 with no state at all. The numbers are those of the client, and the health and the blows those of its window for the door.</summary>
    [Theory]
    [MemberData(nameof(All))]
    public void They_are_in_the_state_of_the_client_and_have_all_that_it_gives(int rooms, int stasis)
    {
        if (Client.Value is null)
            return;
        (Fight fight, Fighter monster, Fighter player) = Met(rooms, stasis);
        Lasting state = monster.InState(Stasis.StateOf(rooms))!;
        Assert.Equal((stasis, true), (state.Level, state.Shown));
        int whole = Health * Stasis.Health(rooms, stasis) / 100;
        Assert.Equal((whole, whole), (monster.Health, monster.MostHealth));

        int will = stasis switch { < 3 => 0, < 5 => 10, < 8 => 20, _ => 30 }, points = stasis switch { < 5 => 0, < 9 => 1, 9 => 2, _ => 3 };
        Assert.Equal((will, 6 + points, 3 + points), (monster.Stat(FighterStat.Willpower), monster.MostActionPoints, monster.MostMovementPoints));

        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, Enemy, 1_000) with { ByFacing = false })).Go(monster, player.Cell);
        Assert.Equal(1_000 * Stasis.Damage(rooms, stasis) / 100, player.MostHealth - player.Health);
    }

    /// <summary>From the fifth on whoever is called takes more from them for each one that the other side has called: a tenth, and two from the eighth on.</summary>
    [Theory]
    [InlineData(4, 0)]
    [InlineData(5, 10)]
    [InlineData(8, 20)]
    public void They_hit_harder_those_who_have_been_called(int stasis, int more)
    {
        if (Client.Value is not { } client)
            return;
        int Taken(int called)
        {
            (Fight fight, Fighter monster, Fighter player) = Met(0, stasis);
            Fighter last = player;
            for (int each = 0; each < called; each++)
                last = fight.Summon(player, Does(EffectAction.Summon, EffectTargets.InArea),
                    new Challenger(0, ActorKind.Monster, Tofu, 30, Here) { Health = 100_000, ActionPoints = 6, MovementPoints = 3 }, new Cell(-2 - each, 0, 0), player.Team, null)!;
            new SpellRun(fight, Spell(Does(EffectKind.FireDamage, Enemy, 1_000) with { ByFacing = false })).Go(monster, last.Cell);
            return last.MostHealth - last.Health;
        }

        int plain = Taken(0);
        Assert.Equal((plain * (100 + more) / 100, plain * (100 + 2 * more) / 100), (Taken(1), Taken(2)));
        Assert.NotNull(client.Spells);
    }

    /// <summary>One that has no points of a kind, such as a totem, gets none.</summary>
    [Fact]
    public void Who_has_no_points_gets_none()
    {
        if (Client.Value is null)
            return;
        (_, Fighter monster, _) = Met(1, Stasis.Highest, points: 0);
        Assert.Equal((0, 0), (monster.MostActionPoints, monster.MostMovementPoints));
    }

    /// <summary>From the eighth on one that has been moved stands firm from the end of its turn on.</summary>
    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    public void One_that_has_been_moved_stands_firm(int stasis, bool firm)
    {
        if (Client.Value is null)
            return;
        (Fight fight, Fighter monster, Fighter player) = Met(1, stasis);
        new SpellRun(fight, Spell(Does(EffectAction.Push, Enemy, 2))).Go(player, monster.Cell);
        Assert.Equal(new Cell(3, 0, 0), monster.Cell);
        Assert.Null(monster.InState(Stabilized));
        fight.Raise(FightEvent.TurnEnding, monster);
        Assert.Equal(firm, monster.InState(Stabilized) is not null);
    }

    /// <summary>Whoever a monster of a dungeon calls is as hard as the rest of them.</summary>
    [Fact]
    public void Who_they_call_is_in_it_too()
    {
        if (Client.Value is not { } client)
            return;
        (Fight fight, Fighter monster, _) = Met(0, 6);
        new SpellRun(fight, client.Spells.With(Spell(Does(EffectAction.Summon, EffectTargets.InArea, Tofu, 0, -2, 0)))).Go(monster, new Cell(3, 3, 0));
        Fighter called = Assert.Single(fight.Fighters, each => each.Summoner == monster);
        Assert.Equal(6, called.InState(Stasis.StateOf(0))?.Level);
    }

    /// <summary>Out of a dungeon there is none of it.</summary>
    [Fact]
    public void Those_of_the_fields_are_not_in_it()
    {
        if (Client.Value is not { } client)
            return;
        var factory = new Challengers(client.Book, client.Spells, new Dictionary<int, Breed>(), null!, null!, client.Kinds);
        var group = new MonsterGroup(-2, new MonsterArea(1, 0, 0, 1, 1, [Tofu]), [new WorldMonster(-1, client.Kinds[Tofu], 30, Here)]);
        Assert.Empty(Assert.Single(factory.Of(group)).Passives.Where(each => each.Id is -7260 or -7261 or -7262));
    }
}
