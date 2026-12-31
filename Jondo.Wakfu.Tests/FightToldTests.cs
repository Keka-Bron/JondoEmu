using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What the clients are told of a fight, in which order and with which numbers: they show just that.</summary>
public sealed class FightToldTests
{
    [Fact]
    public void Spending_a_class_resource_shows_only_the_points_spent()
    {
        var (fight, me, _, _, told) = Heard();
        me.SetStat(FighterStat.StasisPoints, 3);
        var spend = Spell(Does(EffectAction.AnyLoss, EffectTargets.Caster, 5, 0, (int)FighterStat.StasisPoints));
        new SpellRun(fight, spend).Go(me, me.Cell);
        new SpellRun(fight, spend).Go(me, me.Cell);
        var spent = Assert.Single(told.OfType<EffectExecution>(), each => each.Kind == EffectAction.AnyLoss);
        Assert.Equal(3, spent.Value);
        Assert.False(spent.Stays);
    }

    private const int Header = 4 + 4 + 4, State = 5, Inner = 21;

    /// <summary>The client asks for them before it lets go a spell that wants a glyph with that state near.</summary>
    [Fact]
    public void The_states_of_what_lies_on_the_ground_are_told()
    {
        var state = new SpellState(8, MaxLevel: 50) { Turns = new PerLevel(-1, 0) };
        SpellEffect left = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 5) with { Turns = new PerLevel(2, 0) };
        SpellEffect marks = Does(EffectAction.PutState, EffectTargets.InArea | EffectTargets.EffectArea, 8, 40, -1) with { Criterion = "IsOwnSpecificArea(5)" };
        FightSpell spell = Spell(left, marks) with { AreaOf = _ => new GroundArea(5, "GLYPH") { Shape = AreaShape.Cross, Size = [1], Times = -1 }, StateOf = _ => state };
        var (fight, me, _, _, told) = Heard(spell);
        fight.Cast(me, spell, new Cell(me.Cell.X + 1, me.Cell.Y, 0));
        Assert.Contains(told.OfType<EffectApplication>(), each => each.Effect.TargetId == Assert.Single(fight.Zones).Body.Id && each.Effect.Kind == EffectAction.State);
    }

    /// <summary>The client lists a state by the row of it that says so, and a property only once it has happened: the icon of a Living-Dead.</summary>
    [Fact]
    public void A_state_is_listed_by_the_row_that_says_so_and_a_property_once_it_has_happened()
    {
        const int silent = 22;
        SpellEffect mark = Does(EffectAction.Nothing, EffectTargets.InArea) with { Id = silent, Turns = new PerLevel(-1, 0) };
        SpellEffect property = Does(EffectAction.Property, EffectTargets.InArea, FightProperty.Undead) with { Id = Inner, Turns = new PerLevel(-1, 0), ListsState = true };
        var state = new SpellState(8, MaxLevel: 1) { Turns = new PerLevel(-1, 0), IsSeen = true, Effects = [silent, Inner] };
        FightSpell spell = Spell(Does(EffectAction.PutState, EffectTargets.InArea, 8, 1, -1)) with { StateOf = _ => state, EffectOf = id => id == silent ? mark : property };
        var (fight, me, _, _, told) = Heard(spell);
        new SpellRun(fight, spell).Go(me, me.Cell);
        Assert.Single(told.OfType<EffectApplication>(), each => each.Effect.EffectUid == Inner);
        Assert.Single(told.OfType<EffectExecution>(), each => each.EffectUid == Inner);
    }

    /// <summary>The last blow says all the harm it did, and not only the health that was left.</summary>
    [Theory]
    [InlineData(30, 0, 100, 100, 30)]
    [InlineData(30, 20, 100, 100, 50)]                       // with armor, which goes first
    [InlineData(100, 0, 100, 100, 100)]
    [InlineData(100, 0, 40, 40, 40)]
    [InlineData(100, 50, 40, 40, 40)]
    public void A_blow_says_the_harm_it_does_and_not_the_health_there_was(int health, int armor, int harm, int told, int suffered)
    {
        var (fight, me, _, foe, all) = Heard();
        foe.Hurt(100 - health);
        long before = foe.Suffered;
        foe.SetArmor(armor);
        SpellEffect blow = Does(EffectKind.FireDamage, Enemy, harm) with { Id = 77 };
        int done = 0;
        fight.CarriedOut = (_, _, value) => done = value;
        new SpellRun(fight, Spell(blow)).Go(me, foe.Cell);
        Assert.Equal(told, all.OfType<EffectExecution>().Single(each => each.EffectUid == 77).Value);
        Assert.Equal((suffered, suffered - Math.Min(armor, suffered)), (done, (int)(foe.Suffered - before)));
        Assert.Equal(health + armor > harm, foe.Alive);
    }

    /// <summary>A heal says what it gave: the client cuts it to the health that was missing in its own reckoning too.</summary>
    [Fact]
    public void A_heal_says_the_health_it_gave_back()
    {
        var (fight, me, _, _, all) = Heard();
        me.Hurt(10);
        new SpellRun(fight, Spell(Does(EffectKind.NeutralHeal, EffectTargets.Caster, 50) with { Id = 77 })).Go(me, me.Cell);
        Assert.Equal((10, 100), (all.OfType<EffectExecution>().Single(each => each.EffectUid == 77).Value, me.Health));
    }

    /// <summary>
    /// The animation of some spells is the picture of a row that does nothing else, on a cell or on somebody, and has no script by its number: nobody saw the
    /// Revitalization of the Eniripsa, with 24 more spells of the classes that have a row like it.
    /// </summary>
    [Theory]
    [InlineData(780, 402, 367693, 0)]
    [InlineData(7212, 304, 416760, 1)]
    public void What_a_spell_has_only_to_be_seen_is_told(int spell, int action, int row, long on)
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        FightSpell cast = new FightSpells(book).Of(book.Spell(spell)!, 100) with { Cost = 0, WakfuCost = 0 };
        var (fight, me, _, _, told) = Heard(cast);
        var aimed = new Cell(1, 0, 0);
        Assert.True(fight.Cast(me, cast, aimed));
        EffectExecution seen = told.OfType<EffectExecution>().First(each => each.EffectUid == row);
        Assert.Equal((action, on), (seen.Kind, seen.TargetId));
        if (on == EffectExecution.Nobody)
            Assert.Equal(aimed, seen.At);
    }

    /// <summary>What is drawn until an effect goes is not for one that only happens: it would never go.</summary>
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 0)]
    public void A_picture_is_told_when_it_ends_by_itself(bool once, bool pictured, int times)
    {
        SpellEffect shows = Does(EffectAction.Nothing, EffectTargets.Caster) with { Id = 77, PlaysOnce = once, Picture = once || pictured ? "start|1|end|12|type|2|data|1|broadcast|false" : "" };
        var (fight, me, _, _, told) = Heard();
        new SpellRun(fight, Spell(shows)).Go(me, me.Cell);
        Assert.Equal(times, told.OfType<EffectExecution>().Count(each => each.EffectUid == 77));
    }

    /// <summary>
    /// The client forgets by itself what a fight has put on somebody, but not the states that are for the world too: the bonus to the loot of a rift stayed
    /// at the top of the window for good.
    /// </summary>
    [Theory]
    [InlineData(6820)]
    [InlineData(6843)]
    public void What_a_fight_has_put_on_somebody_and_the_client_would_keep_ends_with_it(int state)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int party = 6808;                              // this one is only for fights, and nothing has to be said
        var spells = new FightSpells(new SpellBook(folder));
        var (fight, me, friend, foe, told) = Heard();
        foreach (Fighter each in new[] { me, friend })
            new SpellRun(fight, spells.Being(state, 3)).Go(each, each.Cell);
        new SpellRun(fight, spells.Being(party, 1)).Go(me, me.Cell);
        var before = told.OfType<EffectApplication>().Select(each => each.Effect).ToList();
        long[] Uids(Func<EffectExecution, bool> of) => [.. before.Where(of).Select(each => each.Uid).Order()];
        long[] states = Uids(each => each.Kind == EffectAction.State && each.State >> 16 == state);
        Assert.Equal(2, states.Length);
        int at = told.Count;
        fight.Cast(me, Spell(Does(EffectKind.FireDamage, Enemy, 1000)), foe.Cell);
        typeof(Fight).GetMethod("End", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(fight, [0]);
        int end = told.FindIndex(each => each is FightEnd);
        Assert.True(end > at);
        long[] ended = [.. told[at..end].OfType<EffectRemoval>().Select(each => each.Effect.Uid).Order()];
        Assert.Subset(ended.ToHashSet(), states.ToHashSet());
        Assert.Subset(ended.ToHashSet(), Uids(each => each.Origin is { } of && of.Kind == EffectOrigin.State && of.Id >> 16 == state).ToHashSet());
        Assert.DoesNotContain(ended, uid => before.Any(each => each.Uid == uid && each.State >> 16 == party));
        Assert.IsType<FightActionsEnd>(told[..end].Last(each => each is EffectRemoval or FightActionsEnd));
    }

    /// <summary>Two against two on flat ground, with all that is told from then on.</summary>
    private static (Fight Fight, Fighter Me, Fighter Friend, Fighter Foe, List<IToClient> Told) Heard(params FightSpell[] spells)
    {
        List<IToClient> told = [];
        Challenger Who(long id, int x) => new(id, ActorKind.Player, 1, 10, new Place(1, x, 0, 0)) { Health = 100, ActionPoints = 6, MovementPoints = 5, WakfuPoints = 6, Spells = spells };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, 0), Who(2, 1)], [Who(3, 5)], new HandClock(), _ => Task.CompletedTask)
        {
            Lots = new Random(1), Overheard = told.Add,
        };
        (Fighter me, Fighter friend, Fighter foe) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2]);
        (me.Cell, friend.Cell, foe.Cell) = (new Cell(0, 0, 0), new Cell(0, 5, 0), new Cell(2, 0, 0));
        return (fight, me, friend, foe, told);
    }

    private static byte[] Written(IToClient what)
    {
        var writer = new WireWriter();
        what.Write(writer);
        return writer.ToArray();
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(0, 1, 3)]
    [InlineData(-1, 0, 5)]
    [InlineData(0, -1, 7)]
    public void A_walk_says_the_way_first_and_then_that_it_is_on_foot(int x, int y, int way)
    {
        const int onFoot = 0, cell = 4 + 4 + 2;
        var (fight, me, _, _, told) = Heard();
        Assert.True(fight.Walk(me, [me.Cell, new Cell(x, y, 0), new Cell(2 * x, 2 * y, 0)]));
        FighterMove walk = told.OfType<FighterMove>().Single();
        byte[] body = Written(walk);
        Assert.Equal((way, onFoot), (body[Header + 8], body[Header + 9]));
        Assert.Equal(Header + 10 + cell * walk.Path.Count, body.Length);         // every cell of it, the one it was on too
        Assert.Equal(new Cell(0, 0, 0), walk.Path[0]);
    }

    [Fact]
    public void What_a_walk_and_a_cast_cost_is_told_once_and_as_nothing_else()
    {
        FightSpell spell = Spell(Does(EffectKind.FireDamage, Enemy, 10)) with { WakfuCost = 1 };
        var (fight, me, _, foe, told) = Heard(spell);
        fight.Walk(me, [me.Cell, new Cell(0, 1, 0), new Cell(1, 1, 0)]);
        fight.Cast(me, spell, foe.Cell);
        Assert.Equal(
            [(EffectKind.Spending, EffectExecution.NoRow, 2 << 8), (EffectKind.Spending, EffectExecution.NoRow, 1 << 16 | 2)],
            told.OfType<EffectExecution>().Where(each => each.TargetId == me.Id).Select(each => (each.Kind, each.EffectUid, each.Value)));
        Assert.Equal((4, 3, 5), (me.ActionPoints, me.MovementPoints, me.WakfuPoints));
    }

    [Fact]
    public void The_fighter_sheet_receives_a_scriptless_state_marker_and_its_removal()
    {
        var marker = Does(EffectAction.Nothing, EffectTargets.InArea) with
        {
            Id = Inner, ParentKind = "STATE", Parent = State, Turns = new PerLevel(-1, 0)
        };
        var state = new SpellState(State, 1) { Turns = new PerLevel(-1, 0), Effects = [Inner] };
        var spell = Spell(Does(EffectAction.PutState, Enemy, State, 1, -1)) with
        {
            StateOf = _ => state, EffectOf = _ => marker
        };
        var (fight, me, _, foe, told) = Heard(spell);
        Assert.True(fight.Cast(me, spell, foe.Cell));
        var shown = told.OfType<EffectApplication>().Single(each => each.Effect.EffectUid == Inner).Effect;
        Assert.Equal((EffectOrigin.State, (long)EffectExecution.StateOf(State, 1)), shown.Origin);
        Assert.Equal(foe.Id, shown.TargetId);
        fight.TakeAway(foe.InState(State)!);
        Assert.Contains(told.OfType<EffectRemoval>(), each => each.Effect.Uid == shown.Uid);
    }

    [Fact]
    public void A_state_is_told_without_the_row_that_puts_it()
    {
        var state = new SpellState(State, MaxLevel: 60) { Turns = new PerLevel(-1, 0) };
        FightSpell spell = Spell(Does(EffectAction.PutState, Enemy, State, 23, -1) with { Id = 409333 }) with { StateOf = _ => state };
        var (fight, me, _, foe, told) = Heard(spell);
        fight.Cast(me, spell, foe.Cell);
        EffectExecution put = told.OfType<EffectExecution>().Single(each => each.Kind == EffectAction.State);
        Assert.Equal((EffectExecution.NoRow, 0, EffectExecution.StateOf(State, 23)), (put.EffectUid, put.Value, put.State));
        fight.TakeAway(foe.InState(State)!);
        Assert.Equal(EffectExecution.NoRow, told.OfType<EffectRemoval>().Single().Effect.EffectUid);
    }

    [Fact]
    public void What_is_only_there_to_be_seen_is_told_in_its_place_and_on_its_cell()
    {
        SpellEffect comesBack = Does(EffectAction.Nothing, EffectTargets.Caster) with { Id = 7, Script = 1020101 }, unseen = comesBack with { Id = 8, Script = 0 };
        SpellEffect raven = Does(EffectAction.NothingOnCell, EffectTargets.InArea) with { Id = 9, Script = 1020200 };
        FightSpell spell = Spell(Does(EffectAction.TeleportCaster, EffectTargets.InArea), comesBack, unseen, raven, Does(EffectKind.FireDamage, Enemy, 10) with { Area = AreaShape.Cross, AreaSize = [1] });
        var (fight, me, _, foe, told) = Heard(spell);
        fight.Cast(me, spell, new Cell(1, 0, 0));
        List<EffectExecution> all = [.. told.OfType<EffectExecution>()];
        Assert.Equal([EffectKind.Spending, EffectAction.TeleportCaster, EffectAction.Nothing, EffectAction.NothingOnCell, EffectKind.FireDamage], all.Select(each => each.Kind));
        Assert.Equal((7L, me.Id, new Cell(1, 0, 0)), (all[2].EffectUid, all[2].TargetId, all[2].At!.Value));
        Assert.Equal((9L, EffectExecution.Nobody, new Cell(1, 0, 0)), (all[3].EffectUid, all[3].TargetId, all[3].At!.Value));
        Assert.Equal(Written(all[2]).Length - 2, Written(all[2] with { TargetId = EffectExecution.Nobody }).Length); // nobody is not said at all
        Assert.Equal(foe.Id, all[4].TargetId);
    }

    [Fact]
    public void Who_falls_is_told_to_be_down_and_who_comes_back_to_play_again()
    {
        const byte down = 0, playing = 1, dead = 2;
        Assert.Equal(down, Written(new FighterDeath(1, 1, 5) { CanBeRaised = true })[^1]);
        Assert.Equal(dead, Written(new FighterDeath(1, 1, 5))[^1]);
        Assert.Equal(playing, Written(new FighterBack(1, 1, 5))[^1]);
    }

    [Fact]
    public void A_blow_falls_on_who_has_just_been_pushed()
    {
        SpellEffect group = Does(EffectAction.Group, EffectTargets.InArea) with { Id = 20 }, push = Does(EffectAction.Push, EffectTargets.InArea, 1), blow = Does(EffectKind.EarthDamage, Enemy, 10);
        FightSpell spell = Spell(group) with { Inside = effect => effect.Id == 20 ? [push, blow] : [] };
        var (fight, me, _, foe, told) = Heard(spell);
        foe.Direction = 5;
        fight.Cast(me, spell, foe.Cell);
        Assert.Equal((new Cell(3, 0, 0), 90), (foe.Cell, foe.Health));
        Assert.Equal([EffectAction.Push, EffectKind.EarthDamage], told.OfType<EffectExecution>().Skip(1).Select(each => each.Kind));
    }

    [Fact]
    public void A_state_nobody_is_named_for_is_the_casters_and_a_level_is_that_very_one()
    {
        var state = new SpellState(State, MaxLevel: 9) { Turns = new PerLevel(-1, 0) };
        SpellEffect Blow(string when) => Does(EffectKind.FireDamage, Enemy, 10) with { Criterion = when };
        FightSpell puts = Spell(Does(EffectAction.PutState, EffectTargets.Caster, State, 2, -1)) with { StateOf = _ => state, Cost = 0 };
        foreach (var (when, holds) in new[]
                 {
                     ("HasState(5)", true), ("HasState(5, \"caster\")", true), ("HasState(5, \"target\")", false), ("HasState(5, 2)", true), ("HasState(5, 1)", false),
                     ("HasStateFromLevel(5, 1)", true), ("HasStateFromLevel(5, 3)", false), ("GetStateLevel(5) == 2", true),
                 })
        {
            FightSpell spell = Spell(Blow(when));
            var (fight, me, _, foe, _) = Heard(puts, spell);
            fight.Cast(me, puts, me.Cell);
            fight.Cast(me, spell, foe.Cell);
            Assert.True(holds == foe.Health < 100, when);
        }
    }

    [Fact]
    public void A_state_without_turns_does_what_it_does_and_can_do_it_again()
    {
        var state = new SpellState(State, MaxLevel: 1) { Effects = [Inner] };
        SpellEffect heals = Does(EffectKind.NeutralHeal, EffectTargets.Anybody, 5) with { Id = Inner };
        FightSpell spell = Spell(Does(EffectAction.PutState, EffectTargets.Caster, State, 1, -1)) with { StateOf = _ => state, EffectOf = _ => heals };
        var (fight, me, _, _, _) = Heard(spell);
        me.Hurt(50);
        fight.Cast(me, spell, me.Cell);
        int once = me.Health;
        fight.Cast(me, spell, me.Cell);
        Assert.Equal((true, 2 * (once - 50)), (once > 50, me.Health - 50));
        Assert.Null(me.InState(State));
    }

    [Fact]
    public void Copying_a_signed_stat_preserves_negative_values()
    {
        var (fight, me, _, foe, told) = Heard();
        me.SetStat(FighterStat.FireResistance, -40);
        var effect = Does(EffectAction.CopyOnce, Enemy, (int)FighterStat.FireResistance, 50);
        new SpellRun(fight, Spell(effect)).Go(me, foe.Cell);
        Assert.Equal(-20, foe.Stat(FighterStat.FireResistance));
        Assert.Equal(-20, Assert.Single(told.OfType<EffectExecution>(), each => each.Kind == EffectAction.CopyOnce).Value);
    }

    [Theory]
    [InlineData(FighterStat.Health, 0, 1)]
    [InlineData(FighterStat.Health, -50, 1)]
    [InlineData(FighterStat.ActionPoints, -50, 0)]
    [InlineData(FighterStat.MovementPoints, -50, 0)]
    [InlineData(FighterStat.WakfuPoints, -50, 0)]
    public void Copied_resources_never_report_less_than_the_gauge_floor(FighterStat stat, int share, int floor)
    {
        var (fight, me, _, foe, told) = Heard();
        var effect = Does(EffectAction.CopyOnce, Enemy, (int)stat, share);
        new SpellRun(fight, Spell(effect)).Go(me, foe.Cell);
        Assert.Equal((floor, floor), foe.Gauge(stat));
        var copied = Assert.Single(told.OfType<EffectExecution>(), each => each.Kind == EffectAction.CopyOnce);
        Assert.Equal(floor, copied.Value);
        if (stat is FighterStat.Health or FighterStat.WakfuPoints)
            Assert.Contains((10, (long)floor), copied.Detail);
    }

    [Fact]
    public void Copied_armor_uses_the_receiving_fighters_own_capacity()
    {
        var (fight, me, _, foe, _) = Heard();
        me.Armor = 40;
        foe.SetHealth(30, most: true);
        var copy = Does(EffectAction.CopyOnce, Enemy, (int)FighterStat.Armor, 100);
        Assert.Equal(15, fight.CopyOnce(me, foe, copy, FighterStat.Armor, 100));
        Assert.Equal(15, foe.Armor);
        var (other, monster, _, player) = TacticsTests.Party();
        player.Armor = 40;
        Assert.Equal(80, other.CopyOnce(player, monster, copy, FighterStat.Armor, 200));
        Assert.Equal(80, monster.Armor);
    }

    [Theory]
    [InlineData(100, 40)]
    [InlineData(200, 50)]
    [InlineData(25, 10)]
    [InlineData(0, 0)]
    public void Copied_armor_replaces_the_gauge_and_reports_the_target_limit(int share, int expected)
    {
        var (fight, me, _, foe, told) = Heard();
        me.Armor = 40;
        foe.Armor = 15;
        var effect = Does(EffectAction.CopyOnce, Enemy, (int)FighterStat.Armor, share);
        new SpellRun(fight, Spell(effect)).Go(me, foe.Cell);
        Assert.Equal((expected, 50), foe.Gauge(FighterStat.Armor));
        Assert.Equal(40, me.Armor);
        var copied = Assert.Single(told.OfType<EffectExecution>(), each => each.Kind == EffectAction.CopyOnce);
        Assert.Equal(expected, copied.Value);
        Assert.Contains((10, 50L), copied.Detail);
        Assert.Contains((12, (long)FighterStat.Armor), copied.Detail);
        foe.Hurt(20);
        Assert.Equal(100 - Math.Max(0, 20 - expected), foe.Health);
    }

    [Theory]
    [InlineData(EffectAction.SetHealth, FighterStat.Health, 200, 100)]
    [InlineData(EffectAction.SetWakfuPoints, FighterStat.WakfuPoints, 12, 6)]
    [InlineData(EffectAction.SetActionPoints, FighterStat.ActionPoints, -3, 0)]
    [InlineData(EffectAction.SetMovementPoints, FighterStat.MovementPoints, -3, 0)]
    public void A_set_effect_reports_the_points_really_left(int action, FighterStat stat, int requested, int expected)
    {
        var (fight, me, _, foe, told) = Heard();
        new SpellRun(fight, Spell(Does(action, Enemy, requested, 0))).Go(me, foe.Cell);
        Assert.Equal(expected, foe.Gauge(stat).Now);
        var shown = Assert.Single(told.OfType<EffectExecution>(), each => each.Kind == action);
        Assert.Equal(expected, shown.Value);
        Assert.False(shown.SetsMost);
    }

    [Fact]
    public async Task Ones_own_change_places_and_nobody_elses()
    {
        var (fight, me, friend, foe, told) = Heard();
        await fight.ReadyAsync(null!, false);
        (me.Cell, friend.Cell) = (fight.Arena.Nearest(me.Cell).First(cell => fight.Arena.SideOf(cell) == 0), fight.Arena.Nearest(me.Cell).Where(cell => fight.Arena.SideOf(cell) == 0).ElementAt(1));
        (Cell mine, Cell other) = (me.Cell, friend.Cell);
        told.Clear();
        await fight.PlaceAsync(null!, me.Id, other);
        Assert.Equal((other, mine), (me.Cell, friend.Cell));
        Assert.Equal([(me.Id, other), (friend.Id, mine)], told.OfType<FighterPlaced>().Select(each => (each.FighterId, each.Cell)));

        friend.Who = friend.Who with { Client = (WakfuConnection)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WakfuConnection)) };
        told.Clear();
        await fight.PlaceAsync(null!, me.Id, mine);
        await fight.PlaceAsync(null!, me.Id, foe.Cell);
        Assert.Equal((other, mine), (me.Cell, friend.Cell));
        Assert.Empty(told);
    }
}
