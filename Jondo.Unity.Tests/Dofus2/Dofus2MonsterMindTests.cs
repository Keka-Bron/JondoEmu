using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What the monsters of the 2.07 client do against somebody who stands there: whether they hurt, and how much.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2MonsterMindTests(ITestOutputHelper output)
{
    // Some gather their points for six turns before they let go.
    private const int Turns = 8;

    /// <summary>Whoever comes out too weak in one fight is watched in so many, as its luck may have been bad.</summary>
    private const int Again = 20;
    private static readonly int[] Distances = [1, 3, 6, 10];

    /// <summary>What the dummy resists of everything, in per cent: nothing, but when somebody asks for the figures of a dressed one.</summary>
    private static readonly int Resists = int.TryParse(Environment.GetEnvironmentVariable("JONDO_MINDS_RESIST"), out int percent) ? percent : 0;

    private static long _map;
    private static int _middle;

    /// <summary>A map with a wide open square to fight on.</summary>
    internal static bool Ready(out long map, out int middle)
    {
        (map, middle) = (_map, _middle);
        if (!EstateSeat.OpenData()) return false;
        if (_map == 0)
            foreach (long one in new[] { 94634497L }.Concat(Enumerable.Range(0, 2000).Select(i => 80216064L + i)).Where(Dofus2Maps.Exists))
            {
                int cell = Enumerable.Range(0, 560).FirstOrDefault(c =>
                {
                    var (x, y) = Dofus2Maps.Point(c);
                    return Enumerable.Range(-2, 15).All(dx => Enumerable.Range(-2, 5).All(dy =>
                        Dofus2Maps.CellAt(x + dx, y + dy) is >= 0 and < 560 and var at && Dofus2Maps.IsWalkableInFight(one, at)));
                }, -1);
                if (cell < 0) continue;
                (_map, _middle) = (one, cell);
                break;
            }
        Assert.NotEqual(0, _map);
        (map, middle) = (_map, _middle);
        return true;
    }

    internal static int Cell(int dx, int dy = 0)
    {
        var (x, y) = Dofus2Maps.Point(_middle);
        return Dofus2Maps.CellAt(x + dx, y + dy);
    }

    /// <summary>
    /// The life one blow takes from somebody without resistances, against what the guides of 2009 to 2012 say of it
    /// (jeuxonline.info, articles 7697, 7716, 8336 and 10021). Theirs are of characters with some resistance, seen by eye.
    /// </summary>
    [Theory]
    [InlineData(3238, 5, 3164, 25, 50)]
    [InlineData(3238, 5, 3163, 65, 100)]
    [InlineData(2995, 1, 3262, 40, 70)]
    [InlineData(2793, 5, 0, 300, 560)]
    [InlineData(1045, 1, 0, 300, 800)]
    [InlineData(530, 3, 529, 45, 75)]
    [InlineData(532, 3, 529, 60, 120)]
    [InlineData(568, 1, 557, 300, 800)]
    [InlineData(2685, 3, 76, 400, 900)]
    public void Blows_take_what_the_guides_of_those_years_say(int monster, int grade, int spell, int least, int most)
    {
        if (!Ready(out _, out _)) return;
        var kind = Dofus2Monsters.Kind(monster)!;
        var one = Monster(-1, kind, Dofus2Monsters.GradeOf(kind, grade), 1, Cell(0));
        var blows = one.Arsenal.Where(s => spell == 0 || s.SpellId == spell).Select(s => (Spell: s, Takes: one.HitOf(s) * s.ApCost)).Where(b => b.Takes > 0).ToList();
        Assert.NotEmpty(blows);
        Assert.InRange(blows.Max(b => b.Takes), least, most);
    }

    internal static Dofus2Fighter Monster(int id, Dofus2MonsterKind kind, Dofus2MonsterGrade g, int team, int cell) => new()
    {
        Id = id, Team = team, Look = kind.Look, Level = g.Level, Kind = kind, Grade = g.Grade, Cell = cell, Life = g.Life, MaxLife = g.Life,
        Ap = g.ActionPoints, MaxAp = g.ActionPoints, Mp = g.MovementPoints, MaxMp = g.MovementPoints, Initiative = g.Level,
        Resist = (g.Neutral, g.Earth, g.Water, g.Air, g.Fire),
    };

    /// <summary>About the life of a character: its level's own, and what its points and its items add, 2,000 at level 200.</summary>
    internal static int LifeAt(int level) => 50 + 5 * level + level * level / 20;

    /// <summary>A character of that level that does nothing.</summary>
    internal static Dofus2Fighter Dummy(int id, int team, int level, int cell)
    {
        int life = LifeAt(level);
        return new()
        {
            Id = id, Team = team, Look = new EntityLook(), Level = level, Cell = cell, Life = life, MaxLife = life, Ap = 6, MaxAp = 6, Mp = 3, MaxMp = 3,
            Bot = new Dofus2ArenaBot(id, "Dummy", 8, level, 0, [], new EntityLook()), Resist = (Resists, Resists, Resists, Resists, Resists),
        };
    }

    internal sealed record Deeds(double Lost, int Upset, int Called);

    /// <summary>So many turns of one side against the dummy, which is made whole again each time: the life it loses a turn, and what else befalls it.</summary>
    internal static async Task<Deeds> Watch(Dofus2Fight fight, Dofus2Fighter dummy, int turns)
    {
        double lost = 0;
        int upset = 0, called = 0, before = fight.Board.Count;
        await fight.StartSpellsAsync();
        for (int turn = 0; turn < turns; turn++)
        {
            foreach (var one in fight.Board.ToList())
            {
                if (!one.Alive || one.Still && one != dummy) continue;
                int had = dummy.Life + dummy.Shield, worst = dummy.Buffs.Count(b => b.Source != dummy);
                int stood = dummy.Cell;
                await fight.RehearseTurnAsync(one, one != dummy);
                if (!dummy.Alive) return new((lost + had) / (turn + 1), upset, called);
                lost += Math.Max(0, had - dummy.Life - dummy.Shield);
                if (dummy.Buffs.Count(b => b.Source != dummy) > worst || dummy.Cell != stood) upset++;
                dummy.Life = dummy.MaxLife;
            }
            called = Math.Max(called, fight.Board.Count - before);
        }
        return new(lost / turns, upset, called);
    }

    private static Dofus2SpellLevel Sure(int spell, int level = 6) => Dofus2Spells.Level(spell, level)! with { CriticalFailure = 0, CriticalHit = 0 };

    [Theory]
    [InlineData(2892)]
    [InlineData(2919)]
    public async Task A_trance_is_for_an_ally_and_takes_nothing_from_a_foe(int trance)
    {
        if (!Ready(out long map, out _)) return;
        var (one, foe) = (Dummy(1, 0, 200, Cell(0)), Dummy(2, 1, 200, Cell(1)));
        await Dofus2Fight.Of(map, one, foe).CastAsync(one, Sure(trance), foe.Cell);
        Assert.Equal((foe.MaxLife, 0), (foe.Life, foe.Shield));
        Assert.Equal(LifeAt(200), foe.Life);
    }

    [Fact]
    public async Task Rekop_strikes_once_now_or_later()
    {
        if (!Ready(out long map, out _)) return;
        var hits = new List<int>();
        for (int cast = 0; cast < 40; cast++)
        {
            var (one, foe) = (Dummy(1, 0, 200, Cell(0)), Dummy(2, 1, 200, Cell(1)));
            var fight = Dofus2Fight.Of(map, one, foe);
            await fight.CastAsync(one, Sure(Dofus2Fight.Rekop), foe.Cell);
            for (int turn = 0; turn < 5; turn++)
            {
                await fight.RehearseTurnAsync(one, false);
                await fight.RehearseTurnAsync(foe, false);
            }
            hits.Add(LifeAt(200) - foe.Life);
        }
        // Four blows, one of each element, of 7 to 14 and without any characteristic.
        Assert.All(hits, h => Assert.InRange(h, 28, 56));
    }

    [Fact]
    public void Three_times_as_hard_is_three_times_the_blow_whatever_raises_it()
    {
        if (!Ready(out _, out _)) return;
        var kind = Dofus2Monsters.Kind(3238)!;
        Dofus2Fighter Of(int power) => new() { Id = -1, Team = 1, Look = kind.Look, Level = 40, Kind = kind, Grade = 5, Cell = Cell(0), Power = power };
        foreach (var spell in Of(0).Arsenal.Where(s => Of(0).HitOf(s) > 0))
            Assert.Equal(Of(0).HitOf(spell) * 3, Of(200).HitOf(spell), 3);
    }

    /// <summary>The operator's percentage counts at once, for what a monster takes from its foes and for nothing else.</summary>
    [Fact]
    public async Task Monsters_take_as_much_as_the_operator_wants()
    {
        if (!Ready(out long map, out _)) return;
        var kind = Dofus2Monsters.Kind(3238)!;
        var grade = Dofus2Monsters.GradeOf(kind, 5);
        // A blow of 50 that no characteristic raises.
        var spell = Sure(3164);
        spell = spell with { ApCost = 0, MinRange = 0, Effects = [new(spell.Effects[0]) { ["effectId"] = 144, ["diceNum"] = 50, ["diceSide"] = 0, ["targetId"] = 32767 }] };
        async Task<int> Taken(Dofus2Fighter by, Dofus2Fighter from)
        {
            await Dofus2Fight.Of(map, by, from, Dummy(9, 1 - by.Team, 200, Cell(6))).CastAsync(by, spell, from.Cell);
            return from.MaxLife - from.Life;
        }
        try
        {
            foreach (int percent in new[] { 25, 100, 300 })
            {
                Dofus2Rules.Settings.UseForTests(new Dofus2Rules { MonsterStrengthPercent = percent });
                var monster = Monster(-1, kind, grade, 1, Cell(0));
                Assert.Equal(grade.Life, monster.MaxLife);
                Assert.Equal(50 * percent / 100, await Taken(monster, Dummy(1, 0, 200, Cell(1))));
                Assert.Equal(50, await Taken(Dummy(1, 0, 200, Cell(1)), Monster(-1, kind, grade, 1, Cell(0))));
                Assert.Equal(50, await Taken(Monster(-3, kind, grade, 1, Cell(0)), Monster(-2, kind, grade, 1, Cell(1))));
            }
        }
        finally { Dofus2Rules.Settings.UseForTests(null); }
    }

    [Fact]
    public async Task A_Black_Boufton_bites_whoever_it_reaches()
    {
        if (!Ready(out long map, out _)) return;
        var kind = Dofus2Monsters.Kind(149)!;
        foreach (var grade in kind.Grades)
        {
            var dummy = Dummy(1, 0, grade.Level, Cell(2));
            Assert.True((await Watch(Dofus2Fight.Of(map, Monster(-1, kind, grade, 1, Cell(0)), dummy), dummy, 6)).Lost > 3, $"grade {grade.Grade} only spits");
        }
    }

    [Fact]
    public void Rows_of_a_group_come_out_of_the_draw_together()
    {
        List<Dofus2EffectRow> rows = [.. Enumerable.Range(0, 6).Select(i => new Dofus2EffectRow { EffectId = 100 + i, Random = 10, Group = i / 2 + 1 }), new Dofus2EffectRow { EffectId = 5 }];
        for (int draw = 0; draw < 60; draw += 5)
            Assert.Equal([100 + draw / 20 * 2, 101 + draw / 20 * 2, 5], Dofus2Effects.Draw(rows, _ => draw).Select(r => r.EffectId));
    }

    [Fact]
    public void A_monster_has_neither_empty_grades_nor_a_spell_of_a_level_it_has_not()
    {
        if (!Ready(out _, out _)) return;
        foreach (var kind in Met().Where(k => k.Grades.Any(g => g.Life > 1 && g.ActionPoints > 0)))
            Assert.All(kind.Grades, g => Assert.True(g.Life > 0 && g.ActionPoints > 0, $"{kind.Id}/{g.Grade} comes in with {g.Life} life and {g.ActionPoints} AP"));
        Assert.Empty(Met().Where(k => k.Spells.Count == 0 && k.Grades.Any(g => g.ActionPoints > 0)).Select(k => k.Id));
        // 411 kills everybody at once: a tool of whoever wrote that world.
        Assert.DoesNotContain(Enumerable.Range(1, 4000).Select(Dofus2Monsters.Kind).OfType<Dofus2MonsterKind>(), k => k.Spells.Any(s => s.Spell == 411));
        // A dopeul casts at the level of its grade, as high as the client has the spell.
        var rogue = Dofus2Monsters.Kind(3111)!;
        Assert.All(rogue.SpellsAt(10), s => Assert.Equal(Dofus2Spells.LevelCount(s.SpellId), s.Level));
        Assert.All(rogue.SpellsAt(1), s => Assert.Equal(1, s.Level));
    }

    [Fact]
    public void A_dopeul_is_of_its_opponents_level_and_never_weaker_than_it()
    {
        if (!Ready(out _, out _)) return;
        var kind = Dofus2Monsters.Kind(3111)!;
        int grade = ResourceProtectors.GradeFor(kind.Grades.Select(g => g.Level).ToList(), 190);
        var (weak, strong) = (Dofus2Dopeuls.MatchedTo(kind, grade, 190, 100).Grades[0], Dofus2Dopeuls.MatchedTo(kind, grade, 190, 1200).Grades[0]);
        Assert.Equal(190, weak.Level);
        Assert.InRange(weak.Life, kind.Grades[8].Life + 1, kind.Grades[9].Life - 1);
        Assert.True(weak.Blows!.Agility > 600);
        Assert.Equal((1200, 1200, 1200, 1200), (strong.Blows!.Strength, strong.Blows.Intelligence, strong.Blows.Chance, strong.Blows.Agility));
    }

    [Fact]
    public async Task Whoever_shoots_keeps_away_from_its_foe_and_a_Rogue_lays_its_bombs()
    {
        if (!Ready(out long map, out _)) return;
        // The Cra's dopeul begins next to its foe.
        var kind = Dofus2Monsters.Kind(168)!;
        var archer = Monster(-1, kind, Dofus2Dopeuls.MatchedTo(kind, 9, 200, 0).Grades[0], 1, Cell(4));
        var foe = Dummy(1, 0, 200, Cell(3));
        var fight = Dofus2Fight.Of(map, archer, foe);
        for (int turn = 0; turn < 4; turn++) await fight.RehearseTurnAsync(archer);
        Assert.True(Dofus2Maps.Distance(archer.Cell, foe.Cell) >= 4, $"it is still at {Dofus2Maps.Distance(archer.Cell, foe.Cell)}");

        var bomber = Dofus2Monsters.Kind(3111)!;
        var rogue = Monster(-1, bomber, Dofus2Dopeuls.MatchedTo(bomber, 9, 200, 0).Grades[0], 1, Cell(0));
        var board = Dofus2Fight.Of(map, rogue, Dummy(1, 0, 200, Cell(4)));
        for (int turn = 0; turn < 4; turn++) await board.RehearseTurnAsync(rogue);
        Assert.True(rogue.Casts.Keys.Intersect([2851, 2853, 2855]).Any(), "it has laid no bomb");
        Assert.True(rogue.Casts.ContainsKey(2852), "it has set none off");
    }

    /// <summary>The monsters a character can meet: those of the fields, of the dungeons, of Incarnam, and the temples' dopeuls.</summary>
    private static List<Dofus2MonsterKind> Met() => [.. Dofus2Monsters.Meetable.Concat(Dofus2Dopeuls.All).Distinct().Order()
        .Select(Dofus2Monsters.Kind).OfType<Dofus2MonsterKind>()];

    public static IEnumerable<object[]> Dopeuls() => from level in new[] { 20, 60, 120, 200 } select new object[] { level };

    /// <summary>A dopeul of each class against somebody of that level with the life of one who has put a third of its points in it: what it casts and what it takes.</summary>
    [Theory]
    [MemberData(nameof(Dopeuls))]
    public async Task A_dopeul_is_a_fight_for_whoever_it_copies(int level)
    {
        if (!Ready(out long map, out _)) return;
        List<string> lines = [], feeble = [];
        foreach (int id in Dofus2Dopeuls.All.Order())
        {
            var kind = Dofus2Monsters.Kind(id)!;
            int grade = ResourceProtectors.GradeFor(kind.Grades.Select(g => g.Level).ToList(), level);
            var matched = Dofus2Dopeuls.MatchedTo(kind, grade, level, 0);
            Assert.Equal(level, matched.Grades[0].Level);
            var cast = new Dictionary<int, int>();
            async Task<double> LostIn(int fights)
            {
                double lost = 0;
                foreach (int distance in Enumerable.Repeat(new[] { 2, 7 }, fights).SelectMany(each => each))
                {
                    var dopeul = Monster(-1, matched, matched.Grades[0], 1, Cell(0));
                    var dummy = Dummy(1, 0, level, Cell(distance));
                    lost += (await Watch(Dofus2Fight.Of(map, dopeul, dummy), dummy, Turns)).Lost / 2 / fights;
                    foreach (var (spell, times) in dopeul.Casts) cast[spell] = cast.GetValueOrDefault(spell) + times;
                }
                return lost;
            }
            int life = LifeAt(level), least = level > 20 ? 6 : 3;
            double lost = await LostIn(1);
            if (lost * 100 / life < least || cast.Count < 2) lost = await LostIn(Again);
            lines.Add($"{id}\t{level}\t{matched.Grades[0].Life}\t{lost:0}\t{lost * 100 / life:0} %\t{string.Join(' ', cast.OrderByDescending(c => c.Value).Select(c => $"{c.Key}x{c.Value}"))}");
            output.WriteLine(lines[^1]);
            // Least is the Sacrier's: what makes it strong is what it loses, and here nobody hits it.
            if (lost * 100 / life < least) feeble.Add($"dopeul {id} at level {level} takes {lost:0} of {life} a turn");
            if (cast.Count < 2 && level == 200) feeble.Add($"dopeul {id} at level {level} only casts {string.Join(' ', cast.Keys)}");
        }
        if (Environment.GetEnvironmentVariable("JONDO_MINDS_OUT") is { Length: > 0 } folder) File.WriteAllLines(Path.Combine(folder, $"dopeuls{level}.tsv"), lines);
        Assert.True(feeble.Count == 0, string.Join('\n', feeble));
    }

    /// <summary>
    /// Those with nothing to do alone against somebody: the training scarecrow and the tutor have no AP (494, 1003), a chest
    /// has one point of life (2821), a doll waits for another one to eat (676), and a branch rooted where it is heals the others
    /// and hits only whoever comes next to it (260). The blows of the pirate lookout (2876) and
    /// of a mushroom (2897) are shares of the life they have lost, and here they lose none.
    /// </summary>
    private static readonly HashSet<int> Harmless = [494, 1003, 2821, 676, 2876, 2897, 260];

    [Fact]
    public async Task Monsters_hurt_whoever_they_meet()
    {
        if (!Ready(out long map, out _)) return;
        var lines = new List<string>();
        var rows = new List<(Dofus2MonsterKind Kind, int Level, double Lost, bool Does)>();
        // All of it takes minutes: every grade at every distance only when somebody asks for the figures.
        bool whole = Environment.GetEnvironmentVariable("JONDO_MINDS_OUT") is { Length: > 0 };
        int[] distances = whole ? Distances : [3];
        foreach (var kind in Met())
            foreach (var g in whole ? kind.Grades : [kind.Grades[^1]])
            {
                double lost = 0;
                int upset = 0, called = 0;
                foreach (int distance in distances)
                {
                    var monster = Monster(-1, kind, g, 1, Cell(0));
                    var dummy = Dummy(1, 0, Math.Clamp(g.Level, 1, 200), Cell(distance));
                    var deeds = await Watch(Dofus2Fight.Of(map, monster, dummy), dummy, Turns);
                    for (int more = 0; more < Again && deeds is { Lost: 0, Upset: 0, Called: 0 } && !Harmless.Contains(kind.Id); more++)
                    {
                        (monster, dummy) = (Monster(-1, kind, g, 1, Cell(0)), Dummy(1, 0, Math.Clamp(g.Level, 1, 200), Cell(distance)));
                        deeds = await Watch(Dofus2Fight.Of(map, monster, dummy), dummy, Turns);
                    }
                    (lost, upset, called) = (lost + deeds.Lost / distances.Length, upset + deeds.Upset, called + deeds.Called);
                }
                rows.Add((kind, g.Level, lost, lost > 0 || upset > 0 || called > 0));
                lines.Add($"{kind.Id}\t{g.Grade}\t{g.Level}\t{lost:0.0}\t{upset}\t{called}\t{kind.Race}\t{kind.Spells.Count}");
            }
        if (Environment.GetEnvironmentVariable("JONDO_MINDS_OUT") is { Length: > 0 } folder) File.WriteAllLines(Path.Combine(folder, "monsters.tsv"), lines);
        output.WriteLine($"{rows.Count} grades of {rows.Select(r => r.Kind.Id).Distinct().Count()}: {rows.Count(r => r.Lost > 0) * 100.0 / rows.Count:0.0} % hurt, {rows.Count(r => r.Does) * 100.0 / rows.Count:0.0} % do something");
        Assert.Empty(rows.Where(r => !r.Does && !Harmless.Contains(r.Kind.Id)).Select(r => $"{r.Kind.Id} of level {r.Level} does nothing"));
        Assert.True(rows.Count(r => r.Lost > 0) > rows.Count * 0.97, $"only {rows.Count(r => r.Lost > 0)} of {rows.Count} hurt");
        foreach (var band in rows.GroupBy(r => Math.Min(r.Level, 200) / 20 * 20).OrderBy(b => b.Key))
            output.WriteLine($"level {band.Key}: {band.Average(r => r.Lost):0} a turn, median {band.Select(r => r.Lost).Order().ElementAt(band.Count() / 2):0}, {band.Count()}");
    }
}
