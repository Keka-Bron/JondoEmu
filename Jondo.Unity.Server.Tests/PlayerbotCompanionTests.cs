using System;
using System.Linq;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotCompanionTests
{
    [Fact]
    public void Searches_rotate_classes_without_losing_healing_or_the_front_line()
    {
        int[] all = Enumerable.Range(1, 18).Append(20).ToArray();
        var parties = Enumerable.Range(0, 60).Select(rotation =>
        {
            int[] party = [9];
            while (party.Length < 4)
            {
                int next = PlayerbotPartyComposition.LobbyPreference(all, party, rotation)[0];
                Assert.DoesNotContain(next, party);
                party = party.Append(next).ToArray();
            }
            Assert.Equal(7, party[1]);
            Assert.True(PlayerbotPartyComposition.IsFrontliner(party[2]));
            Assert.Single(party, PlayerbotPartyComposition.IsHealer);
            return party;
        }).ToArray();
        Assert.True(parties.Select(p => p[2]).Distinct().Count() >= 5);
        Assert.True(parties.Select(p => p[3]).Distinct().Count() >= 5);
    }

    [Fact]
    public void Last_seat_waits_for_a_healer_and_a_human_healer_gets_a_frontliner()
    {
        Assert.Empty(PlayerbotPartyComposition.LobbyPreference([8, 9, 10], [11, 13, 14], 4));
        Assert.Equal(15, PlayerbotPartyComposition.LobbyPreference([8, 10, 15], [12], 0)[0]);
        Assert.Equal(1, PlayerbotPartyComposition.LobbyPreference([1, 7, 8], [7], 0)[0]);
        Assert.Equal(8, PlayerbotPartyComposition.LobbyPreference([1, 7, 8], [7, 1], 0)[0]);
    }

    [Fact]
    public void Flexible_seat_includes_melee_and_ranged_breeds()
    {
        int[] all = Enumerable.Range(1, 18).Append(20).ToArray();
        var pool = Enumerable.Range(0, 120).Select(i =>
            PlayerbotPartyComposition.LobbyPreference(all, [9, 7, 1], i)[0]).Distinct().ToArray();
        Assert.Contains(8, pool);
        Assert.Contains(6, pool);
        Assert.Contains(16, pool);
        Assert.Contains(10, pool);
        Assert.Contains(20, pool);
        Assert.DoesNotContain(9, pool);
    }

    private static Fighter Unit(long id, int cell, int life = 1000) => new()
    {
        Id = id, CellId = cell, CurrentHP = life, MaxHP = 1000, CurrentAP = 3,
        CurrentMP = 0, TeamId = id < 0 ? 1 : 0, Level = 100,
        Breed = id < 0 ? 0 : 7, IsMonster = id < 0,
    };
    private static readonly MonsterTactics.Spell Heal = new()
        { Id = 81, Grade = 1, Heal = 100, Cost = 3, MinRange = 0, MaxRange = 9 };
    private static readonly MonsterTactics.Spell Hit = new()
        { Id = 82, Grade = 1, Damage = 200, Cost = 3, MinRange = 1, MaxRange = 9 };

    [Fact]
    public void Rescue_beats_chip_damage_then_switches_to_attack_after_recovery()
    {
        var healer = Unit(1, 300);
        var ally = Unit(2, 286, 180);
        var monster = Unit(-1, 315);
        var board = new MonsterTactics.Board { Fighters = [healer, ally, monster], PartyBot = true };
        var chosen = MonsterTactics.Next(board, healer, [Hit, Heal]);
        Assert.Same(Heal, chosen!.Spell);
        Assert.Same(ally, chosen.Target);
        Assert.Same(Hit, MonsterTactics.Next(board with { PartyBot = false }, healer, [Hit, Heal])!.Spell);
        var planned = MonsterTactics.PlanTurn(board, healer, [Hit, Heal], depth: 2);
        Assert.Same(Heal, planned.First().Spell);
        Assert.Equal(180, ally.CurrentHP);
        ally.CurrentHP = 990;
        Assert.Null(MonsterTactics.Revalidate(board, healer, chosen));
        Assert.Same(Hit, MonsterTactics.Next(board, healer, [Hit, Heal])!.Spell);
    }

    [Fact]
    public void Finish_a_wounded_enemy_and_honor_spell_restrictions()
    {
        var bot = Unit(1, 300);
        var one = Unit(-1, 286);
        var two = Unit(-2, 315, 150);
        var board = new MonsterTactics.Board { Fighters = [bot, one, two], PartyBot = true };
        Assert.Same(two, MonsterTactics.PlanTurn(board, bot, [Hit]).First().Target);
        Assert.Empty(MonsterTactics.PlanTurn(board, bot, [Hit], _ => false));
        bot.CurrentAP = 2;
        Assert.Null(MonsterTactics.Next(board, bot, [Hit]));
    }

    [Fact]
    public void Avoid_killing_an_ally_with_an_area_attack()
    {
        var bot = Unit(1, 300);
        var ally = Unit(2, 286, 30);
        var enemy = Unit(-1, 272, 60);
        var area = new MonsterTactics.Spell
            { Id = 83, Grade = 1, Damage = 100, Cost = 3, MinRange = 1, MaxRange = 9, Zone = 2, HurtsAllies = true };
        var board = new MonsterTactics.Board { Fighters = [bot, ally, enemy], PartyBot = true };
        Assert.True(MapGeometry.Distance(ally.CellId, enemy.CellId) <= 2);
        Assert.Null(MonsterTactics.Next(board, bot, [area]));
        Assert.Same(enemy, MonsterTactics.Next(board, bot, [area, Hit])!.Target);
    }

    [Fact]
    public void Effect_rows_use_effective_heal_and_do_not_spend_points_on_overheal()
    {
        var healer = Unit(1, 300);
        var ally = Unit(2, 286, 190);
        var enemy = Unit(-1, 315);
        var board = new MonsterTactics.Board { Fighters = [healer, ally, enemy], PartyBot = true };
        var cure = new MonsterTactics.Spell {
            Id = 85, Grade = 1, Heal = 100, Cost = 3, MinRange = 1, MaxRange = 6,
            Rows = [new SpellEffect { EffectId = Jondo.Unity.World.Combat.EffectSupport.FireHeal,
                DiceNum = 100, Forma = 'P', TargetMask = "a", Triggers = "I" }]
        };
        double Score() => MonsterTactics.ValueOfRows(board, cure, healer, 300, 286, [enemy]);
        Assert.Equal(450d, Score());
        ally.CurrentHP = 1000;
        Assert.Equal(0, Score());
    }

    [Fact]
    public void A_multi_hit_zone_that_would_drop_a_party_member_is_rejected()
    {
        var caster = Unit(1, 300);
        var ally = Unit(2, 286, 75);
        var enemy = Unit(-1, 272, 60);
        var board = new MonsterTactics.Board { Fighters = [caster, ally, enemy], PartyBot = true };
        var row = new SpellEffect { EffectId = 100, DiceNum = 50, Forma = 'C', Tamano = 1,
            TargetMask = "a,A", Triggers = "I" };
        var area = new MonsterTactics.Spell { Id = 86, Grade = 1, Cost = 3, Damage = 100,
            MinRange = 1, MaxRange = 9, Rows = [row, row] };
        double Score() => MonsterTactics.ValueOfRows(board, area, caster, 300, 272, [enemy]);
        Assert.Equal(0d, Score());
        ally.CurrentHP = 1000;
        Assert.True(Score() > 0);
    }

    [Fact]
    public void Healer_repositions_to_cover_the_injured_ally()
    {
        var bot = Unit(1, 300);
        bot.CurrentMP = 4;
        var ally = Unit(2, 216, 240);
        var enemy = Unit(-1, 370);
        var board = new MonsterTactics.Board { Fighters = [bot, ally, enemy], PartyBot = true };
        var heal = new MonsterTactics.Spell { Id = 84, Grade = 1, Heal = 100, Cost = 3, MaxRange = 3 };
        var path = MonsterTactics.Reposition(board, bot, [heal, Hit]);
        Assert.True(MapGeometry.Distance(path.Last(), ally.CellId) < MapGeometry.Distance(bot.CellId, ally.CellId));
        Assert.InRange(path.Count, 2, 5);
        Assert.True(MapGeometry.Distance(path.Last(), enemy.CellId) > 1);
    }
}
