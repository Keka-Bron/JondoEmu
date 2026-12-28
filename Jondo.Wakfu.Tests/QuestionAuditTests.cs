using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What the client's own classes answer to the questions of the conditions, where the server said something else.</summary>
public sealed class QuestionAuditTests
{
    private static void Is(Fighter who, int state, int level = 1, Fighter? by = null) =>
        who.Lasting.Add(new Lasting(who.Lasting.Count + 900, Does(EffectAction.PutState, Enemy, state), by ?? who, who, -1) { State = new SpellState(state, 200), Level = level });

    private static void Leave(Fight fight, Fighter who, int id, Cell cell, string kind = "GLYPH") =>
        new SpellRun(fight, Spell(Does(EffectAction.LeaveOnGround, EffectTargets.InArea, id)) with { AreaOf = _ => new GroundArea(id, kind) { Shape = AreaShape.Point, Times = -1 } }).Go(who, cell);

    private static double Ask(Fight fight, Fighter caster, Fighter? target, string name, params object[] given) =>
        new FightQuestions(fight, caster, target, target?.Cell ?? new Cell(2, 0, 0), Spell(), 1)
            .Answer(name, [.. given.Select(each => each is string text ? new CriterionValue(0, text) : new CriterionValue(Convert.ToDouble(each), null))]);

    /// <summary>All that joins is alike and goes from right to left; the marks of the client's own lines are parentheses.</summary>
    [Theory]
    [InlineData("Yes() and No() or Yes()", true)]
    [InlineData("No() and No() or Yes()", false)]
    [InlineData("No() and (Yes() or Yes()) or Yes()", false)]
    [InlineData("(No() and No()) or Yes()", true)]
    [InlineData("#No() and Yes()# or Yes()", true)]
    [InlineData("not #(No() or Yes())#", false)]
    [InlineData("(10 - 2 - 3) == 11", true)]
    [InlineData("not No() = 1", true)]
    [InlineData("@(\"event.over\") Yes() @", true)]
    public void Conditions_are_read_as_the_client_reads_them(string condition, bool holds) =>
        Assert.Equal(holds, Criterion.Holds(condition, (name, _) => name == "yes" ? 1 : 0));

    /// <summary>Each rune that is missing counts one less, so the four together say how many there are.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 15)]
    [InlineData(2, 30)]
    [InlineData(3, 45)]
    [InlineData(4, 60)]
    public void The_runic_profusion_of_a_Huppermage_goes_by_its_runes(int runes, int level)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int profusion = 5586, breeze = 4126, firstRune = 4064;
        var (fight, me, _, _) = Party();
        for (int rune = 0; rune < runes; rune++)
            Is(me, firstRune + rune);
        FightSpell passive = new FightSpells(new SpellBook(folder), Monster.All(folder)).Of([profusion], 100).Single();
        Assert.True(passive.IsPassive);
        new SpellRun(fight, passive).Stand(me);
        fight.Raise(FightEvent.TurnEnding, me);
        Assert.Equal(level, me.InState(breeze)?.Level ?? 0);
    }

    [Fact]
    public void Who_is_counted_around_somebody_is_with_the_caster_or_against_it()
    {
        var (fight, me, ally, enemy) = Party();
        ally.Cell = new Cell(2, 0, 0);                   // beside the enemy, at 3,0; the caster is at 0,0
        Assert.Equal(1, Ask(fight, me, enemy, "getalliescountinrange", 1, 1, "target"));
        Assert.Equal(1, Ask(fight, me, enemy, "getennemycountinrange", 1, "target"));
        Assert.Equal(0, Ask(fight, me, enemy, "getennemycountinrange", 1, 1, "target"));
        Assert.Equal(0, Ask(fight, me, enemy, "getennemycountinrange", 1));                 // nobody is named: around the caster
        Assert.Equal(2, Ask(fight, me, enemy, "getalliescountinrange", -1));                // itself too
        Assert.Equal(2, Ask(fight, me, enemy, "getalliescountinrange", 0, "target"));       // from zero down, all of them
        ally.Cell = new Cell(2, 1, 0);
        Assert.Equal((1d, 0d), (Ask(fight, me, enemy, "getalliescountinrange", 1, 2, "target"), Ask(fight, me, enemy, "getalliescountinrange", 1, 2, "target", 1)));
    }

    [Fact]
    public void States_are_counted_by_their_level_and_by_the_side_that_has_put_them()
    {
        var (fight, me, ally, enemy) = Party();
        Is(enemy, 7, 2, by: me);
        Is(ally, 7, 3, by: enemy);
        Leave(fight, me, 12, new Cell(1, 0, 0));
        Is(fight.Zones.Single().Body, 7, 3, by: ally);
        Assert.Equal(3, Ask(fight, me, enemy, "getstatecountinrange", -1, "caster", 7));    // what lies on the ground as well
        Assert.Equal(2, Ask(fight, me, enemy, "getstatecountinrange", -1, "caster", 7, 3));
        Assert.Equal(1, Ask(fight, me, enemy, "getstatecountinrange", -1, "caster", 7, "caster"));
        Assert.Equal(2, Ask(fight, me, enemy, "getownteamstatecountinrange", -1, "caster", 7));
        Assert.Equal((3d, -1d), (Ask(fight, me, enemy, "getstatemaxlevelcountinrange", -1, -1, "caster", 7), Ask(fight, me, enemy, "getstatemaxlevelcountinrange", -1, -1, "caster", 8)));
        Assert.Equal((-1d, 2d), (Ask(fight, me, enemy, "getstatelevel", 7), Ask(fight, me, enemy, "getstatelevel", 7, "target")));
    }

    [Fact]
    public void With_nobody_named_most_questions_are_about_the_caster()
    {
        var (fight, me, _, enemy) = Party();
        (enemy.Who, enemy.Direction, me.Direction) = (enemy.Who with { Female = true, Level = 90 }, 5, 3);
        Is(enemy, 7);
        Assert.Equal((0d, 3d, 0d), (Ask(fight, me, enemy, "getx"), Ask(fight, me, enemy, "getcharacterdirection"), Ask(fight, me, enemy, "iscarried")));
        Assert.Equal((1d, 0d), (Ask(fight, me, enemy, "issex", "male"), Ask(fight, me, enemy, "issex", "male", "target")));
        Assert.Equal((10d, 90d), (Ask(fight, me, enemy, "getlevel"), Ask(fight, me, enemy, "getlevel", "target")));
        Assert.Equal(1, Ask(fight, me, enemy, "isplayer"));                                  // but this one is about the target
        Assert.Equal(1, Ask(fight, me, enemy, "isbreedid", "target", 40, 1));
        Assert.Equal(-1, Ask(fight, me, null, "getcharac", "ap", "target"));
        Assert.Equal(-1, Ask(fight, me, null, "getphysicalradius", "target"));
    }

    /// <summary>One ahead of the target is towards the caster, whichever way that is.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 0)]
    [InlineData(3, 3)]
    [InlineData(3, -3)]
    public void A_cell_beside_the_target_goes_by_where_the_caster_is(int x, int y)
    {
        var (fight, me, ally, enemy) = Party();
        me.Cell = new Cell(x, y, 0);
        Assert.Equal((1d, 1d), (Ask(fight, me, enemy, "isfreecell", "target", 1, 0), Ask(fight, me, enemy, "isfreecell", "target", -1, 0)));
        ally.Cell = new Cell(3 + Math.Sign(3 - x), -Math.Sign(y), 0);                        // behind the target
        Assert.Equal((1d, 0d), (Ask(fight, me, enemy, "isfreecell", "target", 1, 0), Ask(fight, me, enemy, "isfreecell", "target", -1, 0)));
    }

    [Fact]
    public void An_area_effect_asks_by_where_each_of_its_targets_is()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(3, 2, 0);
        var ask = new FightQuestions(fight, me, enemy, new Cell(3, 0, 0), Spell(), 1);        // aimed in line, and it reaches one who is not
        Assert.Equal((0d, 0d), (ask.Answer("isinalignment", []), ask.Answer("isindiagonal", [])));
        me.Cell = new Cell(1, 0, 0);
        Assert.Equal(1, ask.Answer("isindiagonal", []));
    }

    [Fact]
    public void What_a_summon_has_is_of_its_player_too()
    {
        var (fight, me, ally, enemy) = Party();
        Challenger cub = ally.Who with { Id = 0, Breed = 23 };
        SpellEffect call = Does(EffectAction.Summon, EffectTargets.InArea);
        Fighter one = fight.Summon(me, call, cub, new Cell(1, 0, 0), me.Team, null)!, other = fight.Summon(one, call, cub, new Cell(1, 1, 0), me.Team, null)!;
        Assert.Equal((1d, 1d, 0d), (Ask(fight, me, one, "isownsummon"), Ask(fight, me, other, "isownsummon", 23), Ask(fight, enemy, one, "isownsummon")));
        Assert.Equal((1d, 0d), (Ask(fight, one, other, "isownsummon", "target"), Ask(fight, one, me, "isownsummon")));
        Leave(fight, me, 12, new Cell(2, 0, 0));
        Assert.Equal((1d, 0d), (Ask(fight, one, null, "cellcontainsspecificeffectarea", 12, 1), Ask(fight, enemy, null, "cellcontainsspecificeffectarea", 12, 1)));
        Assert.Equal((1d, 1d, 0d), (Ask(fight, one, null, "isownspecificarea", 12), Ask(fight, enemy, null, "isspecificarea", 12), Ask(fight, enemy, null, "isownarea")));
        Assert.Equal((1d, 0d), (Ask(fight, me, null, "istargetcellfree"), Ask(fight, me, null, "istargetcellfree", 1)));    // clean of all when it is said
    }

    /// <summary>A bomb is asked about by its kind, and those of somebody are counted.</summary>
    [Fact]
    public void Bombs_and_portals_are_known()
    {
        var (fight, me, ally, enemy) = Party();
        Leave(fight, me, 12, new Cell(2, 0, 0), "BOMB");
        Leave(fight, ally, 13, new Cell(1, 1, 0), "GATE");
        Assert.Equal((1d, 1d, 1d, 0d), (Ask(fight, me, null, "isbomb"), Ask(fight, me, null, "isownbomb"), Ask(fight, enemy, null, "isbomb"), Ask(fight, enemy, null, "isownbomb")));
        Assert.Equal((1d, 0d), (Ask(fight, me, null, "nbbombs"), Ask(fight, enemy, null, "nbbombs", "caster")));
        Assert.Equal((1d, 0d), (Ask(fight, me, null, "nbgates", "caster", "forteam"), Ask(fight, me, null, "nbgates", "caster", "forowner")));
        Assert.Equal((1d, 0d), (Ask(fight, me, null, "nbareaswithbaseid", 12, "caster"), Ask(fight, enemy, null, "nbareaswithbaseid", 12, "caster")));
    }

    /// <summary>What goes by the element looks at the spell that is cast, though it is not a blow that has happened.</summary>
    [Theory]
    [InlineData(Element.Fire, 5)]
    [InlineData(Element.Water, 0)]
    public void The_element_is_that_of_the_spell_being_cast(Element element, int armour)
    {
        var (fight, me, _, enemy) = Party();
        SpellEffect gives = Does(EffectAction.ArmorGain, EffectTargets.Caster, 5) with
        {
            Id = 70, Turns = new PerLevel(-1, 0), Times = new PerLevel(1, 0), Listens = TriggerListener.Caster, HitsWhenSetOff = TriggerRole.Holder, CastsWhenSetOff = TriggerRole.Holder,
            Criterion = "IsActivatedByElement(1)", Triggers = [[], [], [], [79], [], [], []],
        };
        new SpellRun(fight, Spell(gives)).Stand(me);
        fight.Cast(me, Spell(Does(EffectAction.MovementPointsLoss, Enemy, 2) with { Marks = [(int)EffectMark.IgnoresWillpower] }) with { Element = element, MaxRange = 9 }, enemy.Cell);
        Assert.Equal(armour, me.Armor);
    }

    /// <summary>What a passive spell does is indirect, and what strikes from beside is from close by, though no mark says so.</summary>
    [Theory]
    [InlineData(true, "IsTriggeredByIndirectEffect() and GetTriggeringContainerType() == 25", 5)]
    [InlineData(false, "IsTriggeredByIndirectEffect()", 0)]
    [InlineData(false, "GetTriggeringContainerType() == 11 and IsTriggeredByMeleeEffect() and not IsTriggeredByZoneEffect()", 5)]
    public void A_blow_says_where_it_comes_from(bool passive, string condition, int armour)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(1, 0, 0);
        SpellEffect gives = Does(EffectAction.ArmorGain, EffectTargets.Caster, 5) with
        {
            Id = 70, Turns = new PerLevel(-1, 0), Times = new PerLevel(1, 0), Listens = TriggerListener.Caster, HitsWhenSetOff = TriggerRole.Holder, CastsWhenSetOff = TriggerRole.Holder,
            Criterion = condition, Triggers = [[], [], [], [FightEvent.Damage], [], [], []],
        };
        new SpellRun(fight, Spell(gives)).Stand(me);
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, Enemy, 5)) with { IsPassive = passive }).Go(me, enemy.Cell);
        Assert.Equal(armour, me.Armor);
    }
}
