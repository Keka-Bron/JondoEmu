using System.Reflection;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What players have told of the published server, each with the client's own spells.</summary>
public sealed class CombatReportTests
{
    private const int Iop = 8, Xelor = 5, Sacrier = 11, Dial = 5345, CurrentHour = 6759, HourLight = 1558, FirstHour = 1546;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Place Here = new(1, 0, 0, 0);

    private static readonly Lazy<(SpellBook Book, FightSpells Spells, IReadOnlyDictionary<int, Breed> Breeds)?> Client = new(() =>
        MapTests.Client is not { } folder ? null : (new SpellBook(folder), new FightSpells(new SpellBook(folder), Monster.All(folder)), Breed.All(folder)));

    private static FightSpell Anywhere(FightSpell spell) => spell with
    {
        MinRange = 0, MaxRange = 40, InLineOnly = false, NeedsSight = false, PerTurn = 0, PerTarget = 0, Cooldown = 0,
    };

    private static FightSpell Known(int id) => Anywhere(Client.Value!.Value.Spells.Of(Client.Value!.Value.Book.Spell(id)!, 200));

    private readonly List<IToClient> _told = [];

    /// <summary>Somebody of a breed in what its breed is always in, and a foe far away that stands what comes.</summary>
    private (Fight Fight, Fighter Me, Fighter Foe) Playing(int breed, params FightSpell[] deck)
    {
        var player = new Challenger(1, ActorKind.Player, breed, 200, Here) { Health = 2000, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 12, Spells = deck };
        var foe = new Challenger(-1, ActorKind.Monster, 17, 200, Here) { Health = 100_000, ActionPoints = 6 };
        var fight = new Fight(1, new Arena(Here, null), [player], [foe], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1), Overheard = _told.Add };
        (fight.Fighters[0].Cell, fight.Fighters[1].Cell) = (new Cell(-3, 0, 0), new Cell(9, 9, 0));
        foreach (var (state, level) in Client.Value!.Value.Breeds[breed].States)
            new SpellRun(fight, Client.Value!.Value.Spells.Being(state, level)).Stand(fight.Fighters[0]);
        fight.Raise(FightEvent.TurnStart, fight.Fighters[0]);
        return (fight, fight.Fighters[0], fight.Fighters[1]);
    }

    /// <summary>Of which hour is the cell that shines, and that of the state that keeps it; zero for none.</summary>
    private static (int Lit, int Kept) HourOf(Fight fight, Fighter me) =>
        (fight.Zones.SingleOrDefault(zone => zone.Row.Id == HourLight) is { } light
            ? fight.Zones.Single(zone => zone.Row.Id is >= FirstHour and < HourLight && zone.Cell == light.Cell).Row.Id - FirstHour + 1 : 0,
            me.InState(CurrentHour)?.Level ?? 0);

    /// <summary>"The current hour advances with each WP used": those of the spells, and that of going round the dial.</summary>
    [Fact]
    public void The_hour_of_a_Xelor_goes_on_with_each_wakfu_point()
    {
        if (Client.Value is null)
            return;
        FightSpell dial = Known(Dial), costly = Anywhere(Spell(Does(EffectKind.FireDamage, Enemy, 1))) with { Id = 7, WakfuCost = 3, Cost = 0 };
        var (fight, me, foe) = Playing(Xelor, dial, costly);
        Assert.True(fight.Cast(me, dial, new Cell(0, 0, 0)));
        Assert.Equal((12, 12), HourOf(fight, me));
        Assert.True(fight.Cast(me, costly, foe.Cell));
        Assert.Equal((3, 3), HourOf(fight, me));
        Cell next = fight.Zones.First(zone => zone.Row.Id == FirstHour).Cell;
        int before = me.WakfuPoints;
        fight.GetType().GetMethod("GoByDial", Hidden)!.Invoke(fight, [me, next]);
        Assert.Equal((next, before - 1), (me.Cell, me.WakfuPoints));
        Assert.Equal((4, 4), HourOf(fight, me));
    }

    /// <summary>The current hour that comes to where its Xelor stands gives all of it at once: the Punctuality, and the range that only goes with it.</summary>
    [Fact]
    public void The_current_hour_that_comes_to_its_Xelor_gives_the_range_too()
    {
        if (Client.Value is null)
            return;
        const int punctuality = 7814;
        FightSpell dial = Known(Dial), costly = Anywhere(Spell(Does(EffectKind.FireDamage, Enemy, 1))) with { Id = 7, WakfuCost = 6, Cost = 0 };
        var (fight, me, foe) = Playing(Xelor, dial, costly);
        Assert.True(fight.Cast(me, dial, new Cell(0, 0, 0)));
        int inflicts = me.Stat(FighterStat.DamageInflicted);
        Assert.True(fight.Cast(me, costly, foe.Cell));                       // it stands on the sixth
        Assert.Equal(me.Cell, fight.Zones.Single(zone => zone.Row.Id == HourLight).Cell);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.NotNull(me.InState(punctuality));
        Assert.Equal((2, inflicts + 50), (me.Stat(FighterStat.Range), me.Stat(FighterStat.DamageInflicted)));
        me.WakfuPoints = 6;
        Assert.True(fight.Cast(me, costly, foe.Cell));                       // the hour goes away, and its range with it
        Assert.Equal(0, me.Stat(FighterStat.Range));
    }

    /// <summary>Going from one hour to another is no way to leave an enemy for free: the client counts what it takes, and asks for it before it sends the move.</summary>
    [Fact]
    public void Whoever_goes_round_its_dial_pays_to_leave_an_enemy()
    {
        if (Client.Value is null)
            return;
        FightSpell dial = Known(Dial);
        var (fight, me, foe) = Playing(Xelor, dial);
        Assert.True(fight.Cast(me, dial, new Cell(0, 0, 0)));
        foe.Cell = new Cell(-4, 0, 0);
        Cell held = me.Cell;
        Cell[] hours = [.. fight.Zones.Where(zone => zone.Row.Id is >= FirstHour and < HourLight && zone.Cell != held).Select(zone => zone.Cell)];
        var (action, movement) = fight.LossAt(me, held);
        Assert.True(action > 0 && movement > 0);
        (me.ActionPoints, me.MovementPoints, me.WakfuPoints) = (action, movement - 1, 5);
        Assert.False(fight.Walk(me, [held, hours[0]]));
        Assert.Equal((held, 5), (me.Cell, me.WakfuPoints));
        me.MovementPoints = movement;
        Assert.True(fight.Walk(me, [held, hours[0]]));
        Assert.Equal((hours[0], 0, 0, 4), (me.Cell, me.ActionPoints, me.MovementPoints, me.WakfuPoints));
        Assert.True(fight.Walk(me, [hours[0], hours[1]]));                   // with nobody beside, only its point
        Assert.Equal((hours[1], 3), (me.Cell, me.WakfuPoints));
    }

    /// <summary>The water spells of the Eniripsa have no script of their own: a row shows them, one for whoever is healed and another for an enemy.</summary>
    [Theory]
    [InlineData(779, 1007200)]
    [InlineData(1532, 1007210)]
    [InlineData(1533, 1007230)]
    [InlineData(625, 1007240)]
    public void The_water_spells_of_an_Eniripsa_are_seen(int id, int onAlly)
    {
        if (Client.Value is null)
            return;
        const int eniripsa = 7;
        foreach (bool heals in new[] { true, false })
        {
            FightSpell word = Known(id);
            var (fight, me, foe) = Playing(eniripsa, word);
            _told.Clear();
            Assert.True(fight.Cast(me, word, heals ? me.Cell : foe.Cell));
            int[] shown = [.. _told.OfType<EffectExecution>().Where(each => each.EffectUid > 0).Select(each => Client.Value!.Value.Book.Effect((int)each.EffectUid)!.Script).Where(script => script is >= 1007200 and < 1007250)];
            Assert.Equal([heals ? onAlly : onAlly + 1], shown);
        }
    }

    /// <summary>A dial that is moved takes its hours along, and the current one goes on shining: Tempus Fugit puts it on the current hour.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]                                      // the Xelor stands on that hour, and changes places with its dial
    public void The_hours_go_with_a_dial_that_is_moved(bool standsThere)
    {
        if (Client.Value is null)
            return;
        const int tempusFugit = 765;
        FightSpell dial = Known(Dial), moves = Known(tempusFugit), costly = Anywhere(Spell(Does(EffectKind.FireDamage, Enemy, 1))) with { Id = 7, WakfuCost = 6, Cost = 0 };
        var (fight, me, foe) = Playing(Xelor, dial, moves, costly);
        Assert.True(fight.Cast(me, dial, new Cell(0, 0, 0)));
        Assert.True(fight.Cast(me, costly, foe.Cell));
        Assert.Equal((6, 6), HourOf(fight, me));
        Cell sixth = fight.Zones.Single(zone => zone.Row.Id == HourLight).Cell;
        if (!standsThere)
            me.Cell = new Cell(0, 5, 0);
        me.ActionPoints = 12;
        Fighter its = fight.Fighters.Single(each => each.Summoner == me);
        Assert.True(fight.Cast(me, moves, its.Cell));
        Assert.Equal(sixth, its.Cell);
        Assert.Equal(12, fight.Zones.Count(zone => zone.Row.Id is >= FirstHour and < HourLight && zone.Caster == me));
        Assert.All(fight.Zones.Where(zone => zone.Row.Id is >= FirstHour and <= HourLight), zone => Assert.Equal(3, Math.Abs(zone.Cell.X - sixth.X) + Math.Abs(zone.Cell.Y - sixth.Y)));
        Assert.Equal((6, 6), HourOf(fight, me));
    }

    /// <summary>What it has called itself and what its enemy has: the Hand gives its points back when it kills either, one after another too.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public void The_hand_of_the_xelor_gives_its_cost_back_for_summons(int points)
    {
        if (Client.Value is null)
            return;
        const int handId = 754, sinistro = 777;
        FightSpell hand = Known(handId);
        foreach (int summons in new[] { Dial, sinistro })
            foreach (bool enemy in new[] { false, true })
            {
                var player = new Challenger(1, ActorKind.Player, Xelor, 200, Here) { Health = 1000, ActionPoints = 12, MovementPoints = 3, WakfuPoints = 6, Spells = [hand] };
                var fight = new Fight(1, new Arena(Here, null), [player, player with { Id = 3 }], [player with { Id = 2 }], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
                Fighter me = fight.Fighters[0], calls = enemy ? fight.Fighters[2] : me;
                (me.Cell, fight.Fighters[1].Cell, fight.Fighters[2].Cell) = (new Cell(-3, 0, 0), new Cell(-9, -9, 0), new Cell(9, 9, 0));
                foreach (var (state, level) in Client.Value!.Value.Breeds[Xelor].States)
                    new SpellRun(fight, Client.Value!.Value.Spells.Being(state, level)).Stand(me);
                fight.Raise(FightEvent.TurnStart, me);
                foreach (int _ in Enumerable.Range(0, 2))
                {
                    calls.ActionPoints = 12;
                    Assert.True(fight.Cast(calls, Known(summons), new Cell(0, 0, 0)));
                    Fighter called = fight.Fighters.Single(each => each.Summoner == calls && each.Alive);
                    called.SetHealth(1, true);
                    me.ActionPoints = points;
                    Assert.True(fight.Cast(me, hand, called.Cell));
                    Assert.Equal((false, points), (called.Alive, me.ActionPoints));
                }
            }
    }

    /// <summary>The third bar of a Sacrier fills by itself: Gash from level 35, Martyr from 50 and Revenge from 100.</summary>
    [Theory]
    [InlineData(20, 6065)]
    [InlineData(35, 6065, 8586)]
    [InlineData(50, 6065, 8586, 5046)]
    [InlineData(100, 6065, 8586, 5046, 8587)]
    public void The_third_bar_of_a_Sacrier_fills_with_its_level(int level, params int[] row)
    {
        if (Client.Value is not { } client)
            return;
        Fight fight = Begun([new Challenger(1, ActorKind.Player, Sacrier, level, Here)
        {
            Health = 1000, ActionPoints = 6, MovementPoints = 3, Initiative = 100, Passives = [.. client.Breeds[Sacrier].States.Select(each => client.Spells.Being(each.State, each.Level))],
        }], null);
        Assert.Equal(row, fight.Fighters[0].Lasting.Select(each => each.Lends?.Id).OfType<int>());
        Assert.Equal(row.Length, _told.OfType<EffectApplication>().Count(each => each.Effect.Kind == EffectAction.LendSpell));
    }

    private Fight Begun(IReadOnlyList<Challenger> players, FightChallenges? challenges, int seed = 1, int monsters = 3, FightKind kind = FightKind.Monsters)
    {
        Challenger[] foes = [.. Enumerable.Range(1, monsters).Select(which => new Challenger(-which, ActorKind.Monster, 17, 100 + 5 * which, Here with { X = 9 }) { Health = 100 })];
        var fight = new Fight(1, new Arena(Here, null), players, foes, new HandClock(), _ => Task.CompletedTask)
            { Lots = new Random(seed), Overheard = _told.Add, Burying = TimeSpan.Zero, Challenges = challenges, Kind = kind };
        fight.GetType().GetMethod("Begin", Hidden)!.Invoke(fight, null);
        return fight;
    }

    /// <summary>The end of a combo has a picture of its own, by the row that puts a state on; the state itself is told without any row.</summary>
    [Fact]
    public void The_end_of_a_combo_of_the_Iop_is_shown()
    {
        if (Client.Value is null)
            return;
        const int uppercut = 8403, swordOfIop = 4789, flurry = 4786, comboState = 3463, normalRow = 397695, criticalRow = 397698;
        FightSpell[] deck = [Known(uppercut), Known(swordOfIop), Known(flurry)];
        var (fight, me, foe) = Playing(Iop, deck);
        foe.Cell = new Cell(-2, 0, 0);
        foreach (int id in new[] { uppercut, swordOfIop, uppercut })
            Assert.True(fight.Cast(me, deck.Single(each => each.Id == id), foe.Cell));
        _told.Clear();
        Assert.True(fight.Cast(me, deck[^1], foe.Cell));
        int shown = _told.FindIndex(each => each is EffectExecution { Kind: EffectAction.PutState, EffectUid: normalRow or criticalRow } show && show.Detail.SequenceEqual([(11, (long)comboState), (14, 1L)]));
        int put = _told.FindIndex(each => each is EffectApplication { Effect.State: var state } && state == EffectExecution.StateOf(comboState, 1));
        Assert.True(shown >= 0 && put > shown);
    }

    [Fact]
    public void Effects_that_put_or_take_a_state_show_what_they_have_to_show()
    {
        SpellEffect puts = Does(EffectAction.PutState, Enemy, 9, 1, -1) with { Id = 70, Script = 5 }, takes = Does(EffectAction.TakeState, Enemy, 9) with { Id = 71, Script = 6 };
        FightSpell hit = Spell(puts, takes) with { StateOf = id => new SpellState(id, 1) { Turns = new PerLevel(2, 0) } };
        var (fight, me, one, _) = Met(hit, (1, 0), (5, 0));
        var told = new List<IToClient>();
        fight = new Fight(1, new Arena(Here, null), [me.Who], [one.Who], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1), Overheard = told.Add };
        (fight.Fighters[0].Cell, fight.Fighters[1].Cell) = (new Cell(0, 0, 0), new Cell(1, 0, 0));
        new SpellRun(fight, hit).Go(fight.Fighters[0], fight.Fighters[1].Cell);
        Assert.Equal([70L, 71L], told.OfType<EffectExecution>().Select(each => each.EffectUid).Where(each => each > 0));
        told.Clear();
        new SpellRun(fight, hit with { Effects = [takes] }).Go(fight.Fighters[0], fight.Fighters[1].Cell);       // there is nothing left to take
        Assert.Empty(told.OfType<EffectExecution>());
    }

    private static Challenger Fighter(int id, int breed = Iop, int level = 110) =>
        new(id, ActorKind.Player, breed, level, Here) { Health = 1000, ActionPoints = 12, MovementPoints = 3, WakfuPoints = 6, Initiative = 100 };

    [Fact]
    public void A_fight_against_monsters_has_two_challenges_and_one_between_players_has_none()
    {
        if (Client.Value is not { } client)
            return;
        FightChallenges book = FightChallenges.From(MapTests.Client!, client.Spells);
        HashSet<int> seen = [];
        foreach (int seed in Enumerable.Range(0, 30))
        {
            _told.Clear();
            int[] ids = [.. Begun([Fighter(1)], book, seed).ChallengesNow.Select(each => each.Id)];
            Assert.Equal(2, ids.Distinct().Count());
            seen.UnionWith(ids);
            var told = Assert.Single(_told.OfType<FightChallengesOffered>()).All;
            Assert.Equal(ids, told.Select(each => each.Id));
            Assert.All(told, each => Assert.True(each.Prospecting > 0 && each.Wisdom > 0));
        }

        Assert.True(seen.Count > 6);
        Assert.Empty(seen.Intersect([10, 14, 31, 33, 34, 38, 42, 43, 44, 45]));    // they ask for an ally, for a monster of their own, or for Ogrest's tears
        Assert.Empty(Begun([Fighter(1)], book, kind: FightKind.Duel).ChallengesNow);
        Assert.Empty(Begun([Fighter(1)], null).ChallengesNow);
    }

    [Fact]
    public void Challenges_that_exclude_each_other_or_a_monster_are_not_drawn()
    {
        FightChallenge one = new(1, 10, "", 5) { IsCommon = true, NotWith = [2] }, two = new(2, 10, "", 5) { IsCommon = true }, own = new(3, 10, "", 5), shy = new(4, 10, "", 5) { IsCommon = true, NotAgainst = [17] };
        Dictionary<int, MonsterChallenges> special = new() { [20] = new(20, 2, 1, [3]), [21] = new(21, 0, 0, [3]) };
        var book = new FightChallenges([one, two, own, shy], special, null!);
        IReadOnlyList<int> Drawn(params int[] monsters) => [.. book.Draw(monsters, _ => 1, below => below - 1).Select(each => each.Id)];
        Assert.Equal([2], Drawn(17));                     // the second place stays empty when nothing goes with the first
        Assert.Equal([4, 2], Drawn(18));
        Assert.Equal([3, 2], Drawn(17, 20));               // its own one, and the first two do not go together
        Assert.Empty(Drawn(17, 21));
        Assert.Empty(book.Draw([18], _ => 0, below => below - 1));
    }

    /// <summary>Barbaric: "finish off all enemies using close-combat attacks". It is lost by one that falls from afar, and met by winning without any.</summary>
    [Theory]
    [InlineData(1, FightChallengeStage.Met)]
    [InlineData(3, FightChallengeStage.Failed)]
    public void A_challenge_is_met_or_failed_by_what_its_state_says(int distance, FightChallengeStage ends)
    {
        if (Client.Value is not { } client)
            return;
        const int barbaric = 9;
        FightChallenge only = FightChallenge.All(MapTests.Client!).Single(each => each.Id == barbaric);
        Fight fight = Begun([Fighter(1)], new FightChallenges([only], new Dictionary<int, MonsterChallenges>(), client.Spells), monsters: 2);
        var (id, prospecting, wisdom) = Assert.Single(Assert.Single(_told.OfType<FightChallengesOffered>()).All);
        Assert.Equal((barbaric, 65, 65), (id, prospecting, wisdom));       // 60, and 5 more for two enemies
        FightSpell kills = Anywhere(Spell(Does(EffectKind.FireDamage, Enemy, 5000))) with { Cost = 0 };
        (Fighter me, Fighter[] foes) = (fight.Fighters[0], [.. fight.Fighters.Skip(1)]);
        (me.Cell, foes[0].Cell, foes[1].Cell) = (new Cell(0, 0, 0), new Cell(distance, 0, 0), new Cell(0, 1, 0));
        Assert.True(fight.Cast(me, kills, foes[0].Cell));
        Assert.Equal(distance > 1 ? ends : FightChallengeStage.Running, fight.ChallengesNow[0].Stage);
        Assert.True(fight.Cast(me, kills, foes[1].Cell));
        Assert.True(fight.Over);
        Assert.Equal(ends, fight.ChallengesNow[0].Stage);
        Assert.Equal(new FightChallengeNow(barbaric, ends), Assert.Single(_told.OfType<FightChallengeNow>()));
        Assert.True(_told.FindIndex(each => each is FightChallengeNow) < _told.FindIndex(each => each is FightEnd));
        Assert.Equal(ends == FightChallengeStage.Met ? (65, 65) : (0, 0), fight.Met);
    }

    /// <summary>A bomb on the ground that goes off sets off the one beside it, each of them once, and not one that is far.</summary>
    [Fact]
    public void A_bomb_on_the_ground_sets_off_the_one_beside_it()
    {
        if (Client.Value is null)
            return;
        const int rogue = 13, bomb = 970, setsOff = 1862;
        Fight Laid(params Cell[] cells)
        {
            var (fight, me, foe) = Playing(rogue, Known(setsOff));
            foe.Cell = new Cell(1, 1, 0);
            foreach (Cell cell in cells)
                new SpellRun(fight, Known(setsOff) with { Effects = [Does(EffectAction.LeaveOnGround, EffectTargets.InArea, bomb)] }).Go(me, cell);
            Assert.Equal(cells.Length, fight.Zones.Count());
            int before = foe.Health;
            Assert.True(fight.Cast(me, Known(setsOff), cells[0]));
            _hurt = before - foe.Health;
            return fight;
        }
        Assert.Empty(Laid(new Cell(0, 0, 0)).Zones);
        int one = _hurt;
        Assert.True(one > 0);
        Cell far = new(12, 0, 0);
        Assert.Equal([far], Laid(new Cell(0, 0, 0), new Cell(1, 0, 0), far).Zones.Select(zone => zone.Cell));
        Assert.InRange(_hurt, 2 * one - 2, 2 * one + 2);
    }

    private int _hurt;

    /// <summary>An ally thrown about by a trap of the Sram neither meets a challenge nor fails one: none of them looks at that.</summary>
    [Fact]
    public void A_trap_that_moves_an_ally_settles_no_challenge()
    {
        if (Client.Value is not { } client)
            return;
        const int sram = 4;
        FightSpell[] traps = [Known(5182), Known(5183), Known(5184)];         // repulsion, attraction and teleportation
        List<string> settled = [];
        int moved = 0;
        foreach (FightChallenge only in FightChallenge.All(MapTests.Client!).Where(each => each.IsCommon))
            foreach (FightSpell trap in traps)
            {
                Challenger one = Fighter(1) with { Breed = sram, ActionPoints = 12, WakfuPoints = 12, MovementPoints = 6 };
                Fight fight = Begun([one, one with { Id = 2 }], new FightChallenges([only], new Dictionary<int, MonsterChallenges>(), client.Spells), monsters: 2);
                if (fight.ChallengesNow is not [(_, FightChallengeStage.Running)])
                    continue;
                (Fighter me, Fighter ally) = (fight.Fighters[0], fight.Fighters[1]);
                (me.Cell, ally.Cell) = (new Cell(0, 0, 0), new Cell(3, 2, 0));
                (fight.Fighters[2].Cell, fight.Fighters[3].Cell) = (new Cell(9, 9, 0), new Cell(-9, 9, 0));
                foreach (Cell at in new Cell[] { new(3, 1, 0), new(3, 4, 0) })
                    fight.Cast(me, trap, at);
                if (!fight.Zones.Any(zone => zone.Row.Kind == "TRAP"))
                    continue;
                Cell before = ally.Cell;
                fight.Walk(ally, [ally.Cell, new Cell(3, 1, 0)]);
                moved += ally.Cell != before && Arena.Distance(ally.Cell, before) != 1 ? 1 : 0;
                if (fight.ChallengesNow[0].Stage != FightChallengeStage.Running)
                    settled.Add($"{only.Id} by {trap.Id}: {fight.ChallengesNow[0].Stage}");
            }
        Assert.True(moved > 0);
        Assert.Equal([], settled);
    }

    /// <summary>
    /// What a collision takes is no row of the client's tables, and neither is the effect of a challenge that has none to say that it is met: the first is not the
    /// second. Every challenge of the client with every push there is: a player or a monster into another one or into the edge of the field.
    /// </summary>
    [Fact]
    public void A_collision_settles_no_challenge()
    {
        if (Client.Value is not { } client)
            return;
        List<string> settled = [];
        int tried = 0;
        FightSpell push = Anywhere(Spell(Does(EffectAction.Push, EffectTargets.InArea, 3, 1))) with { Cost = 0 };
        foreach (FightChallenge each in FightChallenge.All(MapTests.Client!))
            foreach (var (pushed, struck) in new (int, int?)[] { (1, 2), (2, 1), (1, null), (2, null), (2, 3) })
            {
                FightChallenge only = each with { When = "", IsCommon = true };
                Fight fight = Begun([Fighter(1), Fighter(2)], new FightChallenges([only], new Dictionary<int, MonsterChallenges>(), client.Spells), monsters: 2);
                if (fight.ChallengesNow is not [(_, FightChallengeStage.Running)])
                    continue;                            // where they all begin already loses it
                (Fighter me, Fighter who) = (fight.Fighters[0], fight.Fighters[pushed]);
                int at = struck is null ? 8 : 2;
                Cell[] apart = [new(0, 0, 0), new(-5, 5, 0), new(-5, -5, 0), new(-5, 7, 0)];
                for (int one = 0; one < apart.Length; one++)
                    fight.Fighters[one].Cell = apart[one];
                (me.Cell, who.Cell) = (new Cell(at - 1, 0, 0), new Cell(at, 0, 0));
                if (struck is { } other)
                    fight.Fighters[other].Cell = new Cell(at + 2, 0, 0);
                who.ActionPoints = 6;
                Assert.True(fight.Cast(me, push, who.Cell));
                Assert.Equal(new Cell(at + 1, 0, 0), who.Cell);
                tried++;
                if (fight.ChallengesNow[0].Stage != FightChallengeStage.Running)
                    settled.Add($"{each.Id}, {pushed} into {struck}: {fight.ChallengesNow[0].Stage}");
            }

        Assert.True(tried > 100, $"only {tried} pushes");
        Assert.Equal([], settled);
    }

    [Fact]
    public void The_challenges_of_a_fight_are_told_as_the_client_reads_them()
    {
        WireWriter offered = new(), now = new();
        new FightChallengesOffered([(9, 65, 70)]).Write(offered);
        new FightChallengeNow(9, FightChallengeStage.Failed).Write(now);
        Assert.Equal(new WireWriter().Byte(1).Int(9).Int(65).Int(70).ToArray(), offered.ToArray());
        Assert.Equal(new WireWriter().Int(9).Byte(2).ToArray(), now.ToArray());
    }
}
