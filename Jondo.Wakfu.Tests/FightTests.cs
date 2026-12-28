using System.Buffers.Binary;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The rules of a fight, between fighters the server plays on flat ground.</summary>
public sealed class FightTests
{
    private static readonly FightSpell Bite = new(1, 1, 1, Cost: 3, MinRange: 1, MaxRange: 1, 
    [
        new SpellEffect(1, EffectKind.FireDamage, 1)
        {
            Area = AreaShape.Point, Targets = EffectTargets.InArea | EffectTargets.Enemies,
            Values = [new PerLevel(5, 0)], Chance = new PerLevel(100, 0), MaxLevel = 200,
        },
    ]) { Power = 5 };

    private static Challenger Beast(long id, int x, int health, params FightSpell[] spells) =>
        new(id, ActorKind.Monster, 1, 1, new Place(1, x, 0, 0))
        {
            Health = health, ActionPoints = 6, MovementPoints = 3, WakfuPoints = 2, Spells = spells,
        };

    private static Fight Of(Challenger one, Challenger other, HandClock? clock = null, Action<FightResult>? ended = null) =>
        new(7, new Arena(one.Place, null), [one], [other], clock ?? new HandClock(), result =>
        {
            ended?.Invoke(result);
            return Task.CompletedTask;
        });

    [Fact]
    public async Task Crypt_guardians_are_not_damage_or_victory_targets()
    {
        var clock = new HandClock();
        var ended = new TaskCompletionSource<FightResult>();
        var fight = new Fight(7, new Arena(new Place(889, 0, 0, 0), null), [Beast(-1, 0, 100, Bite)],
            [Beast(-2, 1, 5) with { Breed = 3511 }, Beast(-3, 5, 5) with { Breed = 3510, MovementPoints = 0 }],
            clock, result => { ended.SetResult(result); return Task.CompletedTask; });
        var player = fight.Fighters[0];
        var plant = fight.Fighters[2];
        Assert.Equal(0, fight.Hurt(player, plant, Bite.Effects[0], 50, new Happening(new HashSet<int>(), player, plant)));
        fight.Kill(player, plant, Bite.Effects[0]);
        Assert.Equal(5, plant.Health);
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        var result = await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([-1L], result.Winners.Select(each => each.Id));
        Assert.False(fight.Fighters[1].Alive);
        Assert.True(plant.Alive);
    }

    [Fact]
    public async Task A_passive_can_ask_for_the_current_turn_before_the_first_fighter()
    {
        var clock = new HandClock();
        var opening = SpellRunTests.Does(EffectKind.FireDamage, EffectTargets.InArea | EffectTargets.Enemies, 2)
            with { Criterion = "GetCurrentFighterId() = 0", Area = AreaShape.Circle, AreaSize = [6] };
        var one = Beast(-1, 0, 100, Bite) with { Passives = [SpellRunTests.Spell(opening)] };
        var ended = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fight = Of(one, Beast(-2, 2, 12), clock, ended.SetResult);
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        var result = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(result.Winners);
        Assert.Equal(1, result.Rounds);
        Assert.Null(fight.Current);
    }

    [Fact]
    public async Task They_come_together_and_the_stronger_one_wins()
    {
        var clock = new HandClock();
        var ended = new TaskCompletionSource<FightResult>();
        Fight fight = Of(Beast(-1, 0, 100, Bite), Beast(-2, 6, 30, Bite), clock, ended.SetResult);
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        FightResult result = await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([-1L], result.Winners.Select(each => each.Id));
        Assert.Equal([-2L], result.Losers.Select(each => each.Id));
        Assert.True(fight.Over);
        Assert.InRange(result.Rounds, 3, 6);             // 30 of health, 10 a turn, and a round or two to arrive
    }

    [Fact]
    public async Task The_turns_are_the_ones_the_client_expects_when_somebody_dies()
    {
        List<IToClient> told = [];
        var clock = new HandClock();
        var ended = new TaskCompletionSource<FightResult>();
        var fight = new Fight(7, new Arena(new Place(1, 0, 0, 0), null), [Beast(-1, 0, 500, Bite)], [Beast(-2, 5, 10), Beast(-3, 6, 10), Beast(-4, 7, 10)],
            clock, result => { ended.SetResult(result); return Task.CompletedTask; }) { Overheard = told.Add };
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        List<long> expected = [];                        // the turns still to come, as the client keeps them
        foreach (IToClient each in told)
            switch (each)
            {
                case FightRound round:
                    expected = [.. round.Timeline.Order.Select(one => one.Id)];
                    break;
                case FighterDeath gone:
                    expected.Remove(gone.FighterId);         // it may have had its turn already
                    break;
                case FighterTurnReady ready:
                    Assert.Equal(expected[0], ready.FighterId);
                    expected.RemoveAt(0);
                    break;
            }
        Assert.Equal(3, told.Count(each => each is FighterDeath));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public void The_result_keeps_the_boss_of_the_room(int boss)
    {
        var area = new MonsterArea(1, 0, 0, 1, 1, [17]) { Dungeon = 3, Boss = boss };
        var fight = new Fight(7, new Arena(new Place(1, 0, 0, 0), null), [Beast(-1, 0, 100)], [Beast(-2, 1, 10)],
            new HandClock(), _ => Task.CompletedTask) { Against = new MonsterGroup(-3, area, []) };
        Assert.Equal(boss, new FightResult(fight, [], []).DungeonBoss);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task In_a_rift_others_come_as_soon_as_all_are_beaten_until_the_last_round(bool artifacts)
    {
        if (artifacts && MapTests.Client is null)
            return;
        var book = artifacts ? new SpellBook(MapTests.Client!) : null;
        List<IToClient> told = [];
        var clock = new HandClock();
        var ended = new TaskCompletionSource<FightResult>();
        long last = -10;
        IReadOnlyList<Challenger> Next(int wave) => [.. Enumerable.Range(0, 2).Select(at => Beast(--last, 3 + at, wave < 4 ? 10 : 1_000_000) with { FromWave = true })];
        var fight = new Fight(7, new Arena(new Place(1, 0, 0, 0), null), [Beast(-1, 0, 500, Bite)], Next(1),
            clock, result => { ended.SetResult(result); return Task.CompletedTask; }) {
                Overheard = told.Add, NextWave = Next,
                RiftBattle = artifacts ? new Rift(1, 1, 21, 0, [1]) : null,
                Artifacts = book == null ? [] : RiftArtifact.Read(book, new FightSpells(book)).Where(a => a.Area.Id is 1568 or 1569).ToArray(),
                Lots = new Random(5)
            };
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        FightResult result = await ended.Task.WaitAsync(TimeSpan.FromSeconds(20));

        if (artifacts)
        {
            Assert.True(told.OfType<GroundCleared>().Count() >= 4);
            Assert.Contains(fight.Fighters, f => f.Team == 1 && (f.InState(6793) != null || f.InState(6794) != null));
        }
        Assert.Equal((4, 6, Fight.RiftRounds), (fight.Wave, result.Fallen.Count, result.Rounds));
        Assert.Equal(0, result.DungeonBoss);
        Assert.Equal([-1L], result.Winners.Select(each => each.Id));
        Assert.Equal([2, 3, 4], told.OfType<MonsterWave>().Select(each => each.Wave));
        List<long> expected = [];                        // as above, with the new ones in between
        foreach (IToClient each in told)
            switch (each)
            {
                case FightRound round:
                    expected = [.. round.Timeline.Order.Select(one => one.Id)];
                    break;
                case FightTimelineNow now:
                    expected = [.. now.Timeline.Order.Select(one => one.Id).Skip(now.Timeline.Current + 1)];
                    break;
                case FighterDeath gone:
                    expected.Remove(gone.FighterId);
                    break;
                case FighterTurnReady ready:
                    Assert.Equal(expected[0], ready.FighterId);
                    expected.RemoveAt(0);
                    break;
            }
    }

    [Fact]
    public void Each_side_starts_on_its_own_cells()
    {
        Fight fight = Of(Beast(-1, 0, 10), Beast(-2, 1, 10));
        Assert.All(fight.Fighters, fighter => Assert.Equal(fighter.Team, fight.Arena.SideOf(fighter.Cell)));
        Assert.Equal(2, fight.Fighters.Select(fighter => fighter.Cell).Distinct().Count());
    }

    [Theory]
    [InlineData(0, 0)]                                   // even from the same place
    [InlineData(0, 1)]
    [InlineData(0, 25)]                                  // and from out of the ground of the other
    public void There_is_room_for_everybody_wherever_they_come_from(int one, int other)
    {
        Challenger[] crowd = [.. Enumerable.Range(2, 6).Select(id => Beast(-id, other, 10))];
        var fight = new Fight(7, new Arena(new Place(1, one, 0, 0), null), [Beast(-1, one, 10)], crowd, new HandClock(), _ => Task.CompletedTask);
        Assert.Equal(7, fight.Fighters.Select(fighter => fighter.Cell).Distinct().Count());
        Assert.All(fight.Fighters, fighter => Assert.Equal(fighter.Team, fight.Arena.SideOf(fighter.Cell)));
    }

    [Fact]
    public void A_spell_goes_as_far_and_as_often_as_it_may()
    {
        FightSpell line = Bite with { MaxRange = 4, Cost = 1, InLineOnly = true, PerTurn = 3, PerTarget = 2 };
        FightSpell rare = Bite with { Uid = 2, MaxRange = 4, Cost = 1, Cooldown = 2 };
        Fight fight = Of(Beast(-1, 0, 10, line, rare), Beast(-2, 3, 1000));
        Fighter self = fight.Fighters[0];
        self.Cell = new Cell(0, 0, 0);
        self.Rest();
        self.StartTurn();
        Cell ahead = new(4, 0, 0), beside = new(0, 4, 0);
        Assert.False(fight.CanCast(self, line, self.Cell, new Cell(5, 0, 0)));
        Assert.False(fight.CanCast(self, line, self.Cell, new Cell(1, 1, 0)));
        Assert.True(fight.Cast(self, line, ahead));
        Assert.True(fight.Cast(self, line, ahead));
        Assert.False(fight.Cast(self, line, ahead));     // no more at the same one
        Assert.True(fight.Cast(self, line, beside));
        Assert.False(fight.Cast(self, line, beside));    // no more in the turn
        Assert.True(fight.Cast(self, rare, beside));
        Assert.Equal(2, self.ActionPoints);
        self.Rest();
        self.StartTurn();
        Assert.False(fight.Cast(self, rare, beside));
        self.Rest();
        self.StartTurn();
        Assert.True(fight.Cast(self, rare, beside));
    }

    /// <summary>As the client itself put four of them in order.</summary>
    [Fact]
    public void The_sides_take_turns_from_the_faster_one()
    {
        Challenger Who(long id, int level, int initiative) => Beast(id, id > 0 ? 0 : 5, 10) with { Level = level, Initiative = initiative };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, 6, 0)],
            [Who(-2000020, 3, 8), Who(-2000022, 3, 12), Who(-2000021, 3, 12)], new HandClock(), _ => Task.CompletedTask);
        Assert.Equal([-2000021L, 1L, -2000022L, -2000020L], TurnOrder.Of(fight, fight.Fighters).Select(each => each.Id));
    }

    [Theory]
    [InlineData(1, FightKind.Monsters, -2, -1)]
    [InlineData(2, FightKind.Monsters, -1, -2)]
    [InlineData(1, FightKind.Duel, -1, -2)]
    [InlineData(2, FightKind.Duel, -2, -1)]
    public void Between_equals_the_number_of_the_fight_decides(int number, FightKind kind, long first, long second)
    {
        var fight = new Fight(number, new Arena(new Place(1, 0, 0, 0), null), [Beast(-1, 0, 10)], [Beast(-2, 3, 10)],
            new HandClock(), _ => Task.CompletedTask) { Kind = kind };
        Assert.Equal([first, second], TurnOrder.Of(fight, fight.Fighters).Select(each => each.Id));
    }

    [Fact]
    public void Nobody_walks_through_another_nor_farther_than_it_can()
    {
        Fight fight = Of(Beast(-1, 0, 10), Beast(-2, 4, 10));
        Fighter self = fight.Fighters[0], other = fight.Fighters[1];
        (self.Cell, other.Cell) = (new Cell(0, 0, 0), new Cell(2, 0, 0));
        Assert.True(fight.Walk(self, [.. Enumerable.Range(0, 6).Select(x => new Cell(x, 0, 0))]));
        Assert.Equal((new Cell(1, 0, 0), 2), (self.Cell, self.MovementPoints));
        Assert.True(fight.Walk(self, [.. Enumerable.Range(0, 6).Select(y => new Cell(1, y, 0))]));
        Assert.Equal((new Cell(1, 1, 0), 0), (self.Cell, self.MovementPoints));                   // and going away from the other one costs one more
        Assert.False(fight.Walk(self, [self.Cell, new Cell(1, 2, 0)]));
    }

    [Fact]
    public void A_monster_and_a_player_are_told_apart_in_their_sheets()
    {
        var sheet = new FighterSheet(-5, ActorKind.Monster, 0, 4015, new Cell(1, 2, 3), 1, 1071, 9) { Level = 12 };
        byte[] monster = sheet.Pack(), player = (sheet with { Kind = ActorKind.Player }).Pack();
        Assert.Equal(player.Length + 2, monster.Length); // level and states, instead of an empty list
        Assert.Equal(0, BinaryPrimitives.ReadInt16BigEndian(monster.AsSpan(^2)));
        Assert.Equal(0, BinaryPrimitives.ReadInt16BigEndian(player.AsSpan(^2)));
        byte[] lowered = (sheet with { Kind = ActorKind.Player, IsLowered = true }).Pack();
        Assert.Equal(player[..^2], lowered[..^2]);
        Assert.Equal(12, BinaryPrimitives.ReadInt16BigEndian(lowered.AsSpan(^2)));
    }

    [Fact]
    public void The_edge_of_a_fight_has_nobody_elses_number()
    {
        Fight fight = Of(Beast(-1, 0, 10), Beast(-2, 3, 10));
        var creation = new FightCreation(
            7, FightKind.Monsters, fight.Arena.Describe([]), new FightTimeline(0, 0, [], -1), [], 1, -2);
        var writer = new WireWriter();
        creation.Write(writer);
        const int upToTheEdge = 4 + 1 + 8 + 8;
        Assert.True(BinaryPrimitives.ReadInt64BigEndian(writer.ToArray().AsSpan(upToTheEdge)) > uint.MaxValue);
    }
}
