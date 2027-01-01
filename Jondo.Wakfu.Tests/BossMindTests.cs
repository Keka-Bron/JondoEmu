using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

public sealed class BossMindTests
{
    [Fact]
    public void Maine_Cooyne_can_infest_two_enemies_after_approaching()
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(312, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var boss = deck.Of(Monster.All(folder)[1816], 10, -1, here);
        var foe = new Challenger(1, ActorKind.Player, 1, 10, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [boss], [foe, foe with { Id = 2 }],
            new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        var cat = fight.Fighters[0];
        cat.Cell = new Cell(0, 0, 0);
        fight.Fighters[1].Cell = new Cell(3, 0, 0);
        fight.Fighters[2].Cell = new Cell(4, 0, 0);
        MonsterMind.Play(fight, cat);
        Assert.NotEqual(new Cell(0, 0, 0), cat.Cell);
        Assert.All(fight.Fighters.Skip(1), f => Assert.True(f.InState(1202)?.Level is 8 or 10));
    }

    [Theory]
    [InlineData(1, 25, true)]
    [InlineData(2, 70, true)]
    [InlineData(2, 100, false)]
    [InlineData(3, 25, false)]
    public void White_Bow_Meow_heals_wounded_allies_in_the_ring_only(int distance, int health, bool heals)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(312, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var white = deck.Of(Monster.All(folder)[2617], 4, -1, here) with { MovementPoints = 0 };
        var friend = new Challenger(-2, ActorKind.Monster, 2616, 4, here) { Health = 100 };
        var foe = new Challenger(1, ActorKind.Player, 1, 10, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [white, friend, friend with { Id = -3 }], [foe],
            new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        Fighter cat = fight.Fighters[0], ally = fight.Fighters[1], other = fight.Fighters[2], enemy = fight.Fighters[3];
        cat.Cell = new Cell(0, 0, 0);
        ally.Cell = new Cell(-distance, 0, 0);
        other.Cell = new Cell(0, 3, 0);
        enemy.Cell = new Cell(1, 0, 0);
        ally.Rise(health);
        other.Rise(10);
        enemy.Rise(500);
        MonsterMind.Play(fight, cat);
        var meow = white.Spells.Single(s => s.Id == 2794);
        Assert.Equal(heals, !cat.HasLeft(meow, cat.Cell));
        Assert.Equal(heals, ally.Health > health);
        Assert.Equal(10, other.Health);
        Assert.True(enemy.Health <= 500);
        if (!heals) Assert.True(enemy.Health < 500);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Maine_Cooyne_infests_enemies_in_the_ring_only(int distance, bool infests)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(312, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var boss = deck.Of(Monster.All(folder)[1816], 10, -1, here) with { MovementPoints = 0 };
        var friend = new Challenger(-2, ActorKind.Monster, 2616, 4, here) { Health = 100 };
        var foe = new Challenger(1, ActorKind.Player, 1, 10, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [boss, friend], [foe, foe with { Id = 2 }],
            new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        Fighter cat = fight.Fighters[0], ally = fight.Fighters[1], target = fight.Fighters[2], outside = fight.Fighters[3];
        cat.Cell = new Cell(0, 0, 0);
        ally.Cell = new Cell(-1, 0, 0);
        target.Cell = new Cell(distance, 0, 0);
        outside.Cell = new Cell(0, 3, 0);
        MonsterMind.Play(fight, cat);
        Assert.Equal(infests, target.InState(1202) is not null);
        Assert.Null(outside.InState(1202));
        Assert.Null(ally.InState(1202));
        Assert.Null(cat.InState(1202));
        var fleas = boss.Spells.Single(s => s.Id == 2784);
        Assert.Equal(infests, !cat.HasLeft(fleas, cat.Cell));
        if (!infests) return;
        Assert.True(target.InState(1202)?.Level is 8 or 10);
        for (int turn = 1; turn <= fleas.Cooldown; turn++)
        {
            cat.StartTurn();
            Assert.Equal(turn == fleas.Cooldown, cat.HasLeft(fleas, cat.Cell));
        }
    }

    [Fact]
    public void Flexington_hits_three_lanes_and_cannot_deploy_into_a_narrow_corridor()
    {
        if (MapTests.Client is not { } folder) return;
        var kinds = Monster.All(folder);
        var origin = new Place(1373, 0, 0, 0);
        var spells = new FightSpells(new SpellBook(folder), kinds);
        var player = new Challenger(1, ActorKind.Player, 1, 230, origin) { Health = 5000000 };
        var monster = spells.Of(kinds[5400], 238, -1, origin);
        var (dx, dy) = EffectArea.Step(1);
        var arena = new Arena(origin, null, shut: (x, y) => x * dx + y * dy < -2 && x * dy != y * dx);
        var fight = new Fight(1, arena, [.. Enumerable.Range(1, 6).Select(id => player with { Id = id })],
            [monster], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(4) };
        var boss = fight.Fighters.Single(f => f.Who.Breed == 5400);
        boss.Cell = new Cell(0, 0, 0);
        boss.Direction = 1;
        for (int i = -2; i <= 2; i++)
            fight.Fighters[i + 2].Cell = new Cell(3 * dx - i * dy, 3 * dy + i * dx, 0);
        var far = fight.Fighters[5];
        far.Cell = new Cell(-7 * dx, -7 * dy, 0);
        Assert.Equal(far.Cell, arena.At(far.Cell.X, far.Cell.Y));
        for (int i = 0; i < 4; i++) fight.NewRound();
        boss.StartTurn();
        boss.ActionPoints = boss.MovementPoints = 0;
        MonsterMind.Play(fight, boss);
        Assert.Equal(1, boss.CastsBy(4).ThisTurn.GetValueOrDefault(7683));
        Assert.False(boss.CastsBy(4).LastRound.ContainsKey(7638));
        Assert.Equal(new Cell(0, 0, 0), boss.Cell);
        for (int i = 0; i < 6; i++)
            Assert.Equal(i is >= 1 and <= 3, fight.Fighters[i].Health < fight.Fighters[i].MostHealth);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Flexington_can_deploy_to_a_distant_summon_only_on_scheduled_turns(int round, bool deploys)
    {
        if (MapTests.Client is not { } folder) return;
        var kinds = Monster.All(folder);
        var origin = new Place(1373, 0, 0, 0);
        var spells = new FightSpells(new SpellBook(folder), kinds);
        var player = new Challenger(1, ActorKind.Player, 1, 230, origin) { Health = 5000000 };
        var monster = spells.Of(kinds[5400], 238, -1, origin);
        var fight = new Fight(1, new Arena(origin, null), [player], [monster], new HandClock(), _ => Task.CompletedTask)
            { Lots = new Random(round) };
        var boss = fight.Fighters[1];
        var owner = fight.Fighters[0];
        boss.Cell = new Cell(0, 0, 0);
        boss.Direction = 1;
        owner.Cell = new Cell(3, 0, 0);
        var helper = new Challenger(0, ActorKind.Monster, 18, 230, origin) { Health = 5000000 };
        var summon = Assert.IsType<Fighter>(fight.Summon(owner, Does(EffectAction.Summon, EffectTargets.InArea, 18),
            helper, new Cell(-6, 0, 0), owner.Team, null));
        for (int i = 0; i < round; i++) fight.NewRound();
        boss.StartTurn();
        Assert.True(boss.ActionPoints > 0);
        MonsterMind.Play(fight, boss);
        var casts = boss.CastsBy(round);
        Assert.Equal(1, casts.ThisTurn.GetValueOrDefault(7683));
        Assert.Equal(deploys, casts.LastRound.ContainsKey(7638));
        if (deploys) Assert.True(summon.Health < summon.MostHealth);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void Flexington_opens_in_his_existing_direction_at_every_stasis(int direction)
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[188];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 5400);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[5400], kinds[5400].MinLevel, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 230, origin) { Health = 50000000 };
        for (int level = 1; level <= Stasis.Highest; level++)
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, false));
            var fight = new Fight(1, new Arena(origin, null), [player, player with { Id = 2 }],
                challengers.Of(group, run), new HandClock(), _ => Task.CompletedTask)
                { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level) };
            var boss = fight.Fighters.Single(f => f.Who.Breed == 5400);
            var (dx, dy) = EffectArea.Step(direction);
            var front = fight.Fighters[0];
            var behind = fight.Fighters[1];
            front.Cell = new Cell(3 * dx, 3 * dy, 0);
            behind.Cell = new Cell(-6 * dx, -6 * dy, 0);
            for (int round = 1; round <= 6; round++)
            {
                fight.NewRound();
                boss.StartTurn();
                // Reset the starting geometry to isolate timing and target selection.
                boss.Cell = new Cell(0, 0, 0);
                boss.Direction = direction;
                boss.ActionPoints = boss.MovementPoints = 0;
                long before = front.Health, rear = behind.Health;
                MonsterMind.Play(fight, boss);
                Assert.Equal(1, boss.CastsBy(fight.Round).ThisTurn.GetValueOrDefault(7683));
                Assert.True(front.Health < before, $"S{level} T{round} {before} -> {front.Health}");
                if (round is 4 or 6)
                {
                    Assert.True(behind.Health < rear, $"S{level} T{round} {boss.Cell} {rear} -> {behind.Health}");
                    Assert.InRange(Arena.Distance(boss.Cell, behind.Cell), 2, 3);
                }
                else
                {
                    Assert.Equal(rear, behind.Health);
                    Assert.Equal(new Cell(0, 0, 0), boss.Cell);
                }
            }
        }
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(1, true, false)]
    [InlineData(1, true, true)]
    public void Vault_golem_releases_the_glob_only_at_one_health(int hp, bool exposed, bool reform)
    {
        if (MapTests.Client is not { } folder) return;
        var origin = new Place(855, 0, 0, 0);
        var kinds = Monster.All(folder);
        var deck = new FightSpells(new SpellBook(folder), kinds);
        var monster = deck.Of(kinds[3121], 150, -1, origin);
        var player = new Challenger(1, ActorKind.Player, 1, 145, origin) { Health = 50000 };
        var fight = new Fight(1, new Arena(origin, null), [monster], [player], new HandClock(), _ => Task.CompletedTask)
            { Being = Challengers.From(folder).BeingIn, Lots = new Random(855) };
        var shell = fight.Fighters[0];
        shell.Cell = new Cell(0, 0, 0);
        fight.Fighters[1].Cell = new Cell(3, 0, 0);
        foreach (var passive in monster.Passives) new SpellRun(fight, passive).Stand(shell);
        var hero = fight.Fighters[1];
        var blow = Does(EffectAction.KnockOut, EffectTargets.InArea);
        fight.Hurt(hero, shell, blow, hp == 1 ? shell.Health + 100 : shell.Health - hp,
            new Happening(new HashSet<int>(), hero, shell) { Effect = blow });
        Assert.Equal(hp, shell.Health);
        fight.Raise(FightEvent.TurnStart, shell);
        Assert.Equal(exposed, shell.InState(2982) != null);
        Assert.Equal(!exposed, shell.InState(2969) != null);
        Assert.Equal(exposed ? 1 : 0, fight.Fighters.Count(f => f.Who.Breed == 3170 && f.Present));
        if (!exposed) return;
        var glob = fight.Fighters.Single(f => f.Who.Breed == 3170);
        Assert.Equal(1, glob.DistanceTo(shell));
        Assert.Same(shell, glob.Summoner);
        if (reform)
        {
            var restore = glob.Who.Spells.Single(s => s.Id == 4473);
            for (int level = 1; level <= 4; level++)
            {
                Assert.Equal(level, shell.InState(2982)?.Level);
                Assert.Equal(level == 4, fight.CanCast(glob, restore, glob.Cell, shell.Cell));
                if (level < 4) fight.Raise(FightEvent.TurnStart, shell);
            }
            MonsterMind.Play(fight, glob);
            Assert.False(glob.Alive);
            Assert.True(shell.Health > 1);
            Assert.Null(shell.InState(2982));
            Assert.NotNull(shell.InState(2969));
            Assert.NotNull(shell.InState(2988));
            return;
        }
        fight.Kill(hero, glob, blow);
        Assert.False(glob.Alive);
        Assert.False(shell.Alive);
    }

    [Fact]
    public void Royal_piwi_quilt_buffs_only_the_flock_inside_the_circle_at_every_stasis_level()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[26];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 1187);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [
            new WorldMonster(-2, kinds[1187], kinds[1187].MinLevel, origin),
            new WorldMonster(-3, kinds[272], kinds[272].MinLevel, origin),
            new WorldMonster(-4, kinds[272], kinds[272].MinLevel, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 35, origin) { Health = 50000 };
        for (int level = 1; level <= Stasis.Highest; level++)
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, false));
            var fight = new Fight(1, new Arena(origin, null), [player, player with { Id = 2 }, player with { Id = 3 }],
                challengers.Of(group, run), new HandClock(), _ => Task.CompletedTask)
                { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level) };
            var boss = fight.Fighters.Single(f => f.Who.Breed == 1187);
            var allies = fight.Fighters.Where(f => f.Who.Breed == 272).ToArray();
            boss.Cell = new Cell(0, 0, 0);
            allies[0].Cell = new Cell(-2, -2, 0);
            allies[1].Cell = new Cell(-2, -3, 0);
            for (int i = 0; i < 3; i++) fight.Fighters[i].Cell = new Cell(1, i, 0);
            fight.NewRound();
            int block = allies[0].Stat(FighterStat.Block);
            int critical = allies[0].Stat(FighterStat.CriticalHit);
            MonsterMind.Play(fight, boss);
            Assert.Equal(block + 50, allies[0].Stat(FighterStat.Block));
            Assert.Equal(critical + 25, allies[0].Stat(FighterStat.CriticalHit));
            Assert.Equal(50, allies[0].InState(4456)?.Level);
            Assert.Equal(25, allies[0].InState(4457)?.Level);
            Assert.All(fight.Fighters.Where(f => f != allies[0]), f =>
            {
                Assert.Null(f.InState(4456));
                Assert.Null(f.InState(4457));
            });

            // Both states count the caster's turns, even if the ally acts first next round.
            fight.Age(boss, starting: false);
            fight.NewRound();
            fight.Age(allies[0], starting: true);
            fight.Age(allies[0], starting: false);
            Assert.Equal(block + 50, allies[0].Stat(FighterStat.Block));
            Assert.Equal(critical + 25, allies[0].Stat(FighterStat.CriticalHit));
            fight.Age(boss, starting: true);
            Assert.Null(allies[0].InState(4456));
            Assert.Null(allies[0].InState(4457));
            Assert.Equal(block, allies[0].Stat(FighterStat.Block));
            Assert.Equal(critical, allies[0].Stat(FighterStat.CriticalHit));
        }
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    public void Morfor_links_a_skeleton_and_only_knocks_out_touching_enemies_on_its_third_turn(int x, int y)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(1, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var kinds = Monster.All(folder);
        var boss = deck.Of(kinds[3216], 42, -1, here) with { MovementPoints = 0 };
        var friend = deck.Of(kinds[3212], 30, -2, here);
        var foe = new Challenger(1, ActorKind.Player, 1, 20, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [boss, friend], [foe, foe with { Id = 2 }],
            new HandClock(), _ => Task.CompletedTask);
        Fighter morfor = fight.Fighters[0], guard = fight.Fighters[1];
        morfor.Cell = new Cell(-4, 0, 0);
        guard.Cell = new Cell(0, 0, 0);
        fight.Fighters[2].Cell = new Cell(x, y, 0);
        fight.Fighters[3].Cell = new Cell(1, 1, 0);
        MonsterMind.Play(fight, morfor);
        Assert.Equal(100, guard.Armor);
        Assert.Equal(3, guard.InState(3122)?.Level);
        for (int turn = 1; turn <= 3; turn++)
        {
            guard.StartTurn();
            fight.Raise(FightEvent.TurnStart, guard);
            Assert.Equal(3 - turn, guard.InState(3122)?.Level ?? 0);
            Assert.Equal(turn < 3, fight.Fighters[2].Alive);
            Assert.True(fight.Fighters[3].Alive);
            Assert.True(guard.Alive);
        }
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public void Royal_piwi_keeps_four_AP_for_nearby_allies(int distance, bool helps)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(1, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var boss = deck.Of(Monster.All(folder)[1187], 40, -1, here) with { MovementPoints = 0 };
        var friend = new Challenger(-2, ActorKind.Monster, 87, 25, here) { Health = 100 };
        var foe = new Challenger(1, ActorKind.Player, 1, 20, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [boss, friend], [foe, foe with { Id = 2 }],
            new HandClock(), _ => Task.CompletedTask);
        Fighter bird = fight.Fighters[0], ally = fight.Fighters[1];
        bird.Cell = new Cell(0, 0, 0);
        ally.Cell = new Cell(-distance, 0, 0);
        fight.Fighters[2].Cell = new Cell(1, 0, 0);
        fight.Fighters[3].Cell = new Cell(0, 1, 0);
        MonsterMind.Play(fight, bird);
        var quilt = boss.Spells.Single(s => s.Id == 1507);
        Assert.Equal(helps, !bird.HasLeft(quilt, bird.Cell));
        Assert.Equal(helps, ally.InState(4456) is not null);
        Assert.Equal(helps, ally.InState(4457) is not null);
        Assert.Null(bird.InState(4456));
        Assert.All(fight.Fighters.Skip(2), enemy => Assert.Null(enemy.InState(4457)));
        Assert.Contains(fight.Fighters.Skip(2), enemy => enemy.Health < 1000);
        if (!helps) return;
        bird.StartTurn();
        Assert.False(bird.HasLeft(quilt, bird.Cell));
        bird.StartTurn();
        Assert.True(bird.HasLeft(quilt, bird.Cell));
    }

    [Theory]
    [InlineData(704, 50, 1, true)]
    [InlineData(4092, 39, 1, true)]
    [InlineData(704, 51, 1, false)]
    [InlineData(4092, 45, 2, false)]
    public void Frightened_tofu_escapes_once_at_turn_start(int breed, int hp, int distance, bool escapes)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(1, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var monster = deck.Of(Monster.All(folder)[breed], 16, -1, here) with { Health = 100 };
        var player = new Challenger(1, ActorKind.Player, 1, 20, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [monster], [player], new HandClock(), _ => Task.CompletedTask);
        var bird = fight.Fighters[0];
        var start = bird.Cell = new Cell(0, 0, 0);
        bird.Rise(hp);
        var enemy = fight.Fighters[1];
        enemy.Cell = new Cell(distance, 0, 0);
        foreach (var passive in monster.Passives) new SpellRun(fight, passive).Stand(bird);
        int ap = bird.ActionPoints;
        fight.Raise(FightEvent.TurnStart, bird);
        Assert.Equal(escapes ? ap - 2 : ap, bird.ActionPoints);
        if (!escapes)
        {
            Assert.Equal(start, bird.Cell);
            return;
        }
        Assert.InRange(bird.DistanceTo(start), 5, 8);
        Assert.True(bird.DistanceTo(enemy) > 1);
        for (int turn = 1; turn <= 3; turn++)
        {
            bird.Cell = start;
            bird.StartTurn();
            fight.Raise(FightEvent.TurnStart, bird);
            Assert.Equal(turn == 3, bird.Cell != start);
            Assert.Equal(turn == 3 ? ap - 4 : ap - 2, bird.ActionPoints);
        }
    }

    [Theory]
    [InlineData(4, 1, true)]
    [InlineData(5, 1, true)]
    [InlineData(6, 1, false)]
    [InlineData(704, 1, true)]
    [InlineData(704, 3, true)]
    [InlineData(4092, 3, true)]
    public void Tofus_strike_then_withdraw_but_the_chick_stays_close(int breed, int distance, bool retreats)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(1, 0, 0, 0);
        var kinds = Monster.All(folder);
        var bird = new FightSpells(new SpellBook(folder), kinds).Of(kinds[breed], kinds[breed].MaxLevel, -1, here);
        var player = new Challenger(1, ActorKind.Player, 1, 20, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [bird], [player], new HandClock(), _ => Task.CompletedTask);
        var tofu = fight.Fighters[0];
        var foe = fight.Fighters[1];
        tofu.Cell = new Cell(0, 0, 0);
        foe.Cell = new Cell(distance, 0, 0);
        MonsterMind.Play(fight, tofu);
        Assert.True(foe.Health < 1000);
        Assert.Equal(retreats, tofu.DistanceTo(foe) > distance);
        Assert.Equal(Fight.Towards(tofu.Cell, foe.Cell), tofu.Direction);       // it goes away, and does not give its back
        if (breed == 5)
        {
            var chick = Assert.Single(fight.Fighters, f => f.Summoner == tofu && f.Who.Breed == 6);
            Assert.True(chick.DistanceTo(foe) >= 4);
        }
    }

    [Theory]
    [InlineData(1259, 100, 1, false, false)]
    [InlineData(1259, 80, 1, false, true)]
    [InlineData(4101, 81, 1, false, false)]
    [InlineData(4101, 79, 1, false, true)]
    [InlineData(1259, 100, 2, true, false)]
    [InlineData(4101, 100, 2, true, false)]
    public void Royal_tofus_use_the_opening_crowd_and_current_health(int breed, int hp, int nearby, bool cry, bool tear)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(1, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var boss = deck.Of(Monster.All(folder)[breed], 23, -1, here) with { Health = 100, MovementPoints = 0 };
        var foe = new Challenger(1, ActorKind.Player, 1, 20, here) { Health = 1000 };
        var fight = new Fight(1, new Arena(here, null), [boss], [foe, foe with { Id = 2 }],
            new HandClock(), _ => Task.CompletedTask);
        Fighter bird = fight.Fighters[0];
        bird.Cell = new Cell(0, 0, 0);
        bird.Rise(hp);
        fight.Fighters[1].Cell = new Cell(1, 0, 0);
        fight.Fighters[2].Cell = new Cell(0, nearby == 2 ? 2 : 3, 0);
        MonsterMind.Play(fight, bird);
        Assert.Equal(cry, !bird.HasLeft(boss.Spells.Single(s => s.Id == 1155), bird.Cell));
        Assert.Equal(tear, !bird.HasLeft(boss.Spells.Single(s => s.Id == 5786), bird.Cell));
        Assert.True(fight.Fighters[1].Health < 1000);
        if (cry) Assert.Equal(3, fight.Fighters[1].Cell.X);
    }

    [Theory]
    [InlineData(44, 49, true)]
    [InlineData(44, 50, true)]
    [InlineData(44, 51, false)]
    [InlineData(4086, 40, true)]
    [InlineData(4086, 100, false)]
    [InlineData(5791, 50, true)]
    [InlineData(5791, 100, false)]
    public void Royal_gobballs_charge_before_walking_and_save_protection_for_low_health(int breed, int hp, bool shield)
    {
        if (MapTests.Client is not { } folder) return;
        var here = new Place(1, 0, 0, 0);
        var deck = new FightSpells(new SpellBook(folder));
        var boss = deck.Of(Monster.All(folder)[breed], 23, -1, here) with { Health = 100 };
        var foe = new Challenger(1, ActorKind.Player, 1, 20, here) { Health = 1000 };
        var ally = deck.Of(Monster.All(folder)[41], 10, -2, here);
        var fight = new Fight(1, new Arena(here, null), [boss, ally], [foe],
            new HandClock(), _ => Task.CompletedTask)
            { Against = new MonsterGroup(-3, new MonsterArea(1, 0, 0, 1, 1, [breed]) { Boss = breed }, []) };
        Fighter ram = fight.Fighters[0];
        ram.Cell = new Cell(0, 0, 0);
        ram.Rise(hp);
        fight.Fighters[1].Cell = new Cell(0, 3, 0);
        Fighter player = fight.Fighters[2];
        player.Cell = new Cell(4, 0, 0);
        MonsterMind.Play(fight, ram);
        Assert.Equal(shield, !ram.HasLeft(boss.Spells.Single(s => s.Id == 5781), ram.Cell));
        Assert.Equal(shield, fight.Fighters[1].InState(4401) is not null);
        Assert.False(ram.HasLeft(boss.Spells.Single(s => s.Id == 5775), player.Cell));
        Assert.Equal(1, ram.DistanceTo(player));
        Assert.True(player.Health < 1000);
    }

    private static FightSpell Scaled(int basis)
    {
        var group = Does(EffectAction.GroupByState, Enemy, 0, 0, 1, 0, 0, 0, 12, 0, 2, basis);
        var hit = Does(EffectKind.FireDamage, EffectTargets.InArea) with { Values = [new PerLevel(0, 3)] };
        return Spell(group) with { Inside = _ => [hit], PerTurn = 1 };
    }

    [Theory]
    [InlineData(0, 0, 100, 6)]
    [InlineData(1, 0, 97, 4)]
    [InlineData(1, 2, 85, 4)]
    public void A_state_scaled_attack_has_its_base_level_before_the_first_stack(int basis, int stacks, int hp, int ap)
    {
        var spell = Scaled(basis);
        var (fight, me, target) = Face(spell);
        if (stacks > 0)
            target.Lasting.Add(new Lasting(1, spell.Effects[0], me, target, -1) { State = new SpellState(12, 3), Level = stacks });
        Assert.Equal(ap < 6, new SpellRun(fight, spell).CanAffect(me, target));
        MonsterMind.Play(fight, me);
        Assert.Equal((hp, ap), (target.Health, me.ActionPoints));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 97)]
    public void A_boss_summon_can_use_a_state_scaled_blow_if_it_will_hit(int basis, int hp)
    {
        var (fight, boss, target) = Face(Spell());
        var helper = boss.Who with { Breed = 18, Spells = [Scaled(basis)] };
        var call = Does(EffectAction.Summon, EffectTargets.InArea, helper.Breed);
        var summon = fight.Summon(boss, call, helper, new Cell(2, 0, 0), boss.Team, null)!;
        MonsterMind.Play(fight, summon);
        Assert.Equal(hp, target.Health);
    }

    private static (Fight Fight, Fighter Boss, Fighter Enemy) Face(FightSpell spell)
    {
        var place = new Place(1, 0, 0, 0);
        var boss = new Challenger(-1, ActorKind.Monster, 17, 10, place) { Health = 100, ActionPoints = 6, Spells = [spell] };
        var enemy = boss with { Id = 1, Kind = ActorKind.Player, Breed = 1, Place = new Place(1, 3, 0, 0) };
        var area = new MonsterArea(1, 0, 0, 1, 1, [17]) { Boss = 17 };
        var fight = new Fight(1, new Arena(place, null), [boss], [enemy], new HandClock(), _ => Task.CompletedTask)
            { Against = new MonsterGroup(-3, area, []) };
        fight.Fighters[0].Cell = new Cell(0, 0, 0);
        fight.Fighters[1].Cell = new Cell(3, 0, 0);
        return (fight, fight.Fighters[0], fight.Fighters[1]);
    }

    [Theory]
    [InlineData(0, 100, 6)]
    [InlineData(1, 95, 4)]
    [InlineData(2, 91, 4)]
    public void Only_the_blow_of_the_current_state_level_fires(int level, int health, int points)
    {
        var low = Does(EffectKind.FireDamage, Enemy, 5) with { Criterion = "HasState(7, 1, \"caster\")" };
        var high = Does(EffectKind.FireDamage, Enemy, 9) with { Criterion = "HasState(7, 2, \"caster\")" };
        var (fight, me, target) = Face(Spell(low, high) with { PerTurn = 1, Criterion = "HasState(7, \"caster\") and HasStateFromLevel(7, 1, \"caster\")" });
        if (level > 0)
            me.Lasting.Add(new Lasting(1, low, me, me, -1) { State = new SpellState(7, 2), Level = level });
        MonsterMind.Play(fight, me);
        Assert.Equal((health, points), (target.Health, me.ActionPoints));
    }

    [Fact]
    public void Removing_armour_is_only_useful_while_the_enemy_has_some()
    {
        var group = Does(EffectAction.OneAfterAnother, EffectTargets.InArea);
        var loss = Does(EffectAction.ArmorLoss, EffectTargets.InArea, 15);
        var gift = Does(EffectAction.ArmorGift, EffectTargets.InArea, 0);
        var (fight, me, target) = Face(Spell(group) with { Inside = _ => [loss, gift] });
        target.Armor = 10;
        MonsterMind.Play(fight, me);
        Assert.Equal((0, 100, 4), (target.Armor, target.Health, me.ActionPoints));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(FightProperty.Rooted)]
    [InlineData(FightProperty.Stabilized)]
    [InlineData(FightProperty.CannotBeMoved)]
    public void A_pull_stops_at_contact_and_respects_movement_immunity(int property)
    {
        var group = Does(EffectAction.Group, Enemy);
        var pull = Does(EffectAction.Pull, EffectTargets.InArea, 3);
        var (fight, me, target) = Face(Spell(group) with { Inside = _ => [pull] });
        if (property != 0)
            target.Lasting.Add(new Lasting(1, Does(EffectAction.Property, Enemy), me, target, -1) { Value = property });
        MonsterMind.Play(fight, me);
        Assert.Equal(property == 0 ? (1, 4) : (3, 6), (target.Cell.X, me.ActionPoints));
        Assert.Equal(100, target.Health);
    }

    [Fact]
    public void A_random_push_preview_leaves_the_direction_draw_for_the_cast()
    {
        var (fight, me, _, enemy) = TacticsTests.Party();
        var run = new SpellRun(fight, Spell(Does(EffectAction.Push, Enemy, 1, 0, 6)));
        Assert.True(run.CanAffect(me, enemy));
        Assert.Equal(TacticsTests.Party().Fight.Next(int.MaxValue), fight.Next(int.MaxValue));
        Assert.Equal(new Cell(3, 0, 0), enemy.Cell);
    }

    [Fact]
    public void A_push_from_the_aimed_cell_cannot_move_its_occupant()
    {
        var spell = Spell(Does(EffectAction.Push, Enemy, 1, 0, 5));
        var (fight, me, target) = Face(spell);
        Assert.False(new SpellRun(fight, spell).CanAffect(me, target));
        MonsterMind.Play(fight, me);
        Assert.Equal((6, 3), (me.ActionPoints, target.Cell.X));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(7, true)]
    [InlineData(1, true)]
    public void A_push_checks_the_first_cell_in_its_actual_direction(int direction, bool moves)
    {
        var spell = Spell(Does(EffectAction.Push, Enemy, 1, 0, direction)) with { PerTurn = 1 };
        var (fight, me, target) = Face(spell);
        me.Direction = 5;
        target.Direction = 1;
        target.Cell = new Cell(1, 0, 0);
        Assert.Equal(moves, new SpellRun(fight, spell).CanAffect(me, target));
        Assert.Equal(5, me.Direction);
        MonsterMind.Play(fight, me);
        Assert.Equal(moves ? (4, 2) : (6, 1), (me.ActionPoints, target.Cell.X));
    }

    [Theory]
    [InlineData(FightProperty.Stabilized, true)]
    [InlineData(FightProperty.Rooted, false)]
    [InlineData(FightProperty.CannotBeMoved, false)]
    public void A_push_can_ignore_stabilization_without_ignoring_other_restrictions(int property, bool moves)
    {
        var push = Does(EffectAction.Push, Enemy, 1) with { Marks = [(int)EffectMark.MovesStabilized] };
        var spell = Spell(push) with { PerTurn = 1 };
        var (fight, me, target) = Face(spell);
        target.Lasting.Add(new Lasting(1, Does(EffectAction.Property, Enemy), me, target, -1) { Value = property });
        Assert.Equal(moves, new SpellRun(fight, spell).CanAffect(me, target));
        MonsterMind.Play(fight, me);
        Assert.Equal(moves ? (4, 4) : (6, 3), (me.ActionPoints, target.Cell.X));
    }

    [Fact]
    public void Previewing_a_push_does_not_turn_the_boss_or_apply_its_temporary_state()
    {
        var group = Does(EffectAction.Group, EffectTargets.Caster) with { Id = 10 };
        var grant = Does(EffectAction.PutState, EffectTargets.Caster, 7, 1, -1);
        var line = Does(EffectAction.GroupOnTargets, Enemy, 2) with { Id = 11, Area = AreaShape.T, AreaSize = [0, 5] };
        var scale = Does(EffectAction.GroupByState, EffectTargets.InArea, 0, 0, 1, 0, 0, 0, 7, 1, 1, 0) with { Id = 12 };
        var push = Does(EffectAction.Push, EffectTargets.InArea, 2);
        var spell = Spell(group) with
        {
            PerTarget = 1, StateOf = id => new SpellState(id, 1) { Turns = new(-1, 0) },
            Inside = e => e.Id switch { 10 => [grant, line], 11 => [scale], 12 => [push], _ => [] },
        };
        var (fight, me, target) = Face(spell);
        me.Direction = 5;
        Assert.True(new SpellRun(fight, spell).CanAffect(me, target));
        Assert.Null(me.InState(7));
        Assert.Equal((5, 3, 6), (me.Direction, target.Cell.X, me.ActionPoints));
        MonsterMind.Play(fight, me);
        Assert.Equal((5, 4), (target.Cell.X, me.ActionPoints));
    }

    [Fact]
    public void A_free_unlimited_script_is_not_a_normal_attack()
    {
        var (fight, me, target) = Face(Spell(Does(EffectAction.Push, Enemy, 1)) with { Cost = 0 });
        MonsterMind.Play(fight, me);
        Assert.Equal(3, target.Cell.X);
    }
}
