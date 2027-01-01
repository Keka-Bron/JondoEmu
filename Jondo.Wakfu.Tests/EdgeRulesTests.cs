using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>The edges of the monsters of Astrub, as players of the game tell of them and by what the client's rows say.</summary>
public sealed class EdgeRulesTests
{
    private const int Mud = 46, Quicksand = 194, Mucus = 1117, Rest = 1122;
    private const int Poisoning = 283, Putrefaction = 3101, LivingDead = 61;

    /// <summary>One against a monster in the open, with the first one beside the edge.</summary>
    private static (Fight Fight, Fighter Me, Fighter Monster, Cell Edge, Cell Inside) Enter(string folder, int area, int will = -100)
    {
        Place here = new(1, 0, 0, 0), there = new(1, 3, 0, 0);
        Arena arena = Arena.InTheOpen(here, there, 1, null)!;
        var player = new Challenger(1, ActorKind.Player, 8, 50, here) { Health = 1000, ActionPoints = 6, MovementPoints = 6, WakfuPoints = 6, Name = "Belnador" };
        var fight = new Fight(1, arena, [player], [new Challenger(-1, ActorKind.Monster, 0, 1, there) { Health = 1000, MovementPoints = 6 }], TimeProvider.System,
            _ => Task.CompletedTask, startsInPlace: true)
            { Border = Challengers.From(folder).BorderOf(new MonsterGroup(5, new MonsterArea(1, 0, 0, 1, 1, [1]), []), area), Lots = new Random(1) };
        fight.DrawEdge();
        Cell edge = arena.All.First(arena.IsEdge), inside = arena.Around(edge).First(cell => !arena.IsEdge(cell));
        var (me, monster) = (fight.Fighters.Single(each => each.Id == 1), fight.Fighters.Single(each => each.Id == -1));
        me.Cell = inside;
        foreach (Fighter each in new[] { me, monster })
            each.SetStat(FighterStat.Willpower, will);
        return (fight, me, monster, edge, inside);
    }

    [Fact]
    public void Grandmeows_three_rooms_use_the_flea_border()
    {
        if (MapTests.Client is not { } folder) return;
        var rooms = MonsterArea.Load(new WakfuSettings().ContentFolder).Where(a => a.World == 312 && a.Ally == 4691).ToArray();
        Assert.Equal(3, rooms.Length);
        var challengers = Challengers.From(folder);
        var maps = new WorldMaps(folder);
        var dungeons = new Dungeons(folder, maps, Monster.All(folder), new WakfuSettings().ContentFolder);
        foreach (var room in rooms)
        {
            var border = challengers.BorderOf(new MonsterGroup(5, room, []));
            Assert.Equal(561, border?.Id);
            var arena = Assert.IsType<Arena>(dungeons.FieldOf(room));
            Assert.True(arena.Count >= Arena.Least + 3);
            Assert.All(arena.All, c => Assert.True(room.Monsters.Contains(1816)
                ? c.Altitude == -11 : c.Altitude == 0 && (c.Y < -2) == (room.Y < -2)));
            for (int seed = 0; seed < 100; seed++)
            {
                Assert.True(arena.Share(arena.Start, arena.Start, 12, 4, new Random(seed)));
                var starts = arena.All.Where(c => arena.SideOf(c) is not null).ToArray();
                Assert.True(starts.Length >= 8 && !starts.Any(arena.IsEdge),
                    $"Room {room.X}: {arena.Count} ground, {arena.All.Count(c => !arena.IsEdge(c))} inside, {starts.Length} starts");
            }
            var (edge, inside) = arena.EdgeCells.SelectMany(e => arena.Around(e)
                .Where(c => !arena.IsEdge(c)).Select(c => (e, c))).First();
            var far = arena.All.MaxBy(c => Arena.Distance(c, edge));
            var player = new Challenger(1, ActorKind.Player, 8, 10, new Place(312, inside.X, inside.Y, inside.Altitude))
                { Health = 1000, MovementPoints = 6 };
            var cat = new Challenger(-1, ActorKind.Monster, room.Monsters[0], 4, new Place(312, far.X, far.Y, far.Altitude))
                { Health = 1000 };
            var fight = new Fight(1, arena, [player], [cat], TimeProvider.System, _ => Task.CompletedTask,
                startsInPlace: true) { Border = border };
            fight.DrawEdge();
            var me = fight.Fighters.Single(f => f.Id == player.Id);
            fight.Walk(me, [inside, edge]);
            Assert.Equal(edge, me.Cell);
            Assert.Equal(985, me.Health);
        }
    }

    [Fact]
    public void Fleas_hurt_players_and_heal_monsters_only_once_each()
    {
        if (MapTests.Client is not { } folder) return;
        var (fight, me, monster, edge, inside) = Enter(folder, 561);
        foreach (var each in new[] { me, monster })
        {
            each.Rise(500);
            each.Cell = inside;
            Assert.True(fight.Teleport(each, each, edge, Does(EffectAction.Nothing, EffectTargets.Caster)));
            Assert.Equal(each == me ? 485 : 515, each.Health);
            each.Cell = inside;
            Assert.True(fight.Teleport(each, each, edge, Does(EffectAction.Nothing, EffectTargets.Caster)));
            Assert.Equal(each == me ? 485 : 515, each.Health);
            each.Cell = new Cell(0, 0, 0);
        }
    }

    private static FightSpell Real(string folder, params SpellEffect[] effects)
    {
        var book = new SpellBook(folder);
        return Spell(effects) with { Inside = book.Within, EffectOf = book.Effect, StateOf = book.State, AreaOf = book.Area };
    }

    private static void Put(string folder, Fight fight, Fighter whom, int state, int level) =>
        new SpellRun(fight, Real(folder, Does(EffectAction.PutState, EffectTargets.InArea, state, level, -1))).Go(whom, whom.Cell);

    private static int LevelOf(Fighter who, int state) => who.InState(state)?.Level ?? 0;

    /// <summary>Two movement points at most, for either side, and as much of them as the will of whoever comes there lets it.</summary>
    [Theory]
    [InlineData(Mud, -100, 2)]
    [InlineData(Mud, 100, 0)]
    [InlineData(Quicksand, -100, 2)]
    [InlineData(Quicksand, 100, 0)]
    public void Mud_and_quicksand_go_by_the_will_of_whoever_comes(int area, int will, int lost)
    {
        if (MapTests.Client is not { } folder) return;
        var (fight, me, monster, edge, inside) = Enter(folder, area, will);
        foreach (Fighter each in new[] { me, monster })
        {
            each.Cell = inside;
            each.MovementPoints = 6;
            Assert.True(fight.Teleport(each, each, edge, Does(EffectAction.Nothing, EffectTargets.Caster)));
            Assert.Equal((each.Id, 6 - lost), (each.Id, each.MovementPoints));
            each.Cell = new Cell(0, 0, 0);
        }
    }

    /// <summary>Whoever begins its turn there is caught as well, but not twice: what has caught it once waits for the end of its turn.</summary>
    [Theory]
    [InlineData(Mud)]
    [InlineData(Quicksand)]
    public void To_begin_a_turn_there_counts_and_once_is_enough_until_it_ends(int area)
    {
        if (MapTests.Client is not { } folder) return;
        var (fight, me, monster, edge, inside) = Enter(folder, area);
        me.Cell = edge;
        fight.OnTurnGround(me, starting: true);
        Assert.Equal(4, me.MovementPoints);
        fight.Age(me, starting: false);
        me.Cell = inside;
        var thrown = Does(EffectAction.Nothing, EffectTargets.Caster);
        me.MovementPoints = 6;
        Assert.True(fight.Teleport(monster, me, edge, thrown));           // in the turn of somebody else
        Assert.Equal(4, me.MovementPoints);
        fight.OnTurnGround(me, starting: true);
        Assert.Equal(4, me.MovementPoints);
        fight.Walk(me, [edge, inside]);
        me.MovementPoints = 4;
        fight.Walk(me, [inside, edge]);
        Assert.Equal(3, me.MovementPoints);                               // the step alone
        Assert.Equal(6, monster.MovementPoints);
    }

    /// <summary>All that brings somebody there does the same: to walk, to be pushed or drawn, to be thrown and to change places.</summary>
    [Theory]
    [InlineData("push")]
    [InlineData("draw")]
    [InlineData("throw")]
    [InlineData("swap")]
    public void Whatever_brings_somebody_there_sets_it_off(string how)
    {
        if (MapTests.Client is not { } folder) return;
        var (fight, me, monster, edge, inside) = Enter(folder, Quicksand);
        (int x, int y) = (edge.X - inside.X, edge.Y - inside.Y);
        Cell Beyond(int cells) => new(inside.X - x * cells, inside.Y - y * cells, inside.Altitude);
        SpellEffect effect = Does(EffectAction.Nothing, EffectTargets.Caster);
        if (how == "push")
        {
            monster.Cell = Beyond(1);
            Assert.False(fight.Shove(monster, me, Way(x, y), 1, effect, null, false, out _));
        }
        else if (how == "draw")
        {
            monster.Cell = Beyond(2);
            Assert.True(fight.Approach(me, edge, 1, effect));
        }
        else if (how == "throw")
        {
            monster.Cell = Beyond(1);
            Assert.True(fight.Carry(monster, me, effect));
            Assert.Equal(6, me.MovementPoints);
            Assert.True(fight.Throw(monster, edge, [], effect, overAnything: false));
        }
        else
        {
            monster.Cell = edge;
            Assert.True(fight.Swap(monster, me, effect));
        }
        Assert.Equal((edge, 4), (me.Cell, me.MovementPoints));

        static int Way(int x, int y) => Enumerable.Range(0, 8).First(way => EffectArea.Step(way) == (x, y));
    }

    /// <summary>Six out of a hundred of the health there is left, each time; and twenty of resistance, which is not more the second time and goes with the turn.</summary>
    [Fact]
    public void Mucus_hurts_each_time_and_its_resistance_does_not_add_up()
    {
        if (MapTests.Client is not { } folder) return;
        var (fight, me, monster, edge, inside) = Enter(folder, Mucus);
        fight.Walk(me, [inside, edge]);
        Assert.Equal((940, -20, 1), (me.Health, me.Stat(FighterStat.ElementalResistance), LevelOf(me, Poisoning)));
        fight.Walk(me, [edge, inside]);
        fight.Walk(me, [inside, edge]);
        int again = 940 - me.Health;
        Assert.InRange(again, 55, 59);                                    // 6 % of 940 is 56, and a little more while the resistance is down
        Assert.Equal((-20, 1), (me.Stat(FighterStat.ElementalResistance), LevelOf(me, Poisoning)));
        fight.Age(me, starting: false);
        Assert.Equal((0, 0), (me.Stat(FighterStat.ElementalResistance), LevelOf(me, Poisoning)));
        fight.OnTurnGround(me, starting: true);
        Assert.Equal(-20, me.Stat(FighterStat.ElementalResistance));
        fight.Teleport(monster, monster, inside, Does(EffectAction.Nothing, EffectTargets.Caster));
        fight.Walk(me, [edge, edge]);
        me.Cell = new Cell(0, 0, 0);
        fight.Teleport(monster, monster, edge, Does(EffectAction.Nothing, EffectTargets.Caster));
        Assert.Equal((1000, 0), (monster.Health, LevelOf(monster, Poisoning)));
    }

    /// <summary>Four levels less of Putrefaction, once a turn and for the players alone.</summary>
    [Fact]
    public void Rest_takes_four_levels_of_putrefaction_from_the_players()
    {
        if (MapTests.Client is not { } folder) return;
        var (fight, me, monster, edge, inside) = Enter(folder, Rest);
        Put(folder, fight, me, Putrefaction, 9);
        Put(folder, fight, monster, Putrefaction, 9);
        fight.Walk(me, [inside, edge]);
        Assert.Equal(5, LevelOf(me, Putrefaction));
        fight.Walk(me, [edge, inside]);
        fight.Walk(me, [inside, edge]);
        Assert.Equal(5, LevelOf(me, Putrefaction));
        fight.Age(me, starting: false);
        fight.OnTurnGround(me, starting: true);
        Assert.Equal(1, LevelOf(me, Putrefaction));
        me.Cell = inside;
        fight.Teleport(monster, monster, edge, Does(EffectAction.Nothing, EffectTargets.Caster));
        Assert.Equal(9, LevelOf(monster, Putrefaction));
    }

    /// <summary>It adds up, each heal takes a level of it, and with ten of them whoever has it is a Living-Dead for the rest of the fight: what heals it hurts it.</summary>
    [Fact]
    public void Putrefaction_goes_with_heals_and_at_ten_makes_a_living_dead()
    {
        if (MapTests.Client is not { } folder) return;
        var (fight, me, _, _, _) = Enter(folder, Rest);
        void Heal(int action = EffectAction.NeutralHeal, params int[] marks) =>
            new SpellRun(fight, Spell(Does(action, EffectTargets.InArea, 50) with { Marks = marks })).Go(me, me.Cell);
        me.Hurt(500);
        // The client shows an icon only for the rows that say so, whatever else it is told of the state.
        bool IsListed(int state) => me.Lasting.Exists(each => each.Source?.State?.Id == state && each is { Shown: true, Effect.ListsState: true });
        Put(folder, fight, me, Putrefaction, 1);
        Put(folder, fight, me, Putrefaction, 2);
        Assert.True(IsListed(Putrefaction));
        Assert.Equal(3, LevelOf(me, Putrefaction));
        Heal();
        Assert.Equal((2, 550, 0), (LevelOf(me, Putrefaction), me.Health, LevelOf(me, LivingDead)));
        Put(folder, fight, me, Putrefaction, 8);
        Assert.Equal(1, LevelOf(me, LivingDead));
        Assert.True(IsListed(LivingDead));
        Heal();
        Assert.Equal((500, 1), (me.Health, LevelOf(me, LivingDead)));
        Heal(EffectAction.FireHeal);
        Assert.Equal(450, me.Health);
        Heal(EffectAction.NeutralHeal, (int)EffectMark.HealsUndead);
        Assert.Equal(500, me.Health);
        for (int turn = 0; turn < 3; turn++)
        {
            fight.Age(me, starting: true);
            fight.Age(me, starting: false);
        }
        Assert.Equal(1, LevelOf(me, LivingDead));
    }
}
