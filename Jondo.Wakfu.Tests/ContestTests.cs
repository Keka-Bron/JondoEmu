using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>Ogrest, Rushu and Nox: nobody has to beat them, what is done to them in so many rounds is the score, and what they leave goes by it.</summary>
public sealed class ContestTests
{
    private const int Ogrest = 131, Rushu = 181, Nox = 203, Excarnus = 4;

    private static DungeonRun Into(int dungeon, int stasis = Stasis.Normal, bool competitive = false) =>
        DungeonRun.Into(Dungeon.All(MapTests.Client!)[dungeon], stasis, competitive)!;

    private static Challenger Player(long id, int level) =>
        new(id, ActorKind.Player, 8, level, new Place(1, 0, 0, 0)) { Health = 2_000_000_000, ActionPoints = 6, MovementPoints = 3 };

    /// <summary>A fight with one of them as the client has it, with all that it always is.</summary>
    private static (Fight Fight, List<IToClient> Told, Task<FightResult> Ends, HandClock Clock) Against(int dungeon, params Challenger[] players) => Against(null, dungeon, null, players);

    private static (Fight Fight, List<IToClient> Told, Task<FightResult> Ends, HandClock Clock) Against(Action<IToClient>? hears, int dungeon, AwakeStele? stele, params Challenger[] players)
    {
        string folder = MapTests.Client!;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        Monster boss = kinds[Contest.Of(dungeon)!.Boss];
        List<IToClient> told = [];
        var ends = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new HandClock();
        var spells = new FightSpells(new SpellBook(folder), kinds);
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), players,
            [spells.Of(boss, boss.MinLevel, -2, new Place(1, 9, 0, 0))], clock, result => { ends.TrySetResult(result); return Task.CompletedTask; })
            { DungeonRun = Into(dungeon) with { Stele = stele }, Being = spells.Being, Laid = LaidFor(dungeon, spells), Overheard = hears ?? told.Add, Burying = TimeSpan.Zero, Lots = new Random(3) };
        return (fight, told, ends.Task, clock);
    }

    /// <summary>What lies on the ground of the room of a boss, about the middle of the ground of these fights.</summary>
    private static IReadOnlyList<(FightSpell Area, int X, int Y)> LaidFor(int dungeon, FightSpells spells)
    {
        string folder = MapTests.Client!;
        MonsterArea room = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder).AreasOf(Dungeon.All(folder)[dungeon].World)[^1];
        return [.. room.Laid.Select(thing => (spells.Ground(thing.Area)!, thing.X - (int)room.Laid.Average(each => each.X), thing.Y - (int)room.Laid.Average(each => each.Y)))];
    }

    /// <summary>
    /// The sixteen vestiges of Rushu are on the ground from the first turn on, each of its kind. He takes four of them as the fight begins and four more every
    /// five rounds, and does away with everybody when he finds none: without them nobody was left in the fifth round.
    /// </summary>
    [Fact]
    public async Task Rushu_finds_his_vestiges_and_spares_the_players()
    {
        if (MapTests.Client is null)
            return;
        int[] kinds = [1650, .. Enumerable.Range(1652, 15)];
        Fight fight = null!;
        List<int> found = [];
        List<int> carried = [];
        void Hear(IToClient what)
        {
            if (what is not FightRound { Round: var round })
                return;
            if (round == 1)
                found.AddRange(fight.Zones.Select(zone => zone.Row.Id).Order());
            else if (round % 5 == 1)
                carried.Add(Enumerable.Range(7011, 15).Prepend(6998).Count(state => fight.Fighters[^1].InState(state) is not null));
        }
        (fight, _, var ends, var clock) = Against(Hear, Rushu, null, Player(1, 245));
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        FightResult result = await clock.UntilAsync(ends, TimeSpan.FromSeconds(1)).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(kinds, found);
        Assert.Equal(21, result.Rounds);
        Assert.Equal([8, 12, 16, 16], carried);                 // those he has now and those he has had
    }

    /// <summary>
    /// The cube of Nox and its five batteries come where their marks are as the first round begins, each of the eleven artifacts of the allies is there for that round alone, and
    /// whoever goes on to one has it.
    /// </summary>
    [Fact]
    public async Task Nox_has_his_cube_and_the_allies_their_artifacts()
    {
        const int cube = 5786, battery = 5783, sword = 2063, hasSword = 9002, shocks = 8973;    // by it the client knows how to draw a battery
        if (MapTests.Client is null)
            return;
        Fight fight = null!;
        List<(int Round, int[] Ground, int Cubes, int Batteries, bool Sword)> seen = [];
        void Hear(IToClient what)
        {
            if (what is FighterTurnStart && seen.Count < 1 || what is FightRound { Round: 3 })
                seen.Add((fight.Round, [.. fight.Zones.Select(zone => zone.Row.Id).Where(id => id is >= 2057 and <= 2067).Order()],
                    fight.Fighters.Count(each => each.Who.Breed == cube), fight.Fighters.Count(each => each.Who.Breed == battery && each.InState(shocks) is not null), fight.Fighters[0].InState(hasSword) is not null));
        }
        (fight, _, _, var clock) = Against(Hear, Nox, null, Player(1, 245) with { Place = new Place(1, 30, 30, 0) });
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        for (int i = 0; i < 300 && seen.Count < 2; i++)
            clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(Enumerable.Range(2057, 11), seen[0].Ground);
        Assert.Equal((1, 1, 5), (seen[0].Round, seen[0].Cubes, seen[0].Batteries));
        Assert.Equal((3, 1, 5), (seen[1].Round, seen[1].Cubes, seen[1].Batteries));
        Assert.Empty(seen[1].Ground);

        bool has = false;
        void Goes(IToClient what)
        {
            has |= what is FighterTurnEnd && fight.Fighters[0].InState(hasSword) is not null;
            if (what is FighterTurnReady && fight.Round == 1)
                fight.Fighters[0].Cell = fight.Zones.First(zone => zone.Row.Id == sword).Cell;
        }
        (fight, _, _, clock) = Against(Goes, Nox, null, Player(1, 245) with { Place = new Place(1, 30, 30, 0) });
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        for (int i = 0; i < 150 && !has; i++)
            clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(has);
    }

    [Theory]
    [InlineData(Ogrest, 2305, 1)]
    [InlineData(Rushu, 2479, 1)]
    [InlineData(Nox, 2666, 1)]
    public void A_boss_that_is_scored_stays_at_one_health_and_its_score_goes_on(int dungeon, int scene, int at)
    {
        if (MapTests.Client is null)
            return;
        var (fight, told, _, _) = Against(dungeon, Player(1, 245));
        (Fighter me, Fighter boss) = (fight.Fighters[0], fight.Fighters[1]);
        foreach (FightSpell passive in boss.Who.Passives)
            new SpellRun(fight, passive).Stand(boss);
        long before = fight.Score;
        boss.SetHealth(1000, most: false);
        SpellEffect blow = Does(EffectKind.FireDamage, EffectTargets.Enemies, 1);
        int Strike(int amount) => fight.Hurt(me, boss, blow, amount, new Happening(new HashSet<int>(), me, boss) { Effect = blow });

        Assert.Equal(400, Strike(400));
        Assert.Equal((600, 400L), (boss.Health, fight.Score - before));
        Assert.Equal(5000, Strike(5000));                // the client is told all of it, and what it sets off goes by all of it
        Assert.Equal((1, true, 5400L), (boss.Health, boss.Alive, fight.Score - before));
        Assert.Equal(700, Strike(700));                  // there is no more to take, and it still counts
        Assert.Equal((1, true, 6100L), (boss.Health, boss.Alive, fight.Score - before));

        // Without this the client counts down to nothing, and shows a boss of no health that goes on.
        Assert.Contains(told.OfType<EffectApplication>(), each => each.Effect is { Kind: EffectAction.LeastHealth, TargetId: var whom, Value: 1 } && whom == boss.Id);
        SceneMoment last = told.OfType<SceneMoment>().Last();
        Assert.Equal((scene, fight.Score), (last.Scene, last.Given[at]));
    }

    /// <summary>Who is still standing has won against Ogrest. Rushu and Nox end it themselves in their last round, by the effects that the client has of them: for who has the score.</summary>
    [Theory]
    [InlineData(Ogrest, 20, 0, true)]
    [InlineData(Rushu, 21, 2_999_999, false)]
    [InlineData(Rushu, 21, 3_000_000, true)]
    [InlineData(Nox, 11, 2_999_999, false)]
    [InlineData(Nox, 11, 3_000_000, true)]
    [InlineData(Nox, 13, 3_999_999, false, 2)]
    [InlineData(Nox, 13, 4_000_000, true, 2)]
    public async Task Whoever_is_standing_after_the_last_round_has_won_with_the_score(int dungeon, int rounds, int score, bool won, int steps = 0)
    {
        const int spared = 1255;                         // as Ogrest begins his last turn he does away with whoever is not on one of these cells
        if (MapTests.Client is null)
            return;
        Fight fight = null!;
        Contest contest = Contest.Of(dungeon)!;
        bool reached = false;
        List<IToClient> told = [];
        void Hear(IToClient what)
        {
            told.Add(what);
            if (what is FightRound { Round: 20 } && fight.Zones.FirstOrDefault(zone => zone.Row.Id == spared) is { } safe)
                fight.Fighters[0].Cell = safe.Cell;
            if (what is FightRound { Round: 2 } && score > 0)
            {
                Strike(fight, score);
                reached = fight.Scored!.InState(contest.Reached) is not null;
            }
        }
        (fight, _, var ends, var clock) = Against(Hear, dungeon, new AwakeStele(40, [], []) { Tiers = steps },
            dungeon == Rushu ? Player(1, 245) : Player(1, 245) with { Kind = ActorKind.Monster, Breed = 17 });      // nobody moves it, and the others do away with a player who stays
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        Fighter boss = fight.Scored!;
        FightResult result = await clock.UntilAsync(ends, TimeSpan.FromSeconds(1)).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal((rounds, won), (result.Rounds, result.Winners.Any(each => each.Id == 1)));
        Assert.Equal(won && contest.Reached != 0, reached);
        if (dungeon == Rushu)
            Assert.Equal(!reached, boss.Alive);          // then it is he who falls
        Assert.Contains(told.OfType<SceneMoment>(), each => each.Moment == contest.Shows);
    }

    /// <summary>The last thing that the client has them do: away with the players, or with the boss himself and all of his once the score has been reached.</summary>
    [Theory]
    [InlineData(Rushu, 324490, false)]
    [InlineData(Rushu, 324490, true)]
    [InlineData(Nox, 402279, false)]
    [InlineData(Nox, 402279, true)]
    public void They_end_it_themselves(int dungeon, int ending, bool reached)
    {
        if (MapTests.Client is null)
            return;
        var (fight, _, _, _) = Against(dungeon, Player(1, 245), Player(2, 245));
        Fighter boss = fight.Scored!;
        foreach (FightSpell passive in boss.Who.Passives)
            new SpellRun(fight, passive).Stand(boss);
        Strike(fight, reached ? 3_000_000 : 2_999_999);
        var rules = boss.Who.Passives.Select(passive => passive with { Effects = [.. new[] { passive.EffectOf(ending) }.OfType<SpellEffect>()] }).First(passive => passive.Effects.Count > 0);
        new SpellRun(fight, rules).Go(boss, boss.Cell);
        Assert.Equal((!reached, reached, reached), (boss.Alive, fight.Fighters[0].Alive, fight.Fighters[1].Alive));
    }

    private static void Strike(Fight fight, int amount)
    {
        SpellEffect blow = Does(EffectKind.FireDamage, EffectTargets.Enemies, 1);
        (Fighter me, Fighter boss) = (fight.Fighters[0], fight.Scored!);
        fight.Hurt(me, boss, blow, amount, new Happening(new HashSet<int>(), me, boss) { Effect = blow });
    }

    /// <summary>A hundredth more of what Ogrest and Rushu do, and half a hundredth of what the players find, for every 50,000 of score; for Nox only what they find, as in the client.</summary>
    [Theory]
    [InlineData(Ogrest, true)]
    [InlineData(Rushu, true)]
    [InlineData(Nox, false)]
    public void Both_sides_grow_with_the_score(int dungeon, bool hardens)
    {
        if (MapTests.Client is null)
            return;
        var (fight, _, _, _) = Against(dungeon, Player(1, 186), Player(2, 186));
        Fighter boss = fight.Scored!;
        int before = boss.Stat(FighterStat.DamageInflicted);
        void Are(int levels)
        {
            Assert.Equal(hardens ? levels : 0, boss.Stat(FighterStat.DamageInflicted) - before);
            Assert.All(fight.Fighters.Take(2), player => Assert.Equal(levels / 2, player.Stat(FighterStat.DropRate)));
        }

        Strike(fight, 49_999);
        Are(0);
        Strike(fight, 1);
        Are(1);
        Strike(fight, 249_000);                          // five steps at once
        Are(5);
        Strike(fight, 9_701_000);
        Are(200);                                        // ten million: twice what they would find
    }

    /// <summary>What a player says of Ogrest, a fifth more for each bracket of levels over that of his place, by the states that the client has for it.</summary>
    [Theory]
    [InlineData(Ogrest, 186, 0)]
    [InlineData(Ogrest, 200, 0)]
    [InlineData(Ogrest, 201, 20)]
    [InlineData(Ogrest, 215, 20)]
    [InlineData(Ogrest, 216, 40)]
    [InlineData(Ogrest, 230, 40)]
    [InlineData(Ogrest, 231, 60)]
    [InlineData(Ogrest, 245, 60)]
    [InlineData(Rushu, 230, 0)]
    [InlineData(Rushu, 245, 0)]
    [InlineData(Nox, 245, 0)]
    public void They_hit_harder_and_leave_more_the_higher_the_level_of_the_highest(int dungeon, int level, int more)
    {
        if (MapTests.Client is null)
            return;
        var (fight, _, _, _) = Against(dungeon, Player(1, 186), Player(2, level));
        Fighter boss = fight.Fighters[^1];
        int before = boss.Stat(FighterStat.DamageInflicted);
        typeof(Fight).GetMethod("OpenContest", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(fight, null);
        Assert.Equal(more, boss.Stat(FighterStat.DamageInflicted) - before);
        Assert.All(fight.Fighters.Take(2), player => Assert.Equal((more / 2, 0), (player.Stat(FighterStat.DropRate), player.Stat(FighterStat.DamageInflicted))));
        Assert.Equal(dungeon == Ogrest ? 1 : 0, boss.Lasting.Count(each => each.State is { Id: >= 5003 and <= 5008 }));
    }

    /// <summary>All that Rushu does is a fifth more against who is over the level of his place, apart from his "damage inflicted": by a player.</summary>
    [Theory]
    [InlineData(Rushu, 230, 100)]
    [InlineData(Rushu, 231, 120)]
    [InlineData(Rushu, 245, 120)]
    [InlineData(Ogrest, 245, 100)]
    [InlineData(Nox, 245, 100)]
    public void Rushu_is_stronger_against_the_highest(int dungeon, int level, int strength)
    {
        if (MapTests.Client is null)
            return;
        var (fight, _, _, _) = Against(dungeon, Player(1, 186), Player(2, level));
        typeof(Fight).GetMethod("OpenContest", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(fight, null);
        Assert.Equal(strength, fight.Scored!.Who.Strength);
    }

    /// <summary>Each step of his stele is a round more against Nox: its state goes up to ten.</summary>
    [Theory]
    [InlineData(0, 11)]
    [InlineData(3, 14)]
    [InlineData(10, 21)]
    public void The_stele_of_Nox_makes_the_fight_longer(int steps, int rounds)
    {
        if (MapTests.Client is null)
            return;
        var (fight, _, _, _) = Against(null, Nox, new AwakeStele(40, [], []) { Tiers = steps }, Player(1, 245));
        typeof(Fight).GetMethod("OpenContest", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(fight, null);
        Assert.Equal(rounds, fight.Contest!.RoundsWith(fight.Scored!));
    }

    /// <summary>
    /// By the code of the client: it does not ask how hard these are to be, and its window has the competition ticked for good for them and for those that its
    /// table says; but nobody is lowered in these, and the drops "only in competition" are among theirs.
    /// </summary>
    [Fact]
    public void How_each_ultimate_boss_is_gone_in_to()
    {
        if (MapTests.Client is not { } folder)
            return;
        foreach (int dungeon in new[] { Ogrest, Rushu, Nox })
        {
            DungeonRun run = Into(dungeon, stasis: 7);
            Assert.Equal((Stasis.Normal, true, 245), (run.Level, run.Competitive, run.LevelOf(245)));
            Assert.Equal((0, false), (run.Sheet.MaxLevel, run.Sheet.Available));
            Assert.Equal(Stasis.Normal, run.Changed(1).Level);
            Assert.False(DungeonRun.MayChange([run], 1));
        }

        DungeonRun excarnus = Into(Excarnus, stasis: 7);
        Assert.Equal((7, true, 80, 70), (excarnus.Level, excarnus.Competitive, excarnus.LevelOf(245), excarnus.LevelOf(70)));
        Assert.Equal((80, true), (excarnus.Sheet.MaxLevel, excarnus.Sheet.Available));

        // Every one of them alone in its room is of one sort or of the other.
        var all = Dungeon.All(folder);
        var kinds = Monster.All(folder);
        Dungeon[] ultimate = [.. all.Values.Where(dungeon => dungeon.Monsters.Count == 1 && kinds[dungeon.Monsters[0]].IsUltimate)];
        Assert.True(ultimate.Length >= 14);
        Assert.All(ultimate, dungeon => Assert.True(dungeon.AlwaysCompetitive != dungeon.IsScored));
        Assert.All(ultimate, dungeon => Assert.Equal(dungeon.IsScored, Contest.Of(dungeon.Id) is not null));
    }

    /// <summary>Rushu waits where the client's own scene has him leap down to, on the ground of the players, and not up on the ledge of his throne.</summary>
    [Fact]
    public void Rushu_waits_where_he_is_seen()
    {
        if (MapTests.Client is not { } folder)
            return;
        var dungeons = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);
        MonsterArea area = Assert.Single(dungeons.AreasOf(1332), one => one.Boss == 5306);
        Assert.Equal((-49, 7), (area.X, area.Y));
        Assert.Contains(area.Ground, cell => (cell.X, cell.Y, cell.Altitude) == (-49, 7, -4));
        Assert.All(area.Ground, cell => Assert.InRange(cell.Altitude, -10, 5));
    }

    /// <summary>The stele of Nox begins hidden, and what only comes by a stele is all that depends on anything in what he leaves.</summary>
    [Fact]
    public void Nox_has_his_stele_at_hand()
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldElement stone = Assert.Single(new WorldElements(folder).Of(1435).Values, element => element.Kind == ElementKind.Stele);
        Assert.False(stone.Visible);
        Assert.True(Scenery.IsShown(stone));
        Stele stele = Stele.All(folder)[int.Parse(stone.Parameter)];
        Assert.True(SteleHandler.Accepts(stele, Into(Nox)));
        Assert.Equal(10, stele.Trials.Count);
        var drops = Monster.All(folder)[5664].Drops;
        Assert.Contains(drops, drop => drop.Stele);
        Assert.All(drops, drop => Assert.Equal(0, drop.Score));
    }

    /// <summary>The steps of the client's own table: the first thing of Ogrest is for a million, and none of Nox asks for any score.</summary>
    [Theory]
    [InlineData(4378, 999_999, 0)]
    [InlineData(4378, 1_000_000, 16)]
    [InlineData(4378, 1_500_000, 28)]
    [InlineData(5306, 2_999_999, 0)]
    [InlineData(5306, 3_000_000, 9)]
    [InlineData(5306, 10_000_000, 71)]
    public void What_may_be_left_goes_by_the_score(int boss, long score, int lines)
    {
        if (MapTests.Client is not { } folder)
            return;
        Assert.Equal(lines, Monster.All(folder)[boss].Drops.Count(drop => !drop.Only.HasFlag(DropPlace.Competitive) && Loot.Allows(drop, new DungeonRun(Dungeon.All(folder)[Ogrest]), rift: false, score)));
    }
}
