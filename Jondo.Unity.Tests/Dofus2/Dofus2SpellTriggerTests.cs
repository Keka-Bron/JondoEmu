using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The rows that wait for something (content/dofus2/spell_triggers.json), each kind with a monster's own spell; and the kamas thefts.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2SpellTriggerTests
{
    private const int GivesApWhenHit = 1037, ApWhenRobbed = 1038, PointsForPoints = 1056, KillsOnEarth = 1006, ResistsWhatHits = 1010;
    private const int Moods = 1071, FourMoods = 1103, TiresAtTheEnd = 1026, HurtsWhoHeals = 2394, HurtsAgain = 2397, HealsAndHealsAgain = 2390;
    private const int Near = 2693, Far = 2258, Curse = 2349, Ray = 1963, SecondRay = 1965, Explodes = 2596, RobsKamas = 271;
    private const int Air = 98, Water = 96, Fire = 99, Earth = 97, Neutral = 100;

    private static long _map;
    private static int _middle;

    private static bool Ready()
    {
        if (!EstateSeat.OpenData()) return false;
        foreach (long map in new[] { Dofus2Maps.Start.MapId }.Concat(Enumerable.Range(0, 2000).Select(i => 80216064L + i)).Where(Dofus2Maps.Exists))
            for (int cell = 0; cell < 560; cell++)
            {
                var (x, y) = Dofus2Maps.Point(cell);
                if (!Enumerable.Range(-1, 7).All(dx => Enumerable.Range(-1, 4).All(dy =>
                        Dofus2Maps.CellAt(x + dx, y + dy) is >= 0 and < 560 and var c && Dofus2Maps.IsWalkableInFight(map, c)))) continue;
                (_map, _middle) = (map, cell);
                return true;
            }
        Assert.Fail("no clear square on any map looked at");
        return false;
    }

    private static int Cell(int dx, int dy)
    {
        var (x, y) = Dofus2Maps.Point(_middle);
        return Dofus2Maps.CellAt(x + dx, y + dy);
    }

    private static Dofus2Fighter Fighter(int id, int team, int cell, Dofus2Player? player = null) => new()
    {
        Id = id, Team = team, Look = new EntityLook(), Player = player, Level = 100, Cell = cell, Life = 5000, MaxLife = 5000,
        Ap = 12, MaxAp = 12, Mp = 6, MaxMp = 6,
    };

    private static Dofus2SpellLevel Sure(int spell) => Dofus2Spells.Level(spell, 1)! with { CriticalFailure = 0, CriticalHit = 0 };

    private static Task Cast(Dofus2Fight fight, Dofus2Fighter by, int spell, int cell) => fight.CastAsync(by, Sure(spell), cell);

    /// <summary>A blow, or any other single row, of so much.</summary>
    private static Task Do(Dofus2Fight fight, Dofus2Fighter by, Dofus2Fighter to, int effect, int amount) =>
        fight.CastAsync(by, Sure(161) with
        {
            Effects = [new Dictionary<string, object?> { ["effectId"] = effect, ["diceNum"] = amount, ["rawZone"] = "P" }], Criticals = [],
        }, to.Cell);

    private static (Dofus2Fight Fight, Dofus2Fighter One, Dofus2Fighter Other) Two(int away = 1)
    {
        var (one, other) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 1, Cell(away, 0)));
        var fight = Dofus2Fight.Of(_map, one, other);
        one.StartTurn();
        return (fight, one, other);
    }

    private static int Given(Dofus2Fighter fighter, string stat) => fighter.Buffs.Where(b => b.Stat == stat).Sum(b => b.Delta);

    [Fact]
    public void Every_row_of_the_file_is_one_of_its_spell_and_a_lasting_one_if_it_only_waits()
    {
        if (!Ready()) return;
        Assert.NotEmpty(Dofus2Triggers.Entries);
        foreach (var entry in Dofus2Triggers.Entries)
            Assert.True(Dofus2Spells.Level(entry.Spell, 1)!.Effects.Select(Dofus2Effects.Row).Count(r => entry.Fits(r) && (r.Duration != 0 || entry.Rule.OnTheSpot))
                >= (entry.Nth ?? 1), $"no row for {entry}");
    }

    [Fact]
    public async Task A_blow_sets_off_what_waits_for_one_each_time()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        var friend = Fighter(3, 1, Cell(1, 1));
        fight = Dofus2Fight.Of(_map, one, other, friend);
        await Cast(fight, other, GivesApWhenHit, friend.Cell);
        Assert.Equal((12, 0), (friend.Ap, Given(friend, "ap")));
        await Do(fight, one, friend, Fire, 10);
        Assert.Equal((14, 2), (friend.Ap, Given(friend, "ap")));
        await Do(fight, one, friend, Fire, 0);
        Assert.Equal(14, friend.Ap);
        await Do(fight, one, friend, Air, 10);
        Assert.Equal(16, friend.Ap);
    }

    [Fact]
    public async Task Each_element_sets_off_its_own_row()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, other, ResistsWhatHits, other.Cell);
        await Do(fight, one, other, Water, 10);
        Assert.Equal("waterResist", Assert.Single(other.Buffs, b => b.Stat is not null).Stat);

        await Cast(fight, one, KillsOnEarth, one.Cell);
        Assert.True(other.Alive, "it killed at once");
        await Do(fight, one, other, Fire, 10);
        Assert.True(other.Alive, "fire killed it");
        await Do(fight, one, other, Earth, 10);
        Assert.False(other.Alive);
    }

    [Theory]
    [InlineData(Moods, new[] { Air, 30, Water, 29, Fire, 30, Earth, 29 })]
    [InlineData(FourMoods, new[] { Air, 35, Water, 36, Fire, 37, Earth, 38 })]
    public async Task A_boss_takes_the_mood_of_the_element_that_hits_it(int spell, int[] moods)
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        var states = moods.Where((_, i) => i % 2 == 1).ToHashSet();
        await Do(fight, one, other, moods[0], 0);
        await Cast(fight, other, spell, other.Cell);
        Assert.DoesNotContain(other.Buffs, b => states.Contains(b.State));
        for (int i = 0; i < moods.Length; i += 2)
        {
            // Even a blow that takes no life changes it.
            await Do(fight, one, other, moods[i], 0);
            Assert.Equal(moods[i + 1], Assert.Single(other.Buffs, b => states.Contains(b.State)).State);
        }
        int mood = moods[^1];
        await Do(fight, one, other, Neutral, 10);
        Assert.True(other.Holds(mood), "a neutral blow changed the mood");
    }

    [Fact]
    public async Task Near_and_far_blows_set_off_different_rows()
    {
        if (!Ready()) return;
        foreach (var (spell, away, set) in new[] { (Near, 1, true), (Near, 3, false), (Far, 1, false), (Far, 3, true) })
        {
            var (fight, one, other) = Two(away);
            await Cast(fight, other, spell, other.Cell);
            Assert.Equal(0, Given(other, "damage"));
            await Do(fight, one, other, Neutral, 10);
            Assert.Equal(set ? 100 : 0, Given(other, "damage"));
        }
    }

    [Fact]
    public async Task A_wound_waits_for_a_heal_and_its_twin_does_not()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, HurtsWhoHeals, other.Cell);
        Assert.InRange(5000 - other.Life, 46, 65);
        await fight.EachTurnAsync(other);
        int before = other.Life;
        Assert.InRange(5000 - before, 46, 65);
        await Do(fight, one, other, 143, 10);
        Assert.InRange(before + 10 - other.Life, 21, 30);
    }

    [Fact]
    public async Task A_wound_set_off_by_a_blow_does_not_set_itself_off()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, HurtsAgain, other.Cell);
        int first = 5000 - other.Life;
        Assert.InRange(first, 51, 70);
        await Do(fight, one, other, Fire, 10);
        Assert.InRange(5000 - other.Life - first - 10, 26, 35);
        var friend = Fighter(3, 1, Cell(1, 1));
        friend.Life = 1000;
        fight = Dofus2Fight.Of(_map, one, other, friend);
        await Cast(fight, other, HealsAndHealsAgain, friend.Cell);
        int healed = friend.Life;
        Assert.InRange(healed, 1021, 1030);
        await Do(fight, one, friend, Fire, 100);
        Assert.InRange(friend.Life, healed - 59, healed - 40);
    }

    [Fact]
    public async Task Points_taken_set_off_what_waits_for_them_dodged_or_not()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, other, ApWhenRobbed, other.Cell);
        for (int i = 1; i <= 3; i++)
        {
            await Do(fight, one, other, 101, 1);
            Assert.Equal(2 * i, other.Buffs.Where(b => b.SpellId == ApWhenRobbed).Sum(b => b.Stat == "ap" ? b.Delta : 0));
        }
        (fight, one, other) = Two();
        var friend = Fighter(3, 1, Cell(1, 1));
        fight = Dofus2Fight.Of(_map, one, other, friend);
        await Cast(fight, other, PointsForPoints, friend.Cell);
        await Do(fight, one, friend, 169, 1);
        Assert.Equal((2, 0), (friend.Buffs.Where(b => b.SpellId == PointsForPoints).Sum(b => b.Stat == "ap" ? b.Delta : 0), Mp()));
        await Do(fight, one, friend, 168, 1);
        Assert.Equal(2, Mp());

        int Mp() => friend.Buffs.Where(b => b.SpellId == PointsForPoints).Sum(b => b.Stat == "mp" ? b.Delta : 0);
    }

    [Fact]
    public async Task A_vitality_bonus_that_ends_kills_nobody_and_the_clients_hear_of_it_once()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, 2954, one.Cell);
        int bonus = one.MaxLife - 5000;
        Assert.True(bonus > 0);
        one.Life = 10;
        foreach (var buff in one.Buffs.ToList()) Dofus2Fight.Remove(one, buff);
        Assert.Equal((1, 5000, bonus - 9), (one.Life, one.MaxLife, one.Forgiven));
        await fight.EachTurnAsync(other);
        Assert.Equal((1, 0), (one.Life, one.Forgiven));
    }

    [Fact]
    public async Task A_curse_waits_for_the_turn_of_whoever_carries_it()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, Curse, other.Cell);
        await Do(fight, one, other, Fire, 10);
        Assert.Equal(4990, other.Life);
        await fight.EachTurnAsync(other);
        Assert.Equal((4990 - 666, 5000), (other.Life, one.Life));
    }

    [Fact]
    public async Task A_ray_spreads_at_the_start_of_the_turn()
    {
        if (!Ready()) return;
        var (boss, hit, friend) = (Fighter(1, 0, Cell(5, 2)), Fighter(2, 1, Cell(0, 0)), Fighter(3, 1, Cell(1, 0)));
        var fight = Dofus2Fight.Of(_map, boss, hit, friend);
        await Cast(fight, boss, Ray, hit.Cell);
        Assert.Equal((5000, 5000), (hit.Life, friend.Life));
        await fight.EachTurnAsync(hit);
        Assert.InRange(5000 - friend.Life, 51 / 2, 60);
        Assert.Contains(friend.Buffs, b => b.EffectId == 792 && b.Row.DiceNum == SecondRay);
        int before = hit.Life;
        await fight.EachTurnAsync(friend);
        Assert.True(hit.Life < before, "the second ray did not come back");
    }

    [Fact]
    public async Task A_boss_tires_at_the_end_of_its_turn()
    {
        if (!Ready()) return;
        var (fight, _, other) = Two();
        await Cast(fight, other, TiresAtTheEnd, other.Cell);
        Assert.Equal((6, 12), (other.Mp, Given(other, "ap")));
        await fight.LastEffectsAsync(other);
        Assert.Equal(3, other.Mp);
    }

    [Fact]
    public async Task Whoever_carries_a_bomb_makes_it_go_off()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two(2);
        var friend = Fighter(3, 0, Cell(0, 1));
        fight = Dofus2Fight.Of(_map, one, friend, other);
        await Cast(fight, one, Explodes, one.Cell);
        await Do(fight, friend, one, Fire, 10);
        // Its allies are only hurt; it and its enemies near by die of it.
        Assert.False(one.Alive);
        Assert.False(other.Alive);
        Assert.InRange(5000 - friend.Life, 181, 220);
    }

    [Fact]
    public void A_monster_is_glad_to_cast_what_waits()
    {
        if (!Ready()) return;
        var (_, one, other) = Two();
        double Worth(int spell, Dofus2Fighter on) => Dofus2Effects.RowsOf(Sure(spell), false).Where(r => r.EffectId != 1).Sum(r => Dofus2Fight.WorthOn(one, on, Sure(spell), r));
        // Poisons on the points spent.
        Assert.True(Worth(3239, other) > 0, "a poison on the points spent is worth nothing");
        Assert.True(Worth(3239, one) < 0);
        Assert.True(Worth(GivesApWhenHit, Fighter(3, 0, Cell(0, 1))) > 0);
        Assert.InRange(Worth(KillsOnEarth, other), 1, 100);
        Assert.True(Worth(Curse, other) > 0);
        Assert.True(Worth(Ray, other) > 0);
    }

    [Fact]
    public async Task Vertigo_does_not_poison_whoever_carries()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, 693, other.Cell);
        await Cast(fight, one, 694, one.Cell);
        Assert.Contains(other.Buffs, b => b.SpellId == 694);
        Assert.DoesNotContain(one.Buffs, b => b.SpellId == 694);
    }

    [Fact]
    public async Task Monsters_and_weapons_take_kamas()
    {
        if (!Ready()) return;
        var (seat, _) = await EstateSeat.SitAsync(Dofus2Maps.Start.MapId, Dofus2Maps.Start.CellId, 1000);
        using var _seat = seat;
        var kind = Dofus2Monsters.Kind(31)!;
        var me = Fighter(1, 0, Cell(0, 0), seat.Player);
        var coffer = new Dofus2Fighter
        {
            Id = 2, Team = 1, Kind = kind, Grade = 1, Look = kind.Look, Level = 100, Cell = Cell(1, 0), Life = 5000, MaxLife = 5000,
            Ap = 12, MaxAp = 12, Mp = 6, MaxMp = 6,
        };
        var fight = Dofus2Fight.Of(_map, me, coffer);
        Assert.True(Dofus2Effects.RowsOf(Sure(RobsKamas), false).Sum(r => Dofus2Fight.WorthOn(coffer, me, Sure(RobsKamas), r)) > 0);
        await Cast(fight, coffer, RobsKamas, me.Cell);
        long left = seat.Player.Progress.Kamas;
        Assert.InRange(left, 0, 999);

        var knives = Dofus2Weapons.BlowOf(new Dofus2Item { Uid = -40, Gid = 6924, Quantity = 1, Position = Dofus2Weapons.Slot })!;
        await fight.CastAsync(me, knives with { CriticalFailure = 0, CriticalHit = 0 }, coffer.Cell);
        Assert.True(seat.Player.Progress.Kamas > left, "the knives took no kamas");
        Assert.True(coffer.Life < 5000);
    }

    [Theory]
    [InlineData(2986, 105, 3015, 2987)]
    [InlineData(2987, 106, 3016, 2986)]
    public async Task A_crater_boss_only_stops_whoever_holds_the_state_of_the_other(int blow, int gives, int stop, int others)
    {
        if (!Ready()) return;
        var (fight, boss, foe) = Two();
        await Cast(fight, boss, stop, foe.Cell);
        Assert.DoesNotContain(foe.Buffs, b => b.EffectId == 140);
        Assert.Contains(foe.Buffs, b => b.EffectId == 781);

        await Cast(fight, boss, blow, foe.Cell);
        Assert.True(foe.Holds(gives), "the blow gave no state");
        Assert.False(boss.Holds(gives));
        Assert.Equal(boss.MaxLife, boss.Life);
        Assert.True(foe.Life > foe.MaxLife * 3 / 4, "the half of its life went without the state that asks for it");

        await Cast(fight, boss, others, foe.Cell);
        await Cast(fight, boss, stop, foe.Cell);
        Assert.Contains(foe.Buffs, b => b.EffectId == 140);
    }

    [Fact]
    public async Task Whoever_carries_a_skipped_turn_that_waits_only_skips_it_once_hurt()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, 1036, other.Cell);
        // The spell itself bites, and must not set off what it has just left.
        Assert.DoesNotContain(other.Buffs, b => b.EffectId == 140 && b.On == Dofus2Trigger.None);
        await Do(fight, one, other, Fire, 10);
        Assert.Contains(other.Buffs, b => b.EffectId == 140 && b.On == Dofus2Trigger.None);
    }

    [Theory]
    [InlineData(1055, Air, "airResist")]
    [InlineData(1055, Water, "waterResist")]
    [InlineData(1055, Fire, "fireResist")]
    [InlineData(1055, Earth, "earthResist")]
    public async Task A_curse_lowers_the_resistance_to_what_hits(int spell, int element, string stat)
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, spell, other.Cell);
        Assert.DoesNotContain(other.Buffs, b => b.Stat is not null);
        await Do(fight, one, other, element, 10);
        var worse = Assert.Single(other.Buffs, b => b.Stat is not null);
        Assert.Equal((stat, true), (worse.Stat, worse.Delta < 0));
    }

    [Fact]
    public async Task A_boss_hardens_against_every_element_but_the_one_that_hits_it()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two(2);
        await Cast(fight, other, 1039, other.Cell);
        int neutral = Given(other, "neutralResist");
        Assert.Equal(0, Given(other, "earthResist"));
        await Do(fight, one, other, Water, 10);
        Assert.Equal((0, true, true, true, neutral), (Math.Max(0, Given(other, "waterResist")), Given(other, "earthResist") > 0,
            Given(other, "fireResist") > 0, Given(other, "airResist") > 0, Given(other, "neutralResist")));
    }

    [Theory]
    [InlineData(1149)]
    [InlineData(1162)]
    [InlineData(1264)]
    public async Task A_boon_waits_for_the_first_blow(int spell)
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        var by = spell == 1264 ? other : spell == 1149 ? Fighter(3, 1, Cell(1, 1)) : one;
        fight = Dofus2Fight.Of(_map, one, other, Fighter(4, 1, Cell(3, 2)));
        await Cast(fight, by, spell, other.Cell);
        int before = other.Buffs.Where(b => b.Stat is not null).Sum(b => b.Delta);
        await Do(fight, one, other, Fire, 10);
        Assert.True(other.Buffs.Where(b => b.Stat is not null).Sum(b => b.Delta) > before, string.Join(", ", other.Buffs.Select(b => $"{b.EffectId} {b.Stat} {b.Delta} {b.On}")));
    }

    [Fact]
    public async Task A_disease_makes_every_blow_cost_more()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, 1139, other.Cell);
        int life = other.Life;
        await Do(fight, one, other, Fire, 10);
        Assert.True(life - other.Life > 10, $"{life - other.Life} lost");
    }
}
