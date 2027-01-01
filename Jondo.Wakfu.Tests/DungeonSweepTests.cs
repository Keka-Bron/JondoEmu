using System.Text.Json;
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
                    var fight = new Fight(1, arena, players, enemies, clock, _ => Task.CompletedTask, placement: area.Placement);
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
                        if (enemies[i].Strength != Stasis.Damage(dungeon.StasisProfile, level) ||
                            enemies[i].Health != Math.Max(1, (long)baseline[i].Health * Stasis.Health(dungeon.StasisProfile, level) / 100))
                            issues.Add("scaling");
                    Write(new { area.Room, area.Order, area.Boss, level, authored = area.Placement != null, exact = area.Placement?.Exact,
                        pack = enemies.Select(e => e.Breed),
                        positions = fight.Fighters.Select(f => new { f.Team, f.Who.Breed, f.Radius, f.Cell.X, f.Cell.Y }),
                        missing = area.Placement?.Monsters.Where(p => arena.At(p.X, p.Y) is null).Select(p => new[] { p.X, p.Y }),
                        issues, status = issues.Count == 0 ? "deployed" : "review" });
                }
            }
        }
        Assert.True(inspected > 0);
    }
}
