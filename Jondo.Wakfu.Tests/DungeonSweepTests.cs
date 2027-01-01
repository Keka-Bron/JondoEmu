using System.Text.Json;
using static Jondo.Wakfu.Tests.SpellRunTests;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Opt-in deployment diagnostics. A successful deployment is never a recorded dungeon clear.</summary>
public sealed class DungeonSweepTests
{
    [Fact]
    public void Monster_points_match_the_three_installed_stasis_states()
    {
        if (MapTests.Client is not { } folder) return;
        var book = new SpellBook(folder);
        foreach (int id in new[] { 7260, 7261, 7262 })
        {
            var state = Assert.IsType<SpellState>(book.State(id));
            for (int level = 1; level <= Stasis.Highest; level++)
            {
                var bonuses = state.Effects.Select(book.Effect).OfType<SpellEffect>()
                    .Where(e => e.IsAt(level)).SelectMany(book.Within).Where(e => e.IsAt(level)).ToArray();
                int Sum(int action) => bonuses.Where(e => e.Action == action).Sum(e => e.Values[0].Whole(level));
                Assert.Equal(10 + Sum(EffectAction.ActionPointsBoost), Stasis.Points(10, level));
                Assert.Equal(5 + Sum(EffectAction.MovementPointsBoost), Stasis.Points(5, level));
                Assert.Equal(0, Stasis.Points(0, level));
                Assert.Equal(Sum(177), Stasis.Willpower(level));
            }
        }
    }

    [Theory]
    [InlineData(2, 630, 100, 10, 5, 0)]
    [InlineData(5, 1953, 200, 11, 6, 20)]
    [InlineData(10, 6930, 260, 13, 8, 30)]
    public void Royal_Tofu_at_level_23_uses_the_long_dungeon_curve(int level, int health, int strength, int ap, int mp, int will)
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[27];
        var kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder);
        var room = Assert.Single(dungeons.AreasOf(dungeon.World), area => area.Boss == 1259);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[1259], 23, room.Field!.Value.Start)]);
        var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, dungeon.AlwaysCompetitive));
        var boss = Assert.Single(Challengers.From(folder).Of(group, run));
        Assert.Equal((health, strength), (boss.Health, boss.Strength));
        Assert.Equal((ap, mp, will), (boss.ActionPoints, boss.MovementPoints, boss.Stat(FighterStat.Willpower)));
        Assert.Equal((ap, mp), (boss.Stat(FighterStat.ActionPoints), boss.Stat(FighterStat.MovementPoints)));

        var book = new SpellBook(folder);
        var drain = Spell(Does(EffectAction.MovementPointsLoss, Enemy, 4) with { Marks = [(int)EffectMark.IgnoresWillpower] })
            with { StateOf = book.State, EffectOf = book.Effect };
        var player = new Challenger(1, ActorKind.Player, 1, 23, boss.Place) { Health = 100, ActionPoints = 6, MovementPoints = 5, Spells = [drain] };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [player], [boss], new HandClock(), _ => Task.CompletedTask)
            { Against = group, DungeonRun = run };
        var target = fight.Fighters[1];
        fight.Fighters[0].Cell = new Cell(0, 0, 0);
        target.Cell = new Cell(2, 0, 0);
        Assert.True(fight.Cast(fight.Fighters[0], drain, target.Cell));
        Assert.Equal(level >= 5 ? 2 : 1, target.InState(5227)?.Turns);
        Assert.Equal(1, book.State(5227)!.Turns.Whole(1));
        var hero = fight.Fighters[0];
        Assert.True(fight.Cast(target, drain, hero.Cell));
        Assert.Equal(1, hero.InState(5227)?.Turns);
    }

    [Fact]
    public async Task Inspect_deployments_from_the_installed_maps()
    {
        if (Environment.GetEnvironmentVariable("JONDO_DUNGEON_REPORT") is not { Length: > 0 } file) return;
        var folder = Assert.IsType<string>(MapTests.Client);
        var maps = new WorldMaps(folder);
        var kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, maps, kinds, new WakfuSettings().ContentFolder);
        var challengers = Challengers.From(folder);
        var clock = new HandClock();
        using var output = new StreamWriter(file) { AutoFlush = true };
        using var turns = new StreamWriter(Path.ChangeExtension(file, ".turns.ndjson")) { AutoFlush = true };
        int inspected = 0;
        foreach (var dungeon in Dungeon.All(folder).Values.OrderBy(d => d.Level).ThenBy(d => d.Id))
        {
            long world = dungeon.World;
            void Write(object data) => output.WriteLine(JsonSerializer.Serialize(new { dungeon.Id, world, data }));
            if (dungeons.Of(world)?.Id != dungeon.Id || dungeons.AreasOf(world).Count == 0)
            {
                Write(new { status = "no standard group" });
                continue;
            }
            foreach (var area in dungeons.AreasOf(world))
            {
                await using var groups = new MonsterGroups(maps, kinds, [], clock, new Random(dungeon.Id * 10000 + area.Room * 100 + area.Order));
                var group = (await groups.BringAsync(area)).SingleOrDefault();
                if (group is null || area.Field is not { } field)
                {
                    Write(new { area.Room, area.Order, status = "no spawn or field" });
                    continue;
                }
                inspected++;
                var baseline = challengers.Of(group);
                foreach (int level in dungeon.HasStasis && !dungeon.IsScored ? Enumerable.Range(1, Stasis.Highest) : [Stasis.Normal])
                {
                    var run = DungeonRun.Into(dungeon, level, dungeon.AlwaysCompetitive);
                    if (run?.Level != level)
                    {
                        Write(new { area.Room, area.Order, level, status = "unavailable difficulty" });
                        continue;
                    }
                    var enemies = challengers.Of(group, run);
                    var arena = dungeons.FieldOf(area)!;
                    Challenger[] players = [.. Enumerable.Range(1, 3).Select(i =>
                        new Challenger(i, ActorKind.Player, 1, dungeon.Level, field.Start) { Health = 100 })];
                    var fight = new Fight(1, arena, players, enemies, clock, _ => Task.CompletedTask, placement: area.Placement)
                    {
                        Against = group, DungeonRun = run, Being = challengers.BeingIn, Laid = challengers.LaidIn(group)
                    };
                    HashSet<(int, int)> occupied = [];
                    HashSet<string> issues = [];
                    if (area.Placement is { } layout && layout.Monsters.Count < enemies.Count)
                        issues.Add("insufficient recorded starts");
                    if (area.Boss != 0 && enemies.Count(e => e.Breed == area.Boss) != 1) issues.Add("boss count");
                    if (fight.Fighters.Count != players.Length + enemies.Count) issues.Add("missing fighter");
                    foreach (var fighter in fight.Fighters)
                    {
                        foreach (var pos in fighter.Body(fighter.Cell))
                        {
                            if (!occupied.Add(pos)) issues.Add("overlap");
                            if (arena.At(pos.Item1, pos.Item2) is null) issues.Add("body outside");
                        }
                        var xy = (fighter.Cell.X, fighter.Cell.Y);
                        if (area.Placement is { } p && !(fighter.Team == 0 ? p.Players : p.Monsters).Contains(xy))
                            issues.Add("outside authored starts");
                        if (area.Placement is { FirstMonster: > 0 } fixedStart && fighter.Team == 1 &&
                            fighter.Who.Breed == fixedStart.FirstMonster && xy != fixedStart.Monsters[0]) issues.Add("anchor");
                        if (arena.IsEdge(fighter.Cell)) issues.Add("edge");
                    }
                    for (int i = 0; i < enemies.Count; i++)
                        if (enemies[i].ActionPoints != Stasis.Points(baseline[i].ActionPoints, level) ||
                            enemies[i].MovementPoints != Stasis.Points(baseline[i].MovementPoints, level) ||
                            enemies[i].Stat(FighterStat.Willpower) != baseline[i].Stat(FighterStat.Willpower) + Stasis.Willpower(level) ||
                            enemies[i].Strength != Stasis.Damage(dungeon.StasisProfile, level) ||
                            enemies[i].Health != Math.Max(1, (long)baseline[i].Health * Stasis.Health(dungeon.StasisProfile, level) / 100))
                            issues.Add("scaling");
                    Write(new { area.Room, area.Order, area.Boss, level, levels = dungeon.HasStasis && !dungeon.IsScored ? Stasis.Highest : 1, authored = area.Placement != null, exact = area.Placement?.Exact,
                        pack = enemies.Select(e => e.Breed),
                        positions = fight.Fighters.Select(f => new { f.Team, f.Who.Breed, f.Radius, f.Cell.X, f.Cell.Y }),
                        missing = area.Placement?.Monsters.Where(p => arena.At(p.X, p.Y) is null).Select(p => new[] { p.X, p.Y }),
                        issues, status = issues.Count == 0 ? "deployed" : "review" });

                    // Isolated AI probe, without the timeline, clients, or a full dungeon script.
                    // A stationary actor may buff or wait, so report inactivity without failing the deployment.
                    var actor = fight.Fighters.FirstOrDefault(f => f.Team == 1 && (area.Boss == 0 || f.Who.Breed == area.Boss));
                    if (actor is null) throw new InvalidOperationException($"Missing probe actor in {dungeon.Id}/{area.Room}/{area.Order}/{level}");
                    var start = actor.Cell;
                    actor.StartTurn();
                    int ap = actor.ActionPoints;
                    fight.Raise(FightEvent.TurnStart, actor);
                    if (actor.Present) fight.Raise(FightEvent.AnyTurnStart, actor);
                    bool played = actor.Present && !actor.Has(FightProperty.SkipsTurn) && actor.ActsAlone != false;
                    if (played) MonsterMind.Play(fight, actor);
                    bool outside = actor.Present && actor.CarriedBy is null && arena.At(actor.Cell.X, actor.Cell.Y) is null;
                    turns.WriteLine(JsonSerializer.Serialize(new
                    {
                        dungeon.Id, area.Room, area.Order, level, actor.Who.Breed, boss = area.Boss != 0,
                        played, ap, mp = actor.MostMovementPoints, spells = actor.Castable.Select(s => s.Id), moved = actor.Cell != start, spent = ap - actor.ActionPoints,
                        hurt = fight.Fighters.Any(f => f.Team == 0 && f.Who.Kind == ActorKind.Player && f.Health < f.Who.Health),
                        outside
                    }));
                }
            }
        }
        Assert.True(inspected > 0);
    }
}
