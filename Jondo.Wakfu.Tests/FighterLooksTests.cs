using System.Reflection;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>The client changes how somebody looks by the rows it is told of, and by nothing else: each one has to be told, and to be taken away when it is over.</summary>
public sealed class FighterLooksTests
{
    private const int DragonFormSpell = 7349, DragonForm = 7123, OfHim = 326546, OfHer = 326547;

    private static (Fight Fight, Fighter Me, Fighter Foe, List<IToClient> Told) Heard(bool female = false)
    {
        List<IToClient> told = [];
        Challenger Who(long id, int x) => new(id, ActorKind.Player, 2, 200, new Place(1, x, 0, 0))
            { Health = 100_000, ActionPoints = 6, MovementPoints = 5, WakfuPoints = 6, Female = female };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, 0), Who(2, 1)], [Who(3, 5)], new HandClock(), _ => Task.CompletedTask)
            { Lots = new Random(1), Overheard = told.Add };
        (fight.Fighters[0].Cell, fight.Fighters[1].Cell, fight.Fighters[2].Cell) = (new Cell(0, 0, 0), new Cell(0, 5, 0), new Cell(1, 0, 0));
        return (fight, fight.Fighters[0], fight.Fighters[2], told);
    }

    private static int PutOn(IEnumerable<IToClient> told, int row) => told.OfType<EffectApplication>().Count(each => each.Effect.EffectUid == row);
    private static int Done(IEnumerable<IToClient> told, int row) => told.OfType<EffectExecution>().Count(each => each.EffectUid == row);
    private static int TakenAway(IEnumerable<IToClient> told, int row) => told.OfType<EffectRemoval>().Count(each => each.Effect.EffectUid == row);

    /// <summary>Its two rows say that they look in some cells and have none to look in: they are for whoever is in the state.</summary>
    [Theory]
    [InlineData(false, OfHim, OfHer)]
    [InlineData(true, OfHer, OfHim)]
    public void An_Osamodas_in_Dragon_Form_looks_like_a_dragon_until_it_leaves_it(bool female, int own, int other)
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        FightSpell cast = new FightSpells(book).Of(book.Spell(DragonFormSpell)!, 200);
        var (fight, me, _, told) = Heard(female);
        new SpellRun(fight, cast).Go(me, me.Cell);
        Assert.NotNull(me.InState(DragonForm));
        Assert.Equal((1, 1, 0), (PutOn(told, own), Done(told, own), PutOn(told, other)));
        Assert.Equal(0, TakenAway(told, own));
        new SpellRun(fight, cast).Go(me, me.Cell);           // the same spell leaves it
        Assert.Null(me.InState(DragonForm));
        Assert.Equal((1, 1), (PutOn(told, own), TakenAway(told, own)));
    }

    [Fact]
    public void Who_falls_in_Dragon_Form_gets_its_own_look_back()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, _, told) = Heard();
        new SpellRun(fight, new FightSpells(new SpellBook(folder)).Being(DragonForm, 1)).Go(me, me.Cell);
        fight.Kill(me, me, Does(EffectAction.KnockOut, EffectTargets.Caster));
        Assert.Equal((1, 1), (PutOn(told, OfHim), TakenAway(told, OfHim)));
    }

    /// <summary>Whoever comes to watch, or comes back, has all of it from the sheet of the fight.</summary>
    [Fact]
    public void Who_comes_later_sees_the_dragon_too()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, _, _) = Heard();
        FieldInfo phase = typeof(Fight).GetField("_phase", BindingFlags.Instance | BindingFlags.NonPublic)!;
        phase.SetValue(fight, Enum.Parse(phase.FieldType, "Going"));
        new SpellRun(fight, new FightSpells(new SpellBook(folder)).Being(DragonForm, 1)).Go(me, me.Cell);
        Assert.Contains(OfHim, fight.Creation().Members.Single(each => each.Id == me.Id).Effects.Select(each => (int)each.EffectUid));
    }

    /// <summary>
    /// Everything of the states of the client that changes a look: an appearance, a skin, parts of one, colours, animations, a size. A row that has no condition, or
    /// whose condition is let be, is told when the state is put on, and is taken away with it.
    /// </summary>
    [Fact]
    public void Each_look_of_each_state_is_told_and_goes_with_the_state()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        var spells = new FightSpells(book, Monster.All(folder));
        static SpellEffect Certain(SpellEffect row) => row with { Criterion = "", Chance = new PerLevel(100, 0), Critical = false };
        int looks = 0;
        List<string> lost = [];
        foreach (SpellState state in GameTable.Open(folder, TableId.State).Rows(SpellState.Read))
        {
            SpellEffect[] rows = [.. state.Effects.Select(book.Effect).OfType<SpellEffect>().Where(row => !row.Waits && row.Turns.Base != 0 && ChangesLook(row) && row.IsAt(1))];
            if (rows.Length == 0 || state.IsInstant)
                continue;
            var (fight, me, _, told) = Heard();
            FightSpell being = spells.Being(state.Id, 1) with { EffectOf = id => rows.FirstOrDefault(row => row.Id == id) is { } row ? Certain(row) : null };
            new SpellRun(fight, being).Go(me, me.Cell);
            foreach (SpellEffect row in rows.Where(row => PutOn(told, row.Id) != 1))
                lost.Add($"state {state.Id} row {row.Id} is not told");
            foreach (Lasting each in me.Lasting.Where(each => each.State is not null).ToList())
                fight.TakeAway(each);
            foreach (SpellEffect row in rows.Where(row => TakenAway(told, row.Id) != PutOn(told, row.Id)))
                lost.Add($"state {state.Id} row {row.Id} stays");
            looks += rows.Length;
        }

        Assert.True(looks > 300, $"only {looks} looks");
        Assert.True(lost.Count == 0, string.Join('\n', lost));
    }

    /// <summary>By the client's numbers of what a row can draw (Pg): neither sounds, particles, lights, shakes nor windows.</summary>
    private static bool ChangesLook(SpellEffect row) =>
        row.Picture.Split('~').Any(each => each.Split('|') is { Length: >= 6 } said && int.Parse(said[5]) is 4 or 6 or 8 or 9 or 10 or 11 or 15 or 17 or 18 or 19 or 21 or 23);

    /// <summary>What waits for something may have something to draw from the start: it is told that it is there, and not that it has happened.</summary>
    [Fact]
    public void What_only_waits_is_told_when_it_draws_something_from_the_start()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int venom = 4432, row = 183884;
        var (fight, me, foe, told) = Heard();
        new SpellRun(fight, new FightSpells(new SpellBook(folder)).Being(venom, 10)).Go(foe, foe.Cell);
        Assert.Equal((1, 0, 0), (PutOn(told, row), Done(told, row), TakenAway(told, row)));
        fight.TakeAway(foe.InState(venom)!);
        Assert.Equal(1, TakenAway(told, row));
    }

    /// <summary>The bombs of the Rogue have a row that is out of use: its condition ends with one that never holds.</summary>
    [Fact]
    public void What_can_never_happen_is_not_drawn()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int bomb = 7923, row = 361085;
        var book = new SpellBook(folder);
        Assert.True(book.Effect(row) is { DrawsFromTheStart: true, Waits: true });
        var (fight, me, _, told) = Heard();
        new SpellRun(fight, new FightSpells(book).Being(bomb, 1)).Go(me, me.Cell);
        Assert.NotNull(me.InState(bomb));
        Assert.Equal(0, PutOn(told, row));
    }

    /// <summary>A group that shows something of its own says so once it has done what it gathers, and says that it had been waiting if it had.</summary>
    [Theory]
    [InlineData("start|1|end|10|type|2|data|5|broadcast|false", false, 1)]
    [InlineData("start|1|end|10|type|2|data|5|broadcast|false", true, 1)]
    [InlineData("start|1|end|12|type|2|data|5|broadcast|false", false, 0)]   // it would never go
    [InlineData("", false, 0)]
    public void A_group_shows_what_it_has_to_show(string picture, bool waits, int times)
    {
        const int blowId = 78, groupId = 77;
        SpellEffect blow = Does(EffectKind.FireDamage, EffectTargets.Anybody, 5) with { Id = blowId };
        SpellEffect group = Does(EffectAction.Group, EffectTargets.InArea) with
        {
            Id = groupId, Picture = picture, PlaysOnce = picture.Contains("|end|10|"), Turns = new PerLevel(waits ? -1 : 0, 0),
            Triggers = waits ? [[], [], [], [], [], [FightEvent.TurnStart], []] : [],
        };
        var (fight, me, foe, told) = Heard();
        FightSpell spell = Spell(group) with { Inside = row => row.Id == groupId ? [blow] : [] };
        new SpellRun(fight, spell).Go(me, foe.Cell);
        if (waits)
        {
            Assert.Equal(0, Done(told, groupId));
            fight.Raise(FightEvent.TurnStart, foe, foe);
        }

        Assert.Equal(1, Done(told, blowId));
        Assert.Equal(times, Done(told, groupId));
        Assert.All(told.OfType<EffectExecution>().Where(each => each.EffectUid == groupId), each => Assert.Equal(waits, each.SetOff));
    }

    /// <summary>What takes something away from the ground shows it where that was, and only when there was something.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void What_is_taken_from_the_ground_shows_it(bool there, int times)
    {
        const int kind = 5, row = 77;
        SpellEffect leaves = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, kind) with { Turns = new PerLevel(2, 0) };
        SpellEffect clears = Does(EffectAction.ClearGround, EffectTargets.InArea, kind) with { Id = row, Picture = "start|1|end|10|type|2|data|5|broadcast|false", PlaysOnce = true };
        FightSpell With(SpellEffect effect) => Spell(effect) with { AreaOf = _ => new GroundArea(kind, "GLYPH") { Shape = AreaShape.Point, Size = [], Times = -1 } };
        var (fight, me, _, told) = Heard();
        var cell = new Cell(0, 2, 0);
        if (there)
            new SpellRun(fight, With(leaves)).Go(me, cell);
        new SpellRun(fight, With(clears)).Go(me, cell);
        Assert.Empty(fight.Zones);
        EffectExecution[] seen = [.. told.OfType<EffectExecution>().Where(each => each.EffectUid == row)];
        Assert.Equal(times, seen.Length);
        Assert.All(seen, each => Assert.Equal((EffectExecution.Nobody, (Cell?)cell), (each.TargetId, each.At)));
    }
}
