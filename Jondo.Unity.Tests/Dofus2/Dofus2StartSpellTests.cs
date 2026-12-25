using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What monsters cast on themselves as they come into a fight (content/dofus2/monster_start_spells.json), and how to undo it.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2StartSpellTests
{
    private const int Fixed = 6, Carried = 8, Invulnerable = 56, Heavy = 63, Ate = 64;
    private const int Pushes = 5, Fire = 99, Heals = 108, Dispels = 132, Kills = 141, GlyphAtStart = 401, GlyphAtEnd = 402, TakesAp = 168, TakesMp = 169;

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

    private static Dofus2Fighter Monster(int id, int kind, int cell, int team = 1, Dofus2Fighter? summoner = null) => new()
    {
        Id = id, Team = team, Kind = Dofus2Monsters.Kind(kind)!, Grade = 1, Look = new EntityLook(), Level = 100, Cell = cell,
        Life = 5000, MaxLife = 5000, Ap = 20, MaxAp = 20, Mp = 6, MaxMp = 6, Summoner = summoner,
    };

    private static int Given(Dofus2Fighter fighter, string stat) => fighter.Buffs.Where(b => b.Stat == stat).Sum(b => b.Delta);

    private static async Task<Dofus2Fight> Begun(params Dofus2Fighter[] fighters)
    {
        var fight = Dofus2Fight.Of(_map, fighters);
        foreach (var fighter in fighters) fighter.StartTurn();
        await fight.StartSpellsAsync();
        return fight;
    }

    private static async Task<bool> Hurts(Dofus2Fight fight, Dofus2Fighter by, Dofus2Fighter to)
    {
        int life = to.Life;
        await Do(fight, by, to, Fire, 10);
        return to.Life < life;
    }

    private static void Give(Dofus2Fighter fighter, int state) => fighter.Buffs.Add(new Dofus2Buff
    {
        Uid = (uint)(90000 + state), EffectId = 950, SpellId = 0, Source = fighter, AliveSource = fighter.Id, Turns = -1, State = state,
        Row = new Dofus2EffectRow(950, 0, 0, state, -1, 0, 'P', 0, 0, 0),
    });

    [Fact]
    public void Every_row_of_the_file_exists_in_the_client()
    {
        if (!Ready()) return;
        Assert.NotEmpty(Dofus2StartSpells.Rows);
        foreach (var (monster, spell, grade) in Dofus2StartSpells.Rows)
        {
            Assert.True(Dofus2Monsters.Kind(monster) is not null, $"no monster {monster}");
            Assert.True(Dofus2Spells.Level(spell, grade) is { } level && level.Level == grade, $"no level {grade} of spell {spell}");
        }
    }

    [Fact]
    public async Task Every_monster_of_the_file_begins_a_fight_with_a_player()
    {
        if (!Ready()) return;
        foreach (var (monster, spell, _) in Dofus2StartSpells.Rows)
        {
            var (player, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, monster, Cell(3, 1)));
            int life = player.Life;
            await Begun(player, boss);
            Assert.True(player.Alive && boss.Alive && player.Life >= life, $"{monster} with {spell}");
            Assert.False(player.Holds(Invulnerable), $"{monster} makes the player invulnerable");
        }
    }

    [Fact]
    public async Task Kordis_begins_invulnerable_and_eats_a_summon_to_lay_the_glyph_that_frees_him()
    {
        if (!Ready()) return;
        var (player, kordis) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2822, Cell(1, 0)));
        var summon = Monster(-1, 2934, Cell(1, 1), 0, player);
        var fight = await Begun(player, kordis, summon);
        Assert.True(kordis.Holds(Invulnerable) && kordis.Holds(Heavy));
        Assert.False(player.Holds(Invulnerable));
        Assert.False(await Hurts(fight, player, kordis));

        await Cast(fight, kordis, 1961, player.Cell);
        Assert.True(player.Alive, "it ate a character");
        Assert.False(kordis.Holds(Ate));
        await Cast(fight, kordis, 1961, summon.Cell);
        Assert.False(summon.Alive);
        Assert.True(kordis.Alive && kordis.Holds(Ate));

        await Cast(fight, kordis, 1958, Cell(5, 0));
        await fight.GlyphsAsync(kordis, GlyphAtStart);
        Assert.True(kordis.Holds(Invulnerable), "he was not on the glyph");
        await Do(fight, player, kordis, Pushes, 2);
        Assert.Equal(Cell(3, 0), kordis.Cell);
        await fight.GlyphsAsync(kordis, GlyphAtStart);
        Assert.False(kordis.Holds(Invulnerable));
        Assert.True(await Hurts(fight, player, kordis));
    }

    [Fact]
    public async Task Kordis_opens_up_once_he_holds_his_three_rays()
    {
        if (!Ready()) return;
        var (player, kordis) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2822, Cell(3, 0)));
        var fight = await Begun(player, kordis);
        foreach (int state in new[] { 70, 71, 72 }) Give(kordis, state);
        await fight.AiTurnAsync(kordis);
        Assert.False(kordis.Holds(Invulnerable) || kordis.Holds(70));
    }

    [Fact]
    public async Task An_ordinary_monster_answers_each_blow_with_its_starting_spell()
    {
        if (!Ready()) return;
        var (player, monster) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2951, Cell(2, 0)));
        var fight = await Begun(player, monster);
        Assert.Equal(5000, player.Life);
        Assert.True(await Hurts(fight, player, monster));
        Assert.True(player.Life < 5000);
    }

    [Fact]
    public async Task A_summoned_monster_casts_its_own_and_the_Hamrack_frees_Ben()
    {
        if (!Ready()) return;
        var (player, ben) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2877, Cell(1, 0)));
        var fight = await Begun(player, ben);
        Assert.True(ben.Holds(Invulnerable));
        await Cast(fight, ben, 2299, Cell(1, 1));
        var hamrack = Assert.Single(fight.SummonsOf(ben));
        Assert.True(hamrack.Holds(Invulnerable) && hamrack.Holds(Fixed) && hamrack.Holds(Heavy));
        await Cast(fight, hamrack, 2618, ben.Cell);
        Assert.False(hamrack.Alive);
        Assert.True(await Hurts(fight, player, ben));
    }

    [Fact]
    public async Task Healing_a_player_next_to_the_boss_frees_it_and_a_dead_ally_strengthens_it()
    {
        if (!Ready()) return;
        var (healer, hurt) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 0, Cell(2, 0)));
        var (boss, ally) = (Monster(3, 2848, Cell(3, 0)), Monster(4, 2934, Cell(5, 2)));
        var fight = await Begun(healer, hurt, boss, ally);
        hurt.Life = 1000;
        Assert.False(await Hurts(fight, healer, boss));
        await Do(fight, healer, ally, Kills, 1);
        Assert.Equal(1000, Given(boss, "vitality"));
        Assert.True(boss.Holds(Invulnerable));
        await Do(fight, healer, hurt, Heals, 50);
        Assert.True(await Hurts(fight, healer, boss));
    }

    [Fact]
    public async Task Pushing_Jalamut_frees_him_and_crashing_him_kills_whoever_is_in_line()
    {
        if (!Ready()) return;
        var (player, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2854, Cell(1, 0)));
        var (friend, wall) = (Fighter(3, 0, Cell(5, 2)), Monster(4, 2934, Cell(4, 0)));
        var fight = await Begun(player, boss, friend, wall);
        Assert.False(await Hurts(fight, player, boss));
        await Do(fight, player, boss, Pushes, 1);
        Assert.True(player.Alive);
        Assert.True(await Hurts(fight, player, boss));
        await Do(fight, player, boss, Pushes, 3);
        Assert.False(player.Alive);
        Assert.True(friend.Alive);
    }

    [Fact]
    public async Task The_YeChTi_is_free_after_eating_someone()
    {
        if (!Ready()) return;
        var (player, eaten, boss) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 0, Cell(2, 0)), Monster(3, 2906, Cell(1, 0)));
        var fight = await Begun(player, eaten, boss);
        Assert.False(await Hurts(fight, player, boss));
        await Cast(fight, boss, 2191, eaten.Cell);
        Assert.False(eaten.Alive);
        Assert.True(await Hurts(fight, player, boss));
    }

    [Fact]
    public async Task A_player_crashed_next_to_the_Obsidiantre_frees_it()
    {
        if (!Ready()) return;
        var (player, thrown, boss) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 0, Cell(1, 0)), Monster(3, 2924, Cell(3, 0)));
        var fight = await Begun(player, thrown, boss);
        await Do(fight, player, thrown, Pushes, 1);
        Assert.True(boss.Holds(Invulnerable), "it was not crashed");
        await Do(fight, player, thrown, Pushes, 2);
        Assert.True(await Hurts(fight, player, boss));
    }

    [Fact]
    public async Task N_is_free_when_an_ally_it_strengthened_dies_next_to_it_and_brings_it_back()
    {
        if (!Ready()) return;
        var (player, n, ally) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2942, Cell(1, 0)), Monster(3, 2934, Cell(2, 0)));
        var fight = await Begun(player, n, ally);
        await Do(fight, player, ally, Kills, 1);
        Assert.True(n.Holds(Invulnerable), "it had not strengthened it");
        await Cast(fight, n, 2403, Cell(2, 0));
        Assert.True(ally.Alive);
        await Cast(fight, n, 2401, ally.Cell);
        await Do(fight, player, ally, Kills, 1);
        Assert.False(n.Holds(Invulnerable));
    }

    [Fact]
    public async Task The_Tengu_opens_up_with_the_states_his_two_companions_give()
    {
        if (!Ready()) return;
        var (pusher, striker) = (Fighter(1, 0, Cell(1, 2)), Fighter(2, 0, Cell(4, 1)));
        var (tengu, yokai, yomi) = (Monster(3, 2967, Cell(1, 0)), Monster(4, 2888, Cell(2, 2)), Monster(5, 2891, Cell(4, 0)));
        var fight = await Begun(pusher, striker, tengu, yokai, yomi);
        Assert.False(await Hurts(fight, pusher, tengu));
        await Do(fight, pusher, yokai, Pushes, 1);
        Assert.True(tengu.Holds(87));
        await Do(fight, striker, yomi, Fire, 10);
        Assert.True(tengu.Holds(86));
        await fight.AiTurnAsync(tengu);
        Assert.False(tengu.Holds(Invulnerable));
    }

    [Fact]
    public async Task What_falls_with_its_summoner_takes_whoever_is_near()
    {
        if (!Ready()) return;
        var (player, near, far) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 0, Cell(3, 1)), Monster(4, 2934, Cell(5, 2)));
        var summon = Monster(-1, 2971, Cell(3, 0), 1, far);
        var fight = await Begun(player, near, far, summon);
        Assert.False(await Hurts(fight, player, summon));
        await Do(fight, player, summon, Kills, 1);
        Assert.True(!near.Alive && player.Alive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_Tejossus_is_free_when_a_summon_hits_it_even_after_a_dispel(bool dispelled)
    {
        if (!Ready()) return;
        var (player, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2986, Cell(1, 0)));
        var summon = Monster(-1, 2934, Cell(1, 1), 0, player);
        var fight = await Begun(player, boss, summon);
        Assert.False(await Hurts(fight, player, boss));
        if (dispelled) await Do(fight, player, boss, Dispels, 0);
        Assert.True(boss.Holds(Invulnerable));
        await Do(fight, summon, boss, Fire, 10);
        Assert.True(await Hurts(fight, player, boss));
    }

    /// <summary>The beginning of a fighter's turn, as the fight goes through it.</summary>
    private static async Task Turn(Dofus2Fight fight, Dofus2Fighter fighter)
    {
        fighter.StartTurn();
        fight.CountDown(fighter);
        fight.CountDownMarks(fighter);
        await fight.EachTurnAsync(fighter);
        await fight.GlyphsAsync(fighter, GlyphAtStart);
    }

    private static async Task End(Dofus2Fight fight, Dofus2Fighter fighter)
    {
        await fight.GlyphsAsync(fighter, GlyphAtEnd);
        await fight.LastEffectsAsync(fighter);
    }

    /// <summary>A state put on somebody by a spell, for a turn.</summary>
    private static Task Put(Dofus2Fight fight, Dofus2Fighter by, Dofus2Fighter to, int state) => fight.CastAsync(by, Sure(161) with
    {
        Effects = [new Dictionary<string, object?> { ["effectId"] = 950, ["value"] = state, ["duration"] = 1, ["rawZone"] = "P" }], Criticals = [],
    }, to.Cell);

    [Fact]
    public async Task Whoever_hits_2864_from_the_next_cell_opens_him_until_the_next_foe_plays()
    {
        if (!Ready()) return;
        var (player, archer, boss) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 0, Cell(5, 0)), Monster(3, 2864, Cell(1, 0)));
        var fight = await Begun(player, archer, boss);
        await Turn(fight, player);
        Assert.True(boss.Holds(Invulnerable) && !player.Holds(Invulnerable) && !archer.Holds(Invulnerable));
        Assert.False(await Hurts(fight, archer, boss));
        Assert.True(boss.Holds(Invulnerable), "a blow from afar opened him");
        await Do(fight, player, boss, Fire, 10);
        Assert.False(boss.Holds(Invulnerable));
        Assert.True(await Hurts(fight, archer, boss));
        await Turn(fight, archer);
        Assert.False(await Hurts(fight, archer, boss));
    }

    [Fact]
    public async Task Whoever_crashes_near_2864_dies_and_nobody_else()
    {
        if (!Ready()) return;
        var (player, wall, boss) = (Fighter(1, 0, Cell(2, 0)), Fighter(2, 0, Cell(5, 2)), Monster(3, 2864, Cell(1, 0)));
        var block = Monster(4, 2934, Cell(4, 0));
        var fight = await Begun(player, wall, boss, block);
        await Do(fight, boss, player, Pushes, 4);
        Assert.False(player.Alive);
        Assert.True(wall.Alive && boss.Alive);
    }

    [Fact]
    public async Task The_blows_2819_takes_strengthen_3106_and_nothing_makes_him_invulnerable()
    {
        if (!Ready()) return;
        var (player, boss, friend) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2819, Cell(2, 0)), Monster(3, 3106, Cell(4, 1)));
        var fight = await Begun(player, boss, friend);
        await Do(fight, player, boss, TakesMp, 1);
        Assert.Equal((3, 0), (Given(boss, "range"), Given(player, "range")));
        int mp = Given(boss, "mp");
        await Put(fight, player, boss, Carried);
        Assert.Equal(mp + 2, Given(boss, "mp"));
        Assert.True(await Hurts(fight, player, boss));
        Assert.Equal((100, 0, 0), (Given(friend, "damage"), Given(player, "damage"), Given(boss, "damage")));
        Assert.True(friend.MaxLife > 5000 && player.MaxLife == 5000);
        Assert.True(await Hurts(fight, player, boss));
        Assert.False(boss.Holds(Invulnerable) || player.Holds(Invulnerable));
    }

    [Fact]
    public async Task The_level_of_the_spell_of_2819_is_his_own_grade()
    {
        if (!Ready()) return;
        Assert.Equal((1, 5), (Dofus2StartSpells.Of(2819, 1)!.Level, Dofus2StartSpells.Of(2819, 5)!.Level));
        Assert.Equal(1, Dofus2StartSpells.Of(2864, 5)!.Level);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task What_2908_waits_for_comes_after_5_10_and_15_of_its_turns()
    {
        if (!Ready()) return;
        var (player, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2908, Cell(3, 0)));
        var fight = await Begun(player, boss);
        Assert.True(boss.Holds(Invulnerable) && !player.Holds(Invulnerable));
        (boss.Life, player.Life) = (1000, 1000);
        for (int turn = 1; turn <= 16; turn++)
        {
            await Turn(fight, boss);
            int gone = System.Math.Min(turn / 5, 3);
            Assert.Equal((turn, 1000 + 500 * gone, 100 * gone), (turn, boss.Life, Given(boss, "damage")));
        }
        Assert.Equal(0, Given(player, "damage"));
        await Turn(fight, player);
        Assert.True(player.Life < 1000, "the players' turns begin with a blow");
    }

    [Fact]
    public async Task The_2908_opens_itself_and_can_be_beaten_from_then_on()
    {
        if (!Ready()) return;
        var (player, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2908, Cell(3, 0)));
        var fight = await Begun(player, boss);
        Assert.False(await Hurts(fight, player, boss));
        await Turn(fight, boss);
        await fight.AiTurnAsync(boss);
        Assert.False(boss.Holds(Invulnerable));
        await End(fight, boss);
        Assert.False(boss.Holds(Invulnerable), "the dispel of its own turn closed it again");
        await Turn(fight, player);
        Assert.True(await Hurts(fight, player, boss));
        await Do(fight, player, boss, Kills, 1);
        Assert.False(boss.Alive);
    }

    [Fact]
    public async Task On_its_sixth_turn_2909_heals_everybody_and_sends_the_players_back_without_their_summons()
    {
        if (!Ready()) return;
        var (player, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2909, Cell(4, 0)));
        var summon = Monster(-1, 2934, Cell(1, 2), 0, player);
        var fight = await Begun(player, boss, summon);
        await Do(fight, player, boss, TakesAp, 1);
        Assert.Equal((300, 0), (Given(boss, "damage"), Given(player, "damage")));
        player.Cell = Cell(1, 1);
        (player.Life, boss.Life) = (1000, 1000);
        for (int turn = 1; turn <= 5; turn++) await Turn(fight, boss);
        Assert.True(summon.Alive);
        Assert.Equal((Cell(1, 1), 1000, 1000), (player.Cell, player.Life, boss.Life));
        await Turn(fight, boss);
        Assert.False(summon.Alive);
        Assert.Equal((Cell(0, 0), 5000, 5000), (player.Cell, player.Life, boss.Life));
        Assert.True(await Hurts(fight, player, boss));
    }

    [Fact]
    public async Task The_2910_answers_each_element_being_carried_and_the_deaths_of_its_side()
    {
        if (!Ready()) return;
        var (player, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 2910, Cell(1, 0)));
        var (friend, other) = (Monster(3, 2934, Cell(4, 0)), Monster(4, 2934, Cell(5, 2)));
        var fight = await Begun(player, boss, friend, other);
        Assert.True(boss.Holds(Fixed) && !player.Holds(Fixed));
        Assert.True(await Hurts(fight, player, boss));
        Assert.Equal((100, 0), (Given(boss, "fireResist"), Given(boss, "waterResist")));
        Assert.Equal((0, 0), (Given(player, "fireResist"), Given(friend, "fireResist")));

        // Whoever is carried: one of its side gains by it, a player pays.
        await Put(fight, boss, friend, Carried);
        Assert.Equal((2, 2, 2), (Given(friend, "ap"), Given(friend, "mp"), Given(friend, "range")));
        await Put(fight, boss, player, Carried);
        Assert.Equal((0, -3, 0), (Given(player, "ap"), Given(player, "mp"), Given(player, "range")));

        int ap = Given(boss, "ap");
        await Do(fight, player, other, Kills, 1);
        Assert.Equal(ap + 3, Given(boss, "ap"));
        Assert.Equal(0, Given(player, "ap"));
        (friend.Life, player.Life) = (1000, 1000);
        await Do(fight, player, boss, Kills, 1);
        Assert.False(boss.Alive);
        Assert.Equal((5000, 1000), (friend.Life, player.Life));
    }

    [Fact]
    public async Task Whoever_ends_its_turn_where_it_began_against_2968_dies_and_whoever_walks_off_lives()
    {
        if (!Ready()) return;
        var (still, walker, boss) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 0, Cell(2, 0)), Monster(3, 2968, Cell(5, 2)));
        var fight = await Begun(still, walker, boss);
        await Turn(fight, still);
        Assert.True(still.Alive, "it died before it could walk");
        await End(fight, still);
        Assert.False(still.Alive);

        for (int turn = 0; turn < 3; turn++)
        {
            await Turn(fight, walker);
            Assert.True(walker.Alive, $"dead as turn {turn} began");
            await fight.SendMoveAsync(walker, [(uint)walker.Cell, (uint)Cell(3 + turn, 0)], Cell(3 + turn, 0), 1);
            await End(fight, walker);
            Assert.True(walker.Alive && walker.Cell == Cell(3 + turn, 0), $"dead as turn {turn} ended");
            await Turn(fight, boss);
            await End(fight, boss);
        }
        Assert.True(boss.Alive);
        Assert.True(await Hurts(fight, walker, boss));
    }

    [Theory]
    [InlineData(2970)]
    [InlineData(3234)]
    public async Task The_death_of_one_of_its_side_strengthens_the_monster_for_a_turn(int kind)
    {
        if (!Ready()) return;
        var (player, boss, friend) = (Fighter(1, 0, Cell(0, 0)), Monster(2, kind, Cell(3, 0)), Monster(3, 2934, Cell(5, 1)));
        var fight = await Begun(player, boss, friend);
        await Do(fight, player, friend, Kills, 1);
        Assert.Equal((1000, 1), (Given(boss, "damage"), Given(boss, "mp")));
        Assert.Equal((0, 0), (Given(player, "damage"), Given(player, "mp")));
        await Turn(fight, friend);
        Assert.Equal(0, Given(boss, "damage"));
        Assert.True(await Hurts(fight, player, boss));
    }

    [Fact]
    public async Task Players_heal_nothing_against_2992_and_its_death_strengthens_its_side_only()
    {
        if (!Ready()) return;
        var (player, healer) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 0, Cell(0, 1)));
        var (boss, friend) = (Monster(3, 2992, Cell(3, 0)), Monster(4, 2934, Cell(5, 1)));
        var fight = await Begun(player, healer, boss, friend);
        (player.Life, friend.Life) = (1000, 1000);
        await Do(fight, healer, player, Heals, 100);
        Assert.Equal(1000, player.Life);
        await Do(fight, boss, friend, Heals, 100);
        Assert.True(friend.Life > 1000);
        await Do(fight, player, boss, Kills, 1);
        Assert.False(boss.Alive);
        Assert.Equal((5000, 1000), (friend.Life, player.Life));
        Assert.Equal((500, 0, 0), (Given(friend, "damage"), Given(player, "damage"), Given(healer, "damage")));
    }

    [Theory]
    [InlineData(3106)]
    [InlineData(3133)]
    public async Task The_monsters_of_2541_heal_when_somebody_leaves_them_and_take_whoever_kills_them_from_the_next_cell(int kind)
    {
        if (!Ready()) return;
        var (player, far, boss) = (Fighter(1, 0, Cell(1, 0)), Fighter(2, 0, Cell(5, 1)), Monster(3, kind, Cell(2, 0)));
        var fight = await Begun(player, far, boss, Monster(4, 2934, Cell(4, -1)));
        Assert.True(await Hurts(fight, far, boss));
        Assert.Equal((20, 0), (Given(boss, "fireResist"), Given(boss, "earthResist")));
        int most = boss.MaxLife;
        await Do(fight, far, boss, TakesAp, 1);
        Assert.Equal(most + 300, boss.MaxLife);

        boss.Life = 1000;
        await fight.SendMoveAsync(far, [(uint)Cell(5, 1), (uint)Cell(5, 2)], Cell(5, 2), 1);
        Assert.Equal(1000, boss.Life);
        await fight.SendMoveAsync(player, [(uint)Cell(1, 0), (uint)Cell(0, 0)], Cell(0, 0), 1);
        Assert.Equal(1100, boss.Life);
        await fight.SendMoveAsync(player, [(uint)Cell(0, 0), (uint)Cell(1, 0)], Cell(1, 0), 1);
        Assert.Equal(1100, boss.Life);

        await Do(fight, far, boss, Kills, 1);
        Assert.True(!boss.Alive && !player.Alive && far.Alive);
    }

    [Fact]
    public async Task The_3221_begins_invulnerable_only_against_a_companion_that_undoes_it()
    {
        if (!Ready()) return;
        var (alone, boss) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 3221, Cell(3, 0)));
        var fight = await Begun(alone, boss);
        Assert.Empty(boss.Buffs);
        Assert.True(await Hurts(fight, alone, boss));

        var (player, shut) = (Fighter(1, 0, Cell(0, 0)), Monster(2, 3221, Cell(3, 0)));
        var companion = Monster(-1, 3224, Cell(1, 1), 0, player);
        fight = await Begun(player, shut, companion);
        Assert.True(shut.Holds(Invulnerable));
        Assert.False(await Hurts(fight, player, shut));
        // The companion's spell cannot be cast in its first two turns; Begun counts as the first.
        for (int turn = 2; turn <= 3; turn++)
        {
            Assert.True(shut.Holds(Invulnerable));
            await Turn(fight, companion);
            await fight.AiTurnAsync(companion);
        }
        Assert.False(shut.Holds(Invulnerable), "the companion did not open it");
        Assert.True(await Hurts(fight, player, shut));
    }
}
