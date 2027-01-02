using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The simulated players of the Kolizeum: what they wear, what it gives them, and how they fight with it.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2ArenaBotTests(ITestOutputHelper output)
{
    private const int Classes = 15;

    /// <summary>
    /// The share of a life of their level they take a turn, in percent: the one that takes least, and all of them on average.
    /// Least are the Osamodas of intelligence, that heals and calls, and the Enutrof of agility.
    /// </summary>
    private const int Least = 6, Mean = 25;

    public static IEnumerable<object[]> Levels() => from level in new[] { 20, 60, 120, 200 } select new object[] { level };

    private static Dofus2Fighter Fighter(int id, int team, int cell, Dofus2BotSheet sheet) => Dofus2Fight.FighterOf(
        new Dofus2ArenaBot(id, $"Fighter {id}", sheet.Breed, sheet.Level, 0, [], new EntityLook()) { Sheet = sheet }, team, cell);

    [Theory]
    [MemberData(nameof(Levels))]
    public async Task They_are_dressed_for_their_level_and_hit_like_it(int level)
    {
        if (!Dofus2MonsterMindTests.Ready(out long map, out _)) return;
        List<string> lines = [], poor = [];
        var shares = new List<double>();
        foreach (int breed in Enumerable.Range(1, Classes))
            foreach (var element in Dofus2BotKit.ElementsOf(breed, level))
            {
                var sheet = new Dofus2BotSheet(breed, level, element, new Random(breed * 31 + level));
                var worn = sheet.Worn.Select(i => Dofus2Items.Template(i.Gid)!).ToList();
                Assert.All(worn, t => Assert.True(t.Level <= level, $"{t.Id} is of level {t.Level}"));
                Assert.Equal(sheet.Worn.Count, sheet.Worn.Select(i => i.Position).Distinct().Count());
                Assert.All(sheet.Worn, i => Assert.Contains(i.Position, Dofus2Items.SlotsFor(i.Gid)));
                string who = $"class {breed} {element.Name} at {level}";
                if (level == 200 && (sheet.ActionPoints < 12 || sheet.MovementPoints < 6)) poor.Add($"{who} has {sheet.ActionPoints} AP and {sheet.MovementPoints} MP");
                double lost = 0;
                var casts = new Dictionary<int, int>();
                foreach (int distance in new[] { 2, 7 })
                {
                    var bot = Fighter(-1, 1, Dofus2MonsterMindTests.Cell(0), sheet);
                    var dummy = Dofus2MonsterMindTests.Dummy(1, 0, level, Dofus2MonsterMindTests.Cell(distance));
                    lost += (await Dofus2MonsterMindTests.Watch(Dofus2Fight.Of(map, bot, dummy), dummy, 6)).Lost / 2;
                    foreach (var (spell, times) in bot.Casts) casts[spell] = casts.GetValueOrDefault(spell) + times;
                }
                int life = Dofus2MonsterMindTests.LifeAt(level);
                lines.Add($"{breed}\t{element.Name}\t{level}\t{sheet.ActionPoints}/{sheet.MovementPoints}\tlife {sheet.Life}\t{element.Name} {sheet.Total(element.Name)}\tpower {sheet.Total("power")} dmg {sheet.Total("damage")}\t"
                          + $"{lost:0}\t{lost * 100 / life:0} %\t{string.Join(' ', casts.OrderByDescending(c => c.Value).Select(c => $"{c.Key}x{c.Value}"))}\t{string.Join(' ', sheet.Worn.Select(i => i.Gid))}");
                shares.Add(lost * 100 / life);
                if (lost * 100 / life < Least) poor.Add($"{who} takes {lost:0} of {life} a turn");
            }
        foreach (string line in lines) output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("JONDO_MINDS_OUT") is { Length: > 0 } folder) File.WriteAllLines(Path.Combine(folder, $"bots{level}.tsv"), lines);
        Assert.True(poor.Count == 0, string.Join('\n', poor));
        Assert.True(shares.Average() > Mean, $"on average they take {shares.Average():0} % of a life a turn");
    }

    private const int LongestFight = 40, Archmonsters = 78;

    /// <summary>
    /// A simulated player that goes hunting ends with what it hunts, one way or the other: every class and element against
    /// ten ordinary monsters between a quarter of its level and a fifth over it. Each fight has its seed, to play it again.
    /// By default two monsters of the ten; all, with the seeds of JONDO_MINDS_SEEDS, when it is set.
    /// </summary>
    [Theory]
    [InlineData(30)]
    [InlineData(58)]
    [InlineData(100)]
    [InlineData(200)]
    public async Task A_hunt_comes_to_an_end(int level)
    {
        if (!Dofus2MonsterMindTests.Ready(out long map, out _)) return;
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("JONDO_MINDS_SEEDS"), out int many) ? many : 0;
        // The archmonsters are not ordinary: some resist nine tenths of an element, and who hits with it is right to take for
        // ever. Nor is one with as much life as a boss (Marzwelo, 2000 at level 60).
        var kinds = Dofus2Monsters.Meetable.Select(id => Dofus2Monsters.Kind(id)!).Where(k => !k.Boss && k.Race != Archmonsters && k.Look.BonesId > 0 && k.Grades[0].Life <= 25 * k.Grades[0].Level
            && k.Grades[0].Level >= level / 4 && k.Grades[0].Level <= level * 12 / 10).OrderBy(k => k.Id).ToList();
        List<Dofus2MonsterKind> prey = [.. Enumerable.Range(0, 10).Select(i => kinds[i * kinds.Count / 10])];
        // One shoots from eight cells off and runs away; the other resists nine tenths of everything.
        if (level <= 58) (prey[0], prey[1]) = (Dofus2Monsters.Kind(68)!, Dofus2Monsters.Kind(443)!);
        if (seeds == 0) prey = prey[..2];
        List<string> endless = [], lines = [];
        int won = 0, fights = 0;
        try
        {
            foreach (int breed in Enumerable.Range(1, Classes))
                foreach (var element in Dofus2BotKit.ElementsOf(breed, level))
                    foreach (var kind in prey)
                        for (int seed = 1; seed <= Math.Max(1, seeds); seed++)
                        {
                            Dofus2Effects.Load(seed);
                            var bot = Fighter(1, 0, Dofus2MonsterMindTests.Cell(0), new Dofus2BotSheet(breed, level, element, new Random(seed)));
                            var foe = Dofus2MonsterMindTests.Monster(-1, kind, kind.Grades[0], 1, Dofus2MonsterMindTests.Cell(8));
                            var fight = Dofus2Fight.Of(map, bot, foe);
                            await fight.StartSpellsAsync();
                            int round = 0;
                            while (!fight.Decided && round++ < LongestFight)
                                foreach (var one in fight.Board.ToList())
                                    if (one.Alive && !one.Still && !fight.Decided) await fight.RehearseTurnAsync(one);
                            fights++;
                            if (fight.Decided && bot.Alive) won++;
                            string line = $"class {breed} {element.Name} at {level} against {kind.Id} of {kind.Grades[0].Level}, seed {seed}: round {round}, {bot.Life}/{bot.MaxLife} against {foe.Life}/{foe.MaxLife}, "
                                          + $"{string.Join(' ', bot.Casts.Select(c => $"{c.Key}x{c.Value}"))} | {string.Join(' ', foe.Casts.Select(c => $"{c.Key}x{c.Value}"))}";
                            lines.Add(line);
                            if (!fight.Decided) endless.Add(line);
                        }
        }
        finally { Dofus2Effects.Load(null); }
        output.WriteLine($"{fights} fights, {won} won by the player, {endless.Count} without an end");
        if (Environment.GetEnvironmentVariable("JONDO_MINDS_OUT") is { Length: > 0 } folder) File.WriteAllLines(Path.Combine(folder, $"hunts{level}.txt"), lines);
        Assert.True(endless.Count == 0, string.Join('\n', endless));
    }

    /// <summary>One that shoots and runs away does not keep a character three times its level busy for ever.</summary>
    [Theory]
    [InlineData(68, 58)]
    [InlineData(68, 30)]
    public async Task Every_class_ends_with_a_shooter_of_a_third_of_its_level(int monster, int level)
    {
        if (!Dofus2MonsterMindTests.Ready(out long map, out _)) return;
        var kind = Dofus2Monsters.Kind(monster)!;
        var slow = new List<string>();
        foreach (int breed in Enumerable.Range(1, Classes))
            foreach (var element in Dofus2BotKit.ElementsOf(breed, level))
            {
                var bot = Fighter(1, 0, Dofus2MonsterMindTests.Cell(0), new Dofus2BotSheet(breed, level, element, new Random(breed)));
                var foe = Dofus2MonsterMindTests.Monster(-1, kind, kind.Grades[0], 1, Dofus2MonsterMindTests.Cell(8));
                var fight = Dofus2Fight.Of(map, bot, foe);
                int round = 0;
                while (!fight.Decided && round++ < 30)
                    foreach (var one in fight.Board.ToList())
                        if (one.Alive && !one.Still && !fight.Decided) await fight.RehearseTurnAsync(one);
                if (!bot.Alive || foe.Alive || round > 12)
                    slow.Add($"class {breed} {element.Name}: {round} rounds, {bot.Life} against {foe.Life}, {string.Join(' ', bot.Casts.Select(c => $"{c.Key}x{c.Value}"))}");
            }
        Assert.True(slow.Count == 0, string.Join('\n', slow));
    }

    /// <summary>The dopeul each class calls casts its three spells, as strong as the level of who calls it makes it.</summary>
    [Fact]
    public async Task The_dopeul_a_class_calls_hits_with_its_own_spells()
    {
        if (!Dofus2MonsterMindTests.Ready(out long map, out _)) return;
        List<string> poor = [];
        foreach (int call in new[] { 1901, 1902, 1903, 1904, 1905, 1906, 1907, 1908, 1909, 1910, 1911, 1912, 2817, 2898, 3278 })
        {
            var master = Dofus2MonsterMindTests.Dummy(1, 0, 200, Dofus2MonsterMindTests.Cell(0));
            var foe = Dofus2MonsterMindTests.Dummy(2, 1, 200, Dofus2MonsterMindTests.Cell(3));
            var fight = Dofus2Fight.Of(map, master, foe);
            await fight.CastAsync(master, Dofus2Spells.Level(call, 6)! with { CriticalFailure = 0, ApCost = 0 }, Dofus2MonsterMindTests.Cell(1));
            if (fight.Board.SingleOrDefault(f => f.Summoner == master) is not { } called) { poor.Add($"{call} calls nobody"); continue; }
            for (int turn = 0; turn < 5; turn++) await fight.RehearseTurnAsync(called);
            int lost = (foe.MaxLife - foe.Life) / 5;
            output.WriteLine($"{call}: {called.Kind!.Id} of {called.MaxLife} life takes {lost} a turn with {string.Join(' ', called.Casts.Select(c => $"{c.Key}x{c.Value}"))}");
            if (lost < 30 || !called.Kind.Spells.Any(s => called.Casts.ContainsKey(s.Spell))) poor.Add($"{call}: {called.Kind.Id} takes {lost} a turn");
        }
        Assert.True(poor.Count == 0, string.Join('\n', poor));
    }

    /// <summary>Three against three, every class in turn: somebody wins, and not by time.</summary>
    [Fact]
    public async Task A_match_among_themselves_comes_to_an_end()
    {
        if (!Dofus2MonsterMindTests.Ready(out long map, out _)) return;
        var dice = new Random(7);
        var rounds = new List<int>();
        for (int match = 0; match < 10; match++)
        {
            var fighters = Enumerable.Range(0, 6).Select(i =>
            {
                int breed = (match * 6 + i) % Classes + 1;
                return Fighter(i + 1, i % 2, Dofus2MonsterMindTests.Cell(i % 2 * 9, i / 2 * 2 - 1), new Dofus2BotSheet(breed, 200, Dofus2BotKit.ElementsOf(breed, 200)[dice.Next(Dofus2BotKit.ElementsOf(breed, 200).Count)], dice));
            }).ToArray();
            var fight = Dofus2Fight.Of(map, fighters);
            await fight.StartSpellsAsync();
            int round = 0;
            while (!fight.Decided && round++ < 40)
                foreach (var one in fight.Board.ToList())
                    if (one.Alive && !one.Still && !fight.Decided) await fight.RehearseTurnAsync(one);
            output.WriteLine($"{string.Join(' ', fighters.Select(f => $"{f.Bot!.Breed}:{f.Bot.Sheet!.Element.Name}:{Math.Max(0, f.Life)}"))} in {round} rounds");
            Assert.True(fight.Decided, $"match {match} was still on after {round} rounds");
            rounds.Add(round);
        }
        Assert.InRange(rounds.Average(), 2, 20);
    }
}
