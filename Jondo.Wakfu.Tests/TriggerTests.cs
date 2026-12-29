using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What waits for something to happen, and what changes the thing that set it off.</summary>
public sealed class TriggerTests
{
    [Fact]
    public void The_quest_solver_can_discover_questions_behind_a_failed_gate()
    {
        var asked = new List<string>();
        bool holds = Criterion.Holds("Eligible() and (Item() or Quest())", (name, _) =>
        {
            asked.Add(name);
            return 0;
        }, inspectAll: true);
        Assert.False(holds);
        Assert.Equal(["eligible", "item", "quest"], asked);
    }

    [Theory]
    [InlineData("if true then Pick() else GetRandomNumber(5)")]
    [InlineData("if 0 then GetRandomNumber(5) else Pick()")]
    [InlineData("value = if 1 then Pick() else if Roll() then Roll() else Roll(); value == 1")]
    [InlineData("Pick() or GetRandomNumber(5)")]
    [InlineData("(0 and GetRandomNumber(5)) or Pick()")]
    [InlineData("Pick() && (1 || Check(GetRandomNumber(5)))")]
    [InlineData("0 || (0 && Roll()) || Pick()")]
    [InlineData("if false then Roll() else Pick()")]
    public void Unused_branches_do_not_consume_random_draws_or_ask_for_values(string condition)
    {
        var asked = new List<string>();
        bool holds = Criterion.Holds(condition, (name, _) =>
        {
            asked.Add(name);
            return name == "pick" ? 1 : 0;
        });
        Assert.True(holds);
        Assert.Equal(["pick"], asked);
    }

    [Theory]
    [InlineData("1 or (Roll() + )")]
    [InlineData("if 1 then 1 else Roll(")]
    public void Skipped_branches_must_still_parse(string condition) =>
        Assert.False(Criterion.Holds(condition, (_, _) => throw new InvalidOperationException()));

    private const EffectTargets Friend = EffectTargets.InArea | EffectTargets.Allies;

    /// <summary>A group that waits on whoever it falls on until something of a list happens.</summary>
    private static SpellEffect Waits(int list, int id, EffectTargets on, TriggerListener listens, TriggerRole hits, TriggerRole casts, int times = -1) =>
        Does(EffectAction.Group, on) with
        {
            Id = 50, Turns = new PerLevel(-1, 0), Times = new PerLevel(times, 0), Listens = listens, HitsWhenSetOff = hits, CastsWhenSetOff = casts,
            Triggers = [.. Enumerable.Range(0, 7).Select(at => at == list ? new[] { id } : [])],
        };

    private static FightSpell With(SpellEffect waits, params SpellEffect[] inside) => Spell(waits) with { Inside = effect => effect.Id == 50 ? inside : [] };

    private static SpellEffect Strikes(int amount) => Does(EffectKind.FireDamage, EffectTargets.Anybody, amount) with { Id = 60 };

    [Fact]
    public void At_the_start_of_the_turn_of_its_holder_it_goes_off_once()
    {
        FightSpell spell = With(Waits(5, FightEvent.TurnStart, Enemy, TriggerListener.Target, TriggerRole.Holder, TriggerRole.Same, times: 1), Strikes(10));
        var (fight, me, one, other) = Met(spell, (1, 0), (2, 0));
        fight.Cast(me, spell, one.Cell);
        fight.Raise(FightEvent.TurnStart, me);
        fight.Raise(FightEvent.TurnStart, other);
        Assert.Equal(100, one.Health);
        fight.Raise(FightEvent.TurnStart, one);
        fight.Raise(FightEvent.TurnStart, one);
        Assert.Equal((90, 0), (one.Health, one.Lasting.Count));
    }

    [Fact]
    public void Who_hits_the_holder_is_hit_back_and_that_goes_no_further()
    {
        FightSpell thorns = With(Waits(3, FightEvent.Damage, EffectTargets.InArea, TriggerListener.Target, TriggerRole.OutsideCaster, TriggerRole.Holder), Strikes(5));
        var (fight, me, one, _) = Met(thorns, (1, 0), (9, 0));
        fight.Cast(me, thorns, me.Cell);
        fight.Cast(me, thorns, one.Cell);                // both have it on
        FightSpell blow = Spell(Strikes(10) with { Targets = Enemy });
        fight.Cast(me, blow, one.Cell);
        Assert.Equal((85, 95), (one.Health, me.Health)); // hit, hit back, and hit back for that: no more
    }

    [Fact]
    public void A_blow_grows_or_is_nothing_by_what_was_waiting_for_it()
    {
        FightSpell stronger = With(Waits(0, FightEvent.Damage, EffectTargets.Caster, TriggerListener.Caster, TriggerRole.OutsideTarget, TriggerRole.Holder),
            Does(EffectAction.ChangeBonus, EffectTargets.Anybody, 50) with { Id = 61, Criterion = "IsActivatedByElement(1)" });
        FightSpell blow = Spell(Strikes(10) with { Targets = Enemy }), water = Spell(Does(EffectKind.WaterDamage, Enemy, 10));
        var (fight, me, one, _) = Met(stronger, (1, 0), (9, 0));
        fight.Cast(me, stronger, me.Cell);
        fight.Cast(me, water, one.Cell);
        Assert.Equal(90, one.Health);
        fight.Cast(me, blow, one.Cell);
        Assert.Equal(75, one.Health);

        FightSpell immune = With(Waits(1, FightEvent.Damage, Enemy, TriggerListener.Target, TriggerRole.Holder, TriggerRole.Holder),
            Does(EffectAction.ChangeValue, EffectTargets.Anybody, 0, -100, 0) with { Id = 62 });
        (fight, me, one, _) = Met(immune, (1, 0), (9, 0));
        fight.Cast(me, immune, one.Cell);
        fight.Cast(me, blow, one.Cell);
        Assert.Equal(100, one.Health);
    }

    [Fact]
    public void A_death_is_noticed_by_who_caused_it()
    {
        FightSpell feeds = With(Waits(5, FightEvent.Death, EffectTargets.Caster, TriggerListener.Caster, TriggerRole.Holder, TriggerRole.Holder),
            Does(EffectAction.ActionPointsGain, EffectTargets.Anybody, 3) with { Id = 63 });
        var (fight, me, one, _) = Met(feeds, (1, 0), (9, 0));
        fight.Cast(me, feeds, me.Cell);
        one.Hurt(95);
        fight.Cast(me, Spell(Strikes(10) with { Targets = Enemy }), one.Cell);
        Assert.False(one.Alive);
        Assert.Equal(6 - 2 - 2 + 3, me.ActionPoints);
    }

    [Fact]
    public void What_lasts_until_something_happens_goes_with_it()
    {
        SpellEffect until = Does(EffectAction.Nothing, EffectTargets.Caster) with
        {
            Id = 70, Turns = new PerLevel(1, 0), Listens = TriggerListener.Anybody, Triggers = [[], [], [FightEvent.AfterCast], [], [], [], []],
        };
        SpellEffect asks = Strikes(10) with { Targets = Enemy, Criterion = "HasEffectWithSpecificId(\"caster\", 70)" };
        FightSpell spell = Spell(until, asks);
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal((90, 0), (one.Health, me.Lasting.Count));
    }

    [Fact]
    public void Armour_goes_before_health()
    {
        FightSpell gives = Spell(Does(EffectAction.ArmorGift, Friend, 20)), blow = Spell(Strikes(15) with { Targets = EffectTargets.InArea });
        var (fight, me, _, _) = Met(gives, (1, 0), (9, 0), stat => stat == FighterStat.ArmorReceived ? 50 : 0);
        fight.Cast(me, gives, me.Cell);
        Assert.Equal(30, me.Armor);
        fight.Cast(me, blow, me.Cell);
        Assert.Equal((15, 100), (me.Armor, me.Health));
        fight.Cast(me, Spell(Strikes(5) with { Targets = EffectTargets.InArea, Marks = [(int)EffectMark.ThroughArmor] }), me.Cell);
        Assert.Equal((15, 95), (me.Armor, me.Health));
    }

    [Fact]
    public void A_critical_hit_does_its_own_effects()
    {
        FightSpell spell = Spell(Strikes(10) with { Targets = Enemy }) with { CriticalEffects = [Strikes(20) with { Targets = Enemy, Critical = true }] };
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0), stat => stat switch
        {
            FighterStat.CriticalHit => 100, FighterStat.CriticalMastery => 50, FighterStat.NonCriticalMastery => 500, _ => 0,
        });
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(70, one.Health);
    }

    [Fact]
    public void Half_the_points_are_lost_when_wills_are_even()
    {
        FightSpell spell = Spell(Does(EffectAction.ActionPointsLoss, Enemy, 4));
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(4, one.ActionPoints);
    }

    [Fact]
    public void A_group_takes_its_level_from_what_somebody_has()
    {
        SpellEffect blow = Does(EffectKind.FireDamage, EffectTargets.Anybody) with { Id = 80, Values = [new PerLevel(0, 0.5f)] };
        SpellEffect byHealth = Does(EffectAction.GroupByHealth, Enemy, 0, 0, 1, 0, 1, 0, 1, 0, 0, 1, 4) with { Id = 50 }; // of the health it lacks
        FightSpell spell = Spell(byHealth) with { Inside = effect => effect.Id == 50 ? [blow] : [] };
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        one.Hurt(40);
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(60 - 20, one.Health);
    }

    [Theory]
    [InlineData("cost = if (GetX() == 1) then (3) else if (GetX() == 2) then (2) else (1); GetY() >= cost", 1, 3, true)]
    [InlineData("cost = if (GetX() == 1) then (3) else if (GetX() == 2) then (2) else (1); GetY() >= cost", 1, 2, false)]
    [InlineData("cost = if (GetX() == 1) then (3) else if (GetX() == 2) then (2) else (1); GetY() >= cost", 2, 2, true)]
    [InlineData("cost = if (GetX() == 1) then (3) else if (GetX() == 2) then (2) else (1); GetY() >= cost", 7, 0, false)]
    public void A_condition_may_name_what_it_needs(string condition, int x, int y, bool holds) =>
        Assert.Equal(holds, Criterion.Holds(condition, (name, _) => name == "getx" ? x : name == "gety" ? y : 0));

    [Fact]
    public void Some_spells_go_on_oneself_and_some_farther_with_range()
    {
        FightSpell spell = Spell(Strikes(1)) with { MinRange = 1, MaxRange = 3, OnFreeCellOnly = false };
        var (fight, me, _, _) = Met(spell, (1, 0), (9, 0), stat => stat == FighterStat.Range ? 2 : 0);
        bool Can(FightSpell what, int x) => fight.CanCast(me, what, me.Cell, new Cell(x, 0, 0));
        Assert.False(Can(spell, 0));
        Assert.True(Can(spell with { OnItself = true }, 0));
        Assert.False(Can(spell, 4));
        Assert.True(Can(spell with { RangeCanGrow = true }, 5));
        Assert.False(Can(spell with { RangeCanGrow = true }, 6));
        Assert.True(Can(spell, 1));
        Assert.False(Can(spell with { OnFreeCellOnly = true }, 1));
    }

    [Fact]
    public void A_spell_may_cost_something_else_while_a_condition_holds()
    {
        FightSpell spell = Spell(Strikes(1) with { Targets = Enemy });
        spell = spell with { Others = [("GetCharac(\"MP\", \"caster\") >= 2", spell with { Cost = 0, MovementCost = 2 })] };
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal((6, 1), (me.ActionPoints, me.MovementPoints));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal((4, 1), (me.ActionPoints, me.MovementPoints));
    }

    [Fact]
    public void Who_is_called_plays_next_and_goes_with_who_called()
    {
        var called = new Challenger(0, ActorKind.Monster, 77, 5, default) { Health = 30, ActionPoints = 6, MovementPoints = 3, Properties = [FightProperty.UsesSummonerMastery] };
        FightSpell spell = Spell(Does(EffectAction.Summon, EffectTargets.InArea, 77, -2) with { Id = 64 }) with { SummonOf = (kind, level) => kind == 77 && level == 10 ? called : null };
        var (fight, me, one, other) = Met(spell, (3, 0), (4, 0), stat => stat == FighterStat.ElementalMastery ? 40 : 0);
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(3, fight.Fighters.Count);           // somebody is there
        fight.Cast(me, spell, new Cell(2, 0, 0));
        Fighter summon = fight.Fighters[3];
        Assert.Equal((me, me.Team, 30, 40), (summon.Summoner, summon.Team, summon.Health, summon.Stat(FighterStat.ElementalMastery)));
        Assert.True(summon.Id < 0 && fight.Fighters.Count(each => each.Id == summon.Id) == 1);
        fight.Cast(one, Spell(Does(EffectAction.Kill, EffectTargets.InArea)), me.Cell);
        Assert.False(summon.Alive);
        Assert.True(fight.Over);
    }

    [Fact]
    public void Health_can_be_set_have_more_room_or_stop_at_the_least()
    {
        var (fight, me, one, _) = Met(Spell(), (1, 0), (9, 0));
        me.ActionPoints = 40;
        fight.Cast(me, Spell(Does(EffectAction.SetHealth, Enemy, 40, 0)), one.Cell);
        Assert.Equal((40, 100), (one.Health, one.MostHealth));
        fight.Cast(me, Spell(Does(EffectAction.SetHealth, Enemy, 50, 0, 1)), one.Cell);
        Assert.Equal((50, 100), (one.Health, one.MostHealth));
        fight.Cast(me, Spell(Does(EffectAction.SetHealth, Enemy, 30, 1)), one.Cell);
        Assert.Equal((30, 30), (one.Health, one.MostHealth));
        fight.Cast(me, Spell(Does(EffectAction.HealthBoost, Enemy, 20, 1, 0) with { Turns = new PerLevel(1, 0) }), one.Cell);
        Assert.Equal((50, 50), (one.Health, one.MostHealth));
        fight.NewRound();
        fight.NewRound();
        fight.Age(one, starting: true);
        Assert.Equal((30, 30, 20), (one.Health, one.MostHealth, one.HealthBeyond));
        fight.Cast(me, Spell(Does(EffectAction.SetHealth, Enemy, 30, 0)), one.Cell);
        fight.Cast(me, Spell(Does(EffectAction.LeastHealth, Enemy, 1) with { Turns = new PerLevel(3, 0) }), one.Cell);
        fight.Cast(me, Spell(Strikes(500)), one.Cell);
        Assert.Equal(1, one.Health);
        fight.Cast(me, Spell(Does(EffectAction.Kill, Enemy)), one.Cell);
        Assert.False(one.Alive);
    }

    [Fact]
    public void A_blow_may_fall_on_somebody_else_and_a_spell_may_cast_another()
    {
        SpellEffect shield = Does(EffectAction.Redirect, EffectTargets.InArea, 50) with
        {
            Triggers = [[], [.. FightEvent.Of(Strikes(1), false, false)], [], [], [], [], []], Turns = new PerLevel(3, 0),
        };
        var (fight, me, one, other) = Met(Spell(), (1, 0), (2, 0));
        me.ActionPoints = other.ActionPoints = 40;
        FightSpell blow = Spell(Strikes(20)) with { Id = 7 };
        fight.Cast(other, Spell(shield), one.Cell);
        fight.Cast(me, blow, one.Cell);
        Assert.Equal((100, 90), (one.Health, other.Health));
        FightSpell opens = Spell(Does(EffectAction.CastSpell, Enemy, 7)) with { SpellOf = (id, _) => id == 7 ? blow : null };
        int before = me.ActionPoints;
        fight.Cast(me, opens, other.Cell);
        Assert.Equal((70, before - 4), (other.Health, me.ActionPoints));
    }

    [Fact]
    public void What_is_far_or_on_the_other_side_counts()
    {
        SpellEffect inner = Strikes(0) with { Id = 3, Values = [new PerLevel(0, 5)] };
        FightSpell far = Spell(Does(EffectAction.GroupByDistance, Enemy, 2)) with { Inside = _ => [inner] };
        var (fight, me, one, other) = Met(far, (3, 0), (9, 0));
        me.ActionPoints = 40;
        fight.Cast(me, far, one.Cell);
        Assert.Equal(70, one.Health);                    // three cells, two levels for each, five for each level
        SpellEffect jump = Does(EffectAction.TeleportCaster, EffectTargets.InArea);
        fight.Cast(me, Spell(Does(EffectAction.GroupInSymmetry, EffectTargets.InArea, 1)) with { Inside = _ => [jump] }, one.Cell);
        Assert.Equal((6, 0), (me.Cell.X, me.Cell.Y));
    }

    [Fact]
    public void Some_of_those_called_never_have_a_turn_and_the_client_is_told()
    {
        var called = new Challenger(0, ActorKind.Monster, 77, 5, default) { Health = 30, Properties = [FightProperty.HasNoTurns] };
        FightSpell calls = Spell(Does(EffectAction.Summon, EffectTargets.InArea, 77, -2)) with { SummonOf = (_, _) => called };
        var (fight, me, _, _) = Met(calls, (3, 0), (4, 0));
        fight.Cast(me, calls, new Cell(2, 0, 0));
        Assert.Equal(4, fight.Fighters.Count);
        Assert.DoesNotContain(fight.Fighters[3], fight.Order);
        fight.Cast(me, Spell(Does(EffectAction.Summon, EffectTargets.InArea, 77, -2)) with { SummonOf = (_, _) => called with { Properties = [] } }, new Cell(1, 0, 0));
        Assert.Contains(fight.Fighters[4], fight.Order);
        byte[] sheet = new SummonSheet(-9, 77, 5, 30, 1, 3, 0, 1, [114, 1]).Pack();
        Assert.Equal([0, 2, 114, 1, 1, 1], sheet[^20..^14]);
    }

    [Fact]
    public void An_effect_may_look_for_the_summons_of_who_casts_it()
    {
        var called = new Challenger(0, ActorKind.Monster, 77, 5, default) { Health = 30, ActionPoints = 6 };
        FightSpell calls = Spell(Does(EffectAction.Summon, EffectTargets.InArea, 77, -2)) with { SummonOf = (_, _) => called };
        var (fight, me, one, other) = Met(calls, (3, 0), (4, 0));
        me.ActionPoints = one.ActionPoints = 20;
        fight.Cast(me, calls, new Cell(2, 0, 0));
        fight.Cast(one, calls, new Cell(5, 0, 0));
        (Fighter mine, Fighter theirs) = (fight.Fighters[3], fight.Fighters[4]);
        fight.Cast(me, Spell(Strikes(1) with { Targets = EffectTargets.Summoned }), one.Cell);
        Assert.Equal((29, 29, 100), (mine.Health, theirs.Health, one.Health));
        fight.Cast(me, Spell(Strikes(1) with { Targets = EffectTargets.NotSummoned | EffectTargets.Enemies }), one.Cell);
        Assert.Equal((29, 29, 99, 99), (mine.Health, theirs.Health, one.Health, other.Health));
        fight.Cast(mine, Spell(Strikes(1) with { Targets = EffectTargets.Summoner }), one.Cell);
        fight.Cast(me, Spell(Does(EffectAction.Kill, EffectTargets.OwnSummon)), one.Cell);
        Assert.Equal((99, false, true), (me.Health, mine.Alive, theirs.Alive));
    }

    /// <summary>The Sinistro of the Xelor: it takes its health from who calls it.</summary>
    [Fact]
    public void A_summon_of_the_client_gets_its_share_of_health()
    {
        if (MapTests.Client is not { } client)
            return;
        const int xelor = 5, sinistro = 777;
        FightSpell calls = new FightSpells(new SpellBook(client), Monster.All(client)).OfBreed(xelor, 33).Single(spell => spell.Id == sinistro);
        var (fight, me, _, _) = Met(calls, (5, 0), (9, 0));
        fight.Cast(me, calls, new Cell(2, 0, 0));
        Fighter summon = fight.Fighters[3];
        Assert.InRange(summon.Health, 2, 99);
        Assert.Equal(summon.MostHealth, summon.Health);
        Assert.DoesNotContain(summon, fight.Order);
    }

    /// <summary>The Turret of the Foggernaut: a hit would do for it without its share of the health of who puts it.</summary>
    [Fact]
    public void A_turret_of_the_client_stands_on_a_share_of_the_health_of_its_owner()
    {
        if (MapTests.Client is not { } client)
            return;
        const int turret = 7700;
        var book = new SpellBook(client);
        FightSpell calls = new FightSpells(book, Monster.All(client)).Of(book.Spell(turret)!, 200);
        var (fight, me, _, _) = Met(calls, (5, 0), (9, 0));
        me.SetHealth(10_000, true);
        Assert.True(fight.Cast(me, calls, new Cell(2, 0, 0)));
        Assert.Equal(1 + 3_000, fight.Fighters[3].MostHealth);
    }

    /// <summary>
    /// The Turret shoots when the turn of its Foggernaut ends, by the element of the last spell. The shot is a spell cast by an effect, and
    /// its blow is far inside of it: it has to be played whole.
    /// </summary>
    [Fact]
    public void A_turret_shoots_at_whoever_is_beside_it_when_the_turn_ends()
    {
        if (MapTests.Client is not { } client)
            return;
        const int foggernaut = 16, turret = 7700, pummel = 6912;
        var book = new SpellBook(client);
        var spells = new FightSpells(book, Monster.All(client));
        FightSpell calls = spells.Of(book.Spell(turret)!, 200), last = spells.Of(book.Spell(pummel)!, 200) with { MinRange = 0, MaxRange = 9, InLineOnly = false };
        var (fight, me, one, _) = Met(calls, (3, 0), (9, 0));
        (me.ActionPoints, me.WakfuPoints) = (30, 20);
        me.SetHealth(10_000, true);
        one.SetHealth(10_000, true);
        foreach (var (state, level) in Breed.All(client)[foggernaut].States)
            new SpellRun(fight, spells.Being(state, level)).Stand(me);
        Assert.True(fight.Cast(me, calls, new Cell(2, 1, 0)));
        Assert.True(fight.Cast(me, last, one.Cell));
        int before = one.Health;
        fight.Raise(FightEvent.TurnEnding, me);
        Assert.True(one.Health < before);
    }

    /// <summary>The Staff of the Feca is a shield that makes its bearer hurt 40% more from its next turn on, at close quarters: within two cells.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void The_staff_shield_of_the_feca_makes_an_ally_stronger_at_close_quarters(int distance, bool more)
    {
        if (MapTests.Client is not { } client)
            return;
        const int feca = 1, staff = 6981;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        FightSpell shield = spells.OfBreed(feca, 200).Single(spell => spell.Id == staff) with { MinRange = 0, MaxRange = 9, InLineOnly = false };
        FightSpell hit = Spell(Does(EffectKind.FireDamage, Enemy, 100)) with { Cost = 1, Id = 7, Uid = 7 };
        var (fight, me, ally, enemy) = TacticsTests.Party(shield, hit);
        enemy.SetHealth(10_000, true);
        (ally.Cell, enemy.Cell) = (new Cell(0, 2, 0), new Cell(distance, 2, 0));
        int Hurt()
        {
            int before = enemy.Health;
            new SpellRun(fight, hit).Go(ally, enemy.Cell);
            return before - enemy.Health;
        }

        int bare = Hurt();
        Assert.True(fight.Cast(me, shield, ally.Cell));
        fight.Age(ally, starting: true);
        fight.Raise(FightEvent.TurnStart, ally);
        Assert.Equal(more ? bare * 14 / 10 : bare, Hurt());
    }

    /// <summary>The Hand of the Xelor takes up to four action points, and gives back those it has taken when it kills.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void The_hand_of_the_xelor_gives_its_cost_back_when_it_kills(int points)
    {
        if (MapTests.Client is not { } client)
            return;
        const int xelor = 5, handId = 754;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        FightSpell hand = spells.OfBreed(xelor, 200).Single(spell => spell.Id == handId) with { MinRange = 0, MaxRange = 19, InLineOnly = false, NeedsSight = false };
        foreach (bool kills in new[] { true, false })
        {
            var here = new Place(1, 0, 0, 0);
            var player = new Challenger(1, ActorKind.Player, xelor, 200, here) { Health = 1000, ActionPoints = 12, MovementPoints = 3, WakfuPoints = 6, Spells = [hand] };
            var foe = new Challenger(-1, ActorKind.Monster, 17, 10, here) { Health = 100, ActionPoints = 6, MovementPoints = 3 };
            var fight = new Fight(1, new Arena(here, null), [player], [foe, foe with { Id = -2 }], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
            var (me, one) = (fight.Fighters[0], fight.Fighters[1]);
            (me.Cell, one.Cell, fight.Fighters[2].Cell) = (new Cell(0, 0, 0), new Cell(3, 0, 0), new Cell(9, 9, 0));
            foreach (var (state, level) in Breed.All(client)[xelor].States)
                new SpellRun(fight, spells.Being(state, level)).Stand(me);
            fight.Raise(FightEvent.TurnStart, me);
            me.ActionPoints = points;
            one.SetHealth(kills ? 1 : 10_000, true);
            Assert.True(fight.Cast(me, hand, one.Cell));
            Assert.Equal(!kills, one.Alive);
            Assert.Equal(kills ? points : Math.Max(0, points - 4), me.ActionPoints);
        }
    }

    /// <summary>The spells of a Huppermage go on its breeze, of which it has 75 for each wakfu point there is room for, and 50 more.</summary>
    [Fact]
    public void The_spells_of_the_huppermage_take_of_its_breeze()
    {
        if (MapTests.Client is not { } client)
            return;
        const int huppermage = 19, lightArrow = 5594, itsBreeze = 200;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        FightSpell arrow = spells.OfBreed(huppermage, 200).Single(spell => spell.Id == lightArrow) with { MinRange = 0, MaxRange = 19, InLineOnly = false, NeedsSight = false, PerTurn = 0, PerTarget = 0, Cooldown = 0 };
        Assert.Equal(-itsBreeze, arrow.Breeze);
        var (fight, me, one, _) = Met(arrow, (3, 0), (9, 9));
        one.SetHealth(100_000, true);
        me.ActionPoints = 50;
        int most = 50 + 75 * me.MostWakfuPoints;
        new SpellRun(fight, Spell(Does(EffectAction.BreezeGain, EffectTargets.Caster, 5000))).Go(me, me.Cell);
        Assert.Equal((most, most), me.Gauge(FighterStat.QuadramentalBreeze));
        Assert.True(fight.Cast(me, arrow, one.Cell));
        Assert.Equal(most - itsBreeze, me.Stat(FighterStat.QuadramentalBreeze));
        me.SetStat(FighterStat.QuadramentalBreeze, itsBreeze - 1);
        Assert.False(fight.Cast(me, arrow, one.Cell));
        me.SetStat(FighterStat.BreezeSpent, -10);               // a tenth less
        Assert.True(fight.Cast(me, arrow, one.Cell));
        Assert.Equal(itsBreeze - 1 - 180, me.Stat(FighterStat.QuadramentalBreeze));
    }

    /// <summary>The Devotion of the Xelor: three action points more in its next turn, and only in that one.</summary>
    [Fact]
    public void Points_that_come_for_a_turn_go_with_it()
    {
        if (MapTests.Client is not { } client)
            return;
        const int xelor = 5, devotion = 2839;
        FightSpell gives = new FightSpells(new SpellBook(client)).OfBreed(xelor, 33).Single(spell => spell.Id == devotion);
        var (fight, me, _, _) = Met(gives, (5, 0), (9, 0));
        fight.Cast(me, gives, me.Cell);
        Assert.Equal(6, me.ActionPoints);
        fight.Age(me, starting: false);
        me.Rest();
        fight.Age(me, starting: true);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Equal((9, 9), (me.ActionPoints, me.MostActionPoints));
        fight.Age(me, starting: false);
        Assert.Equal((6, 6), (me.ActionPoints, me.MostActionPoints));
        Assert.Empty(me.Lasting);
    }

    /// <summary>Nothing of the client's own spells may break a fight, however they get mixed.</summary>
    [Fact]
    public void All_the_spells_of_a_breed_go_on_together_for_many_turns()
    {
        if (MapTests.Client is not { } client)
            return;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        int waited = 0;
        foreach (Breed breed in Breed.All(client).Values)
        {
            IReadOnlyList<FightSpell> known = [.. spells.OfBreed(breed.Id, 50).Select(spell => spell with { Cost = 0, WakfuCost = 0, MovementCost = 0, MinRange = 0, MaxRange = 20, InLineOnly = false, PerTurn = 0, PerTarget = 0, Cooldown = 0 })];
            var lots = new Random(breed.Id);
            var (fight, me, one, other) = Met(known[0], (2, 0), (3, 1), stat => stat == FighterStat.CriticalHit ? 30 : 0);
            foreach (int turn in Enumerable.Range(0, 60))
            {
                Fighter who = fight.Fighters[turn % 3];
                fight.Age(who, starting: true);
                fight.Raise(FightEvent.TurnStart, who);
                foreach (int _ in Enumerable.Range(0, 4))
                {
                    foreach (Fighter each in fight.Fighters)
                        each.Heal(1000);
                    Fighter at = fight.Fighters[lots.Next(3)];
                    fight.Cast(who, known[lots.Next(known.Count)], lots.Next(4) == 0 ? new Cell(lots.Next(-4, 5), lots.Next(-4, 5), 0) : at.Cell);
                    waited = Math.Max(waited, fight.Fighters.Sum(each => each.Lasting.Count(what => what.Waits)));
                }

                fight.Raise(FightEvent.TurnEnd, who);
                fight.Age(who, starting: false);
                Assert.All(fight.Fighters, each => Assert.True(each.Lasting.Count < 400 && each.Health <= each.MostHealth && each.Armor >= 0));
            }
        }

        Assert.True(waited > 3);
    }
}
