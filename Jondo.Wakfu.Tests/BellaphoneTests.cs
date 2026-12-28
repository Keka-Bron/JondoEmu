using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The Bellaphone: the dragon it follows, its Bellaura and the charges it gathers, out of the client's own tables.</summary>
public sealed class BellaphoneTests
{
    private const int Candela = 8644, Isthmus = 8650, Nascent = 8657, Xylem = 8652, Chillgust = 8653, Lagoon = 8648;
    private const int Emerald = 1, Turquoise = 2, Crimson = 3, Charge = 9420, CrimsonAura = 2181, CrimsonBlessing = 9422, EmeraldBlessing = 9421;

    /// <summary>One on its own against two, two and five cells away, with its fight begun and in its first turn.</summary>
    private sealed class Stage
    {
        public Fight Fight { get; }
        public Fighter Me => Fight.Fighters[0];
        public Fighter Near => Fight.Fighters[1];
        public Fighter Far => Fight.Fighters[2];
        public List<Jondo.Wakfu.Protocol.IToClient> Told { get; } = [];

        public Stage(string folder, int lineage, int level)
        {
            Challengers all = Challengers.From(folder);
            all.LineageLevelOf = (_, asked) => asked == lineage ? level : 0;
            var book = new SpellBook(folder);
            var spells = new FightSpells(book, Monster.All(folder));
            var character = new WakfuCharacter(5, 1, "Somebody", Lineage.Breed, [1, 2], new Place(1, 0, 0, 0)) { Experience = Experience.Of(60) };
            Challenger me = all.Of(character, null!, new CharacterBuilds(character, new Chosen(lineage), null)) with { ActionPoints = 30, WakfuPoints = 20, Spells = spells.OfBreed(Lineage.Breed, 60) };
            Challenger Foe(long id) => new(id, ActorKind.Monster, 1, 60, new Place(1, 3, 0, 0)) { Health = 5000, ActionPoints = 6, MovementPoints = 3 };
            Fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [me], [Foe(-2), Foe(-3)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1), Overheard = Told.Add };
            (Me.Cell, Near.Cell, Far.Cell) = (new Cell(0, 0, 0), new Cell(2, 0, 0), new Cell(5, 0, 0));
            foreach (FightSpell passive in Me.Who.Passives)
                new SpellRun(Fight, passive).Stand(Me);
            Fight.Raise(new Happening(new HashSet<int> { FightEvent.FightStart }, null, null) { ToAll = true }, Moment.Event);
            Begin();
        }

        private void Begin()
        {
            Me.StartTurn();
            Fight.Age(Me, starting: true);
            Fight.Raise(FightEvent.TurnStart, Me);
        }

        /// <summary>Ends the turn; the next one is again its own.</summary>
        public void End(Action before)
        {
            Fight.Raise(FightEvent.TurnEnding, Me);
            Fight.Raise(FightEvent.TurnEnd, Me);
            before();
            Fight.Age(Me, starting: false);
            Me.Rest();
            Assert.Empty(Fight.Zones);                   // it is gone until the next turn
            Begin();
        }

        public bool Cast(int spell, int x, int y) => Fight.Cast(Me, Me.Castable.First(each => each.Id == spell), new Cell(x, y, 0));
        public int Charges => Me.InState(Charge)?.Level ?? 0;
    }

    /// <summary>The builds of somebody that has chosen its dragon and nothing else.</summary>
    private sealed class Chosen(int lineage) : IWakfuBuilds
    {
        public (IReadOnlyList<Build> Builds, int InUse) Of(long characterId) => ([new Build(0, "One") { Mechanic = lineage }], 0);
        public void Save(long characterId, Build build) { }
        public void Delete(long characterId, int index) { }
        public void Use(long characterId, int index) { }
        public int? Before(long characterId) => null;
        public void Remember(long characterId, int? index) { }
    }

    [Fact]
    public void There_are_six_dragons_each_with_a_state_for_every_level()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyList<Lineage> all = Lineage.All(folder);
        Assert.Equal([1, 2, 3, 4, 5, 6], all.Select(each => each.Id));
        Assert.All(all, each => Assert.Equal(4, each.States.Count));
        Assert.Single(all, each => each.IsFirst);
        Assert.Equal((9440, 9443, 9443), (all[Crimson - 1].StateAt(0), all[Crimson - 1].StateAt(3), all[Crimson - 1].StateAt(9)));
    }

    [Fact]
    public void Its_player_is_told_how_far_it_has_gone_with_each_and_the_others_whom_it_follows()
    {
        CharacterSheet other = new(5, 1, "Somebody", 1, [1, 2]), own = other with { Lineage = new LineageSheet(new Dictionary<int, int> { [Emerald] = 0, [Crimson] = 2 }, Crimson) };
        Assert.Equal(other.ForItsPlayer().Length + 1 + 2 * 5 + 1, own.ForItsPlayer().Length);
        Assert.Contains("0201000000000300000002" + "03", Convert.ToHexString(own.ForItsPlayer()));
        Assert.Equal(other.ForOthers().Length + 1 + 1, (own with { Lineage = new LineageSheet(new Dictionary<int, int>(), Crimson) }).ForOthers().Length);
        Assert.Equal(2, PlayerQuestions.LineageLevel(new QuestLog { Finished = { [5821] = 1, [5822] = 1, [5815] = 1 } }, Crimson));
    }

    /// <summary>"Increasing the level of a lineage unlocks a passive. Three passives can be unlocked for each lineage", and it is so for no other breed.</summary>
    [Fact]
    public void Its_passives_are_earned_with_the_quests_of_its_dragons()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int aerafal = 8662, murmur = 8663, emeraldSong = 8664, ignemikhal = 8668, ofAll = 5621;
        var book = new SpellBook(folder);
        int[] Passives(int breed, int level, params int[] steps) => [.. book.Of(breed, level, dragon => steps.ElementAtOrDefault(dragon - 1)).Where(spell => spell.IsPassive).Select(spell => spell.Id).Order()];
        Assert.Empty(Passives(Lineage.Breed, 79));
        Assert.Equal([ofAll], Passives(Lineage.Breed, 245));
        Assert.Equal([aerafal], Passives(Lineage.Breed, 1, 1));
        Assert.Equal([aerafal, murmur, emeraldSong, ignemikhal], Passives(Lineage.Breed, 1, 3, 0, 1));
        Assert.Equal(18, Passives(Lineage.Breed, 1, 3, 3, 3, 3, 3, 3).Length);
        foreach (int breed in Breed.All(folder).Keys.Where(breed => breed != Lineage.Breed))
            Assert.Equal(Passives(breed, 245), Passives(breed, 245, 3, 3, 3, 3, 3, 3));
        Assert.Equal((0, 1, 1, 3, 6, 0), (PlayerQuestions.LineageOf(5814), PlayerQuestions.LineageOf(5815), PlayerQuestions.LineageOf(5817),
            PlayerQuestions.LineageOf(5821), PlayerQuestions.LineageOf(5832), PlayerQuestions.LineageOf(5833)));
    }

    /// <summary>Whoever had them in its deck before keeps the rest of it, and gets them back in their places once they are earned.</summary>
    [Fact]
    public void What_has_not_been_earned_is_left_out_of_the_deck_and_not_refused()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int aerafal = 8662, murmur = 8663, ofAll = 5621;
        var book = new SpellBook(folder);
        var build = new Build(0, "One") { Active = [Candela, Lagoon], Passive = [murmur, ofAll, aerafal], Mechanic = Crimson };
        DeckSheet none = SpellDeck.Of(book, Lineage.Breed, 200, build), one = SpellDeck.Of(book, Lineage.Breed, 200, build, dragon => dragon == Emerald ? 1 : 0);
        Assert.Equal([0, ofAll, 0], none.Passive);
        Assert.Equal([Candela, Lagoon], none.Active);
        Assert.Equal([0, ofAll, aerafal], one.Passive);
        Assert.Empty(SpellDeck.Of(book, Lineage.Breed, 40, new Build(0, "One")).Passive); // nor is it given them for having chosen none
        DeckSheet asked = none with { Passive = [murmur, ofAll] };
        Assert.False(SpellDeck.Allows(book, Lineage.Breed, 200, asked));
        DeckSheet cleaned = SpellDeck.WithoutUnearned(book, Lineage.Breed, asked, null);
        Assert.Equal([0, ofAll], cleaned.Passive);
        Assert.True(SpellDeck.Allows(book, Lineage.Breed, 200, cleaned));
    }

    [Fact]
    public void The_Bellaura_comes_with_every_turn_and_blesses_who_is_in_it_at_the_end()
    {
        if (MapTests.Client is not { } folder)
            return;
        var stage = new Stage(folder, Crimson, level: 0);
        for (int turn = 1; turn < 4; turn++)             // and not only the first time
        {
            Assert.Equal((CrimsonAura, stage.Me), (stage.Fight.Zones.Single().Row.Id, stage.Fight.Zones[0].Carrier));
            Assert.True(stage.Fight.Zones[0].Covers(stage.Near.Cell) && !stage.Fight.Zones[0].Covers(stage.Far.Cell));
            Assert.Equal((turn, turn), (stage.Charges, stage.Me.Stat(FighterStat.FoggernautResource)));
            stage.End(() => Assert.Equal((25, 25, 0), (stage.Me.Stat(FighterStat.DamageInflicted), stage.Near.Stat(FighterStat.DamageInflicted), stage.Far.Stat(FighterStat.DamageInflicted))));
        }

        const int appears = 421006;                      // the row that has the client show it
        Assert.Equal(4, stage.Told.OfType<EffectExecution>().Count(each => each.EffectUid == appears));
    }

    /// <summary>The client shows, in its chat and over the heads, each time that a blessing is given: it is once for each one a turn.</summary>
    [Fact]
    public void The_Bellaura_gives_its_blessing_once_to_each()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int ivory = 5, twoActionPoints = 420054;
        var stage = new Stage(folder, ivory, level: 0);
        stage.Told.Clear();
        stage.End(() => Assert.Equal([stage.Me.Id, stage.Near.Id],
            stage.Told.OfType<EffectApplication>().Where(each => each.Effect.EffectUid == twoActionPoints).Select(each => each.Effect.TargetId).OrderDescending()));
    }

    [Fact]
    public void A_dragon_gives_as_many_charges_as_its_level_and_so_does_what_is_paid_for_a_spell_in_the_Bellaura()
    {
        if (MapTests.Client is not { } folder)
            return;
        var stage = new Stage(folder, Crimson, level: 3);
        Assert.Equal(4, stage.Charges);
        Assert.True(stage.Cast(Isthmus, 2, 0));          // two action points and a wakfu point
        Assert.Equal(4 + 3, stage.Charges);
        stage.Far.Cell = new Cell(0, 3, 0);              // out of it, and nothing in between
        Assert.True(stage.Cast(Isthmus, 0, 3));
        Assert.Equal(4 + 3, stage.Charges);
    }

    [Fact]
    public void Candela_takes_it_to_a_free_cell_of_the_Bellaura_and_has_it_seen_again()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int comesBack = 419974;
        var stage = new Stage(folder, Crimson, level: 0);
        foreach (var (x, y, there) in new[] { (0, 4, new Cell(0, 0, 0)), (1, 0, new Cell(1, 0, 0)) })
        {
            stage.Told.Clear();
            Assert.True(stage.Cast(Candela, x, y));
            Assert.Equal(there, stage.Me.Cell);
            Assert.Equal(new Cell(x, y, 0), stage.Told.OfType<EffectExecution>().Single(each => each.EffectUid == comesBack).At);
        }
    }

    [Fact]
    public void Nascent_gives_the_blessing_twice_over_and_Xylem_brings_those_around_a_cell()
    {
        if (MapTests.Client is not { } folder)
            return;
        var stage = new Stage(folder, Emerald, level: 0);
        Assert.True(stage.Cast(Nascent, 2, 0));
        Assert.Equal((2, 4), (stage.Near.InState(EmeraldBlessing)!.Level, stage.Near.Stat(FighterStat.Range)));
        Assert.True(stage.Cast(Xylem, 3, 0));
        Assert.Equal(new Cell(-1, 0, 0), stage.Near.Cell); // it was on that side of the cell too
        Assert.True(stage.Near.Health < 5000);
        Assert.Null(stage.Me.InState(CrimsonBlessing));
    }

    /// <summary>The state of the lineage changes the whole cast of the spell: what it costs and how many times it goes in a turn.</summary>
    [Theory]
    [InlineData(0, 2, 1)]
    [InlineData(1, 1, 2)]
    public void Chillgust_costs_less_and_goes_twice_from_the_intermediate_emerald_lineage_on(int level, int cost, int times)
    {
        if (MapTests.Client is not { } folder)
            return;
        var stage = new Stage(folder, Emerald, level);
        for (int cast = 1; cast <= 3; cast++)
        {
            int before = stage.Me.ActionPoints;
            Assert.Equal(cast <= times, stage.Cast(Chillgust, 0, 3 * cast));
            Assert.Equal(cast <= times ? cost : 0, before - stage.Me.ActionPoints);
            Assert.Equal(new Cell(0, 3 * Math.Min(cast, times), 0), stage.Me.Cell);
        }
    }

    /// <summary>From the improved turquoise lineage on, Lagoon goes for the cross of cells around its own.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Lagoon_reaches_those_beside_its_target_from_the_improved_turquoise_lineage_on(int level, bool reaches)
    {
        if (MapTests.Client is not { } folder)
            return;
        var stage = new Stage(folder, Turquoise, level);
        stage.Far.Cell = new Cell(3, 0, 0);
        int charges = stage.Charges;
        Assert.True(stage.Cast(Lagoon, 2, 0));
        Assert.True(stage.Near.Health < 5000);
        Assert.Equal(reaches, stage.Far.Health < 5000);
        Assert.Equal(charges + 4, stage.Charges);        // its four action points, spent in the Bellaura
    }
}
