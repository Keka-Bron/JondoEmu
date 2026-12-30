using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What the bosses of the dungeons do, as a group that fought them for real has found it.</summary>
public sealed class SpellsOfBossesTests
{
    /// <summary>Maelstrom of Imagorila: a group for all the enemies, wherever they are, with a blow inside for all the enemies.</summary>
    [Fact]
    public void A_group_for_a_whole_side_strikes_each_of_them_once()
    {
        var place = new Place(1, 0, 0, 0);
        var boss = new Challenger(-1, ActorKind.Monster, 17, 10, place) { Health = 100, ActionPoints = 6 };
        Challenger[] players = [.. Enumerable.Range(1, 6).Select(at => boss with { Id = at, Kind = ActorKind.Player, Breed = 1, Place = new Place(1, at, 0, 0) })];
        var fight = new Fight(1, new Arena(place, null), [boss], players, new HandClock(), _ => Task.CompletedTask);
        SpellEffect all = Does(EffectAction.Group, EffectTargets.Enemies, 1, 1) with { Id = 50 }, blow = Does(EffectKind.FireDamage, EffectTargets.Enemies, 7) with { Id = 51 };
        Fighter caster = fight.Fighters.Single(each => each.Id == -1);
        new SpellRun(fight, Spell(all) with { Inside = each => each.Id == 50 ? [blow] : [] }).Go(caster, caster.Cell);
        Assert.All(fight.Fighters.Where(each => each.Id > 0), each => Assert.Equal(93, each.Health));
    }

    private static FightSpells? Tables() => MapTests.Client is { } folder ? new FightSpells(new SpellBook(folder), Monster.All(folder)) : null;

    /// <summary>Something that waits for an event of the client by its number, and that adds to the lock of whoever has it each time.</summary>
    private static FightSpell Waits(int @event, TriggerListener listens)
    {
        SpellEffect waits = Does(EffectAction.Group, EffectTargets.InArea) with
        {
            Id = 50, Turns = new PerLevel(-1, 0), Listens = listens, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.Holder,
            Times = new PerLevel(-1, 0), Triggers = [[], [], [], [], [], [@event], []],
        };
        return Spell(waits) with { Inside = each => each.Id == 50 ? [Does(EffectAction.AnyGain, EffectTargets.InArea, 30, 0, (int)FighterStat.Lock) with { Id = 51, Turns = new PerLevel(-1, 0) }] : [] };
    }

    private static (Fight Fight, Fighter Me, Fighter Foe) Beside(int dodge, int locks)
    {
        var place = new Place(1, 0, 0, 0);
        Challenger Who(long id, int kind) => new(id, kind, 1, 200, place) { Health = 100, ActionPoints = 6, MovementPoints = 6, Stat = stat => stat == FighterStat.Dodge ? dodge : stat == FighterStat.Lock && id < 0 ? locks : 0 };
        var fight = new Fight(1, new Arena(place, null), [Who(1, ActorKind.Player)], [Who(-1, ActorKind.Monster)], new HandClock(), _ => Task.CompletedTask);
        Fighter me = fight.Fighters[0], foe = fight.Fighters[1];
        (me.Cell, foe.Cell) = (new Cell(0, 0, 0), new Cell(-1, 0, 0));
        foe.Direction = 1;                               // it looks at it
        return (fight, me, foe);
    }

    /// <summary>Monkey Business: "AP cost of the lock" and "MP cost of the lock" are the client's own words for what it waits for, and it gives as much back.</summary>
    [Fact]
    public void What_a_lock_has_taken_can_be_given_back()
    {
        const int monkeyBusiness = 4040;
        if (Tables() is not { } spells)
            return;
        var (plain, one, _) = Beside(dodge: 0, locks: 500);
        Assert.True(plain.Walk(one, [one.Cell, new Cell(1, 0, 0)]));
        Assert.True(one.ActionPoints < 6 && one.MovementPoints < 5);
        var (fight, me, _) = Beside(dodge: 0, locks: 500);
        new SpellRun(fight, spells.Being(monkeyBusiness, 1)).Stand(me);
        Assert.True(fight.Walk(me, [me.Cell, new Cell(1, 0, 0)]));
        Assert.Equal((6, 5), (me.ActionPoints, me.MovementPoints));
    }

    /// <summary>The state of the bosses: after somebody has got away from them, paying or not, they lock nobody else in that turn.</summary>
    [Theory]
    [InlineData(500, 0)]
    [InlineData(0, 500)]
    public void A_boss_that_somebody_has_got_away_from_locks_no_more_in_that_turn(int dodge, int locks)
    {
        const int locksOnce = 7998;
        if (Tables() is not { } spells)
            return;
        var (fight, me, boss) = Beside(dodge, locks);
        new SpellRun(fight, spells.Being(locksOnce, 1)).Stand(boss);
        Assert.Equal(dodge > 0, fight.LossAt(me, me.Cell) == (0, 0));
        Assert.True(fight.Walk(me, [me.Cell, new Cell(1, 0, 0)]));
        Assert.True(boss.Has(FightProperty.CannotLock));
    }

    /// <summary>Mucus Trail: it is left at the start and at the end of a turn, and at each step between them.</summary>
    [Fact]
    public void A_trail_is_left_on_every_cell_of_the_way()
    {
        const int trail = 2712, mucus = 675;
        if (Tables() is not { } spells)
            return;
        var (fight, me, foe) = Beside(dodge: 0, locks: 0);
        foe.Cell = new Cell(9, 9, 0);
        new SpellRun(fight, spells.Being(trail, 1)).Stand(me);
        Assert.True(fight.Walk(me, [me.Cell, new Cell(1, 0, 0), new Cell(2, 0, 0), new Cell(3, 0, 0)]));
        Assert.Equal([(1, 0), (2, 0), (3, 0)], fight.Zones.Where(zone => zone.Row.Id == mucus).Select(zone => (zone.Cell.X, zone.Cell.Y)).Order());
        Assert.Equal(new Cell(3, 0, 0), me.Cell);
    }

    /// <summary>The state of carrying ends when whoever is carried is let go of.</summary>
    [Fact]
    public void Who_lets_go_of_what_it_carries_is_heard()
    {
        const int letGo = 1031;
        var (fight, me, ally, _) = TacticsTests.Party();
        new SpellRun(fight, Waits(letGo, TriggerListener.Anybody)).Go(me, me.Cell);
        Assert.True(fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea)));
        int before = me.Stat(FighterStat.Lock);
        new SpellRun(fight, Spell(Does(EffectAction.Throw, EffectTargets.InArea))).Go(me, new Cell(0, 4, 0));
        Assert.Equal((before + 30, 4), (me.Stat(FighterStat.Lock), ally.Cell.Y));
    }

    /// <summary>State 3478: whoever has it goes down when none of its side is left.</summary>
    [Fact]
    public void The_last_one_of_a_side_hears_that_the_others_are_gone()
    {
        const int notAlone = 3478;
        if (Tables() is not { } spells)
            return;
        var (fight, me, ally, enemy) = TacticsTests.Party();
        new SpellRun(fight, spells.Being(notAlone, 1)).Stand(me);
        Assert.True(me.Alive);
        fight.Kill(enemy, ally, Does(EffectAction.Kill, EffectTargets.InArea));
        Assert.False(me.Alive);
    }

    /// <summary>Two rows say their own number to others of the same spell (2180 and 2219): an effect that does nothing is heard as any other.</summary>
    [Fact]
    public void What_only_says_a_number_is_heard()
    {
        const int said = 2180;
        var (fight, me, _, _) = TacticsTests.Party();
        FightSpell waits = Waits(said, TriggerListener.Caster);
        new SpellRun(fight, waits with { Effects = [waits.Effects[0] with { Triggers = [[], [], [], [said], [], [], []] }] }).Go(me, me.Cell);
        int before = me.Stat(FighterStat.Lock);
        new SpellRun(fight, Spell(Does(EffectAction.Nothing, EffectTargets.InArea) with { Triggers = [[], [], [], [], [], [], [said]] })).Go(me, me.Cell);
        Assert.Equal(before + 30, me.Stat(FighterStat.Lock));
    }

    /// <summary>
    /// Ours: Vampyro begins with what he only has now and then, and not with his dearest blows: he blinds whoever he faces, calls his own and takes one to his platform.
    /// </summary>
    [Fact]
    public void A_boss_begins_with_what_it_has_now_and_then()
    {
        FightSpell blow = Spell(Does(EffectKind.FireDamage, Enemy, 9)) with { Uid = 2, Id = 2, Cost = 3, Power = 9, PerTurn = 2 };
        FightSpell mark = Spell(Does(EffectAction.PutState, Enemy, 700, 1, -1)) with { Uid = 3, Id = 3, Cost = 2, PerTurn = 1, Cooldown = 6, StateOf = id => new SpellState(id, 1) { Turns = new PerLevel(-1, 0) } };
        var (fight, me, _, enemy) = TacticsTests.Party(blow, mark);
        MonsterMind.Play(fight, me);
        Assert.NotNull(enemy.InState(700));
        Assert.Equal(91, enemy.Health);
    }

    /// <summary>But not with what kills at once whoever it is aimed at, as Flesh and Blood of Viktoria-Franka Enstein (4944) does.</summary>
    [Fact]
    public void A_boss_does_not_begin_by_slaying_somebody()
    {
        FightSpell slays = Spell(Does(EffectAction.Kill, Enemy)) with { Uid = 3, Id = 3, Cost = 0, PerTurn = 1, Cooldown = 3 };
        var (fight, me, _, enemy) = TacticsTests.Party(slays);
        MonsterMind.Play(fight, me);
        Assert.True(enemy.Alive);
    }

    /// <summary>The platform that Vampyro raises at the start of each turn of the fight is one, however many turns there are.</summary>
    [Fact]
    public void What_blocks_a_cell_is_not_put_twice_on_it()
    {
        const int raised = 328;
        if (Tables() is not { } spells)
            return;
        var (fight, me, _, _) = TacticsTests.Party();
        for (int turn = 0; turn < 3; turn++)
            new SpellRun(fight, spells.With(Spell(Does(EffectAction.LeaveThing, EffectTargets.InArea, raised)))).Go(me, new Cell(4, 4, 0));
        Assert.Single(fight.Zones);
    }

    /// <summary>The Soft Oak: from its second turn on a Polter comes out of where a rift was in the turn before.</summary>
    [Fact]
    public void The_Polters_come_out_of_their_cells()
    {
        const int treechnids = 202, oak = 4874, polter = 4991, calls = 6666;
        if (MapTests.Client is not { } folder || Tables() is not { } spells)
            return;
        var laid = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder).AreasOf(treechnids)[^1].Laid;
        Assert.True(laid.Count > 1);
        var place = new Place(1, laid[0].X, laid[0].Y, 0);
        var boss = new Challenger(-1, ActorKind.Monster, oak, 145, place) { Health = 5000 };
        var fight = new Fight(1, new Arena(place, null), [boss with { Id = 1, Kind = ActorKind.Player }], [boss], new HandClock(), _ => Task.CompletedTask)
            { Laid = [.. laid.Select(thing => (spells.Ground(thing.Area)!, thing.X, thing.Y))] };
        fight.LayWhatWasThere();
        Fighter trunk = fight.Fighters.Single(each => each.Id == -1);
        (trunk.Cell, fight.Fighters.Single(each => each.Id == 1).Cell) = (new Cell(laid[0].X - 9, laid[0].Y + 1, 0), new Cell(laid[0].X - 9, laid[0].Y + 3, 0));
        FightSpell call = spells.Being(1, 1).SpellOf(calls, 145)!;
        new SpellRun(fight, call).Go(trunk, trunk.Cell);
        Assert.DoesNotContain(fight.Fighters, each => each.Who.Breed == polter);
        new SpellRun(fight, call).Go(trunk, trunk.Cell);
        Assert.Contains(fight.Fighters, each => each.Who.Breed == polter);
    }

    /// <summary>The Ancestral Crackler strikes whoever is from two to four cells around it with a spell that can only be cast on itself.</summary>
    [Fact]
    public void An_Ancestral_Crackler_strikes_those_around_it()
    {
        const int ancestral = 4510;
        if (MapTests.Client is not { } folder || Tables() is not { } spells)
            return;
        var place = new Place(1, 0, 0, 0);
        Challenger crackler = spells.Of(Monster.All(folder)[ancestral], 46, -1, place);
        var player = new Challenger(1, ActorKind.Player, 1, 46, place) { Health = 1000 };
        var fight = new Fight(1, new Arena(place, null), [player], [crackler], new HandClock(), _ => Task.CompletedTask);
        Fighter me = fight.Fighters.Single(each => each.Id == -1), foe = fight.Fighters.Single(each => each.Id == 1);
        (me.Cell, foe.Cell) = (new Cell(0, 0, 0), new Cell(3, 0, 0));
        MonsterMind.Play(fight, me);
        Assert.True(foe.Health < 1000);
    }

    /// <summary>K'mir pulls who is linked by it for a turn, and what moves it in any other way than on foot, a portal too, breaks the link.</summary>
    [Fact]
    public void A_portal_breaks_what_a_teleport_breaks()
    {
        const int linked = 3681;
        if (Tables() is not { } spells)
            return;
        var (fight, me, foe) = Beside(dodge: 0, locks: 0);
        foe.Cell = new Cell(9, 9, 0);
        var portal = new GroundArea(5, "GATE") { Shape = AreaShape.Point, Times = -1 };
        FightSpell opens = Spell(Does(EffectAction.LeaveThing, EffectTargets.InArea, 5)) with { AreaOf = _ => portal };
        new SpellRun(fight, opens).Go(me, me.Cell);
        new SpellRun(fight, opens).Go(me, new Cell(5, 0, 0));
        new SpellRun(fight, spells.Being(linked, 1)).Stand(me);
        Assert.NotNull(me.InState(linked));
        Assert.True(fight.Walk(me, [me.Cell, new Cell(5, 0, 0)]));
        Assert.Null(me.InState(linked));
    }
}
