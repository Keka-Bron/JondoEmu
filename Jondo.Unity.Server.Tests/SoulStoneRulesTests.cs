using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using Jondo.Unity.World.Fights;
using WorldQuestObjective = Jondo.Unity.World.Quests.QuestObjective;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class SoulStoneRulesTests
{
    [Fact]
    public void Soul_handovers_remove_exactly_the_requested_occurrences_from_stacked_stones()
    {
        var stone = new Equipment.Item { Uid = 10, Template = SoulCapture.FullStone, Position = Equipment.Bag, Quantity = 3 };
        stone.Effects.AddRange([
            new(SoulCapture.SoulEffect, 101, 1, 0),
            new(SoulCapture.NamedSoulEffect, 101, 2, 0),
            new(SoulCapture.SoulEffect, 202, 1, 0),
            new(705, 100, 1, 0),
        ]);
        long uid = 10;

        var plan = SoulCapture.PlanHandOver([stone], 101, 3, () => ++uid)!;
        var parts = Assert.Single(plan).Remaining;
        Assert.Equal(3, parts.Count);
        Assert.Equal(new[] { 10L, 11L, 12L }, parts.Select(p => p.Uid));
        Assert.Equal(new[] { 2, 0, 1 }, parts.Select(p => p.Effects.Count(e => SoulCapture.MonsterOf(e) == 101)));
        Assert.All(parts, p => Assert.Contains(p.Effects, e => SoulCapture.MonsterOf(e) == 202));
        Assert.All(parts, p => Assert.Contains(p.Effects, e => e.Effect == 705));
        Assert.Equal(3, stone.Effects.Count(SoulCapture.IsSoulEffect));
        Assert.Null(SoulCapture.PlanHandOver([stone], 101, 7, () => ++uid));
    }

    [Fact]
    public void Full_stone_effect_uses_the_native_monster_and_grade_fields()
    {
        var stone = new SoulCapture.Stone(SoulCapture.GuardianStone,
            [new SoulCapture.Soul(101, 3, 220, false, true)]);
        var stored = Assert.Single(stone.Effects);
        Assert.Equal(new ObjectEffect(SoulCapture.SoulEffect,
                new ObjectEffectCaseValueDice(new(101, 3, 0))),
            ItemEffectMessages.FromCatalogue.Effect(stored));
        Assert.Equal(101, SoulCapture.MonsterOf(stored));
        Assert.Equal(3, SoulCapture.GradeOf(stored));
    }

    [Theory]
    [InlineData(623, 101, 3, 0)]
    [InlineData(623, 101, 0, 3)]
    [InlineData(623, 0, 3, 101)]
    [InlineData(4058, 101, 3, 0)]
    public void Existing_soul_layouts_are_normalized_for_the_client(int action, int value, int num, int side)
    {
        Assert.Equal(new ObjectEffect(action, new ObjectEffectCaseValueDice(new(101, 3, 0))),
            ItemEffectMessages.FromCatalogue.Effect(new(action, value, num, side)));
    }

    [Fact]
    public void A_named_stone_keeps_its_release_metadata_and_all_captured_bosses()
    {
        var stone = new SoulCapture.Stone(SoulCapture.GuardianStone,
            [new(799, 1, 20, false, true), new(800, 2, 30, false, true)]);
        var named = SoulCapture.WithTemplate(stone, new Forgemagic.Template
        {
            Gid = 33681, Type = SoulCapture.GuardianType,
            Lines = [new(4057, 4, 808, 0), new(4058, 5, 0, 799)],
        });

        Assert.Equal(33681, named.Item);
        Assert.Equal(new[] { (4057, 0L, 4L, 808L), (4058, 799L, 1L, 0L), (4058, 800L, 2L, 0L) },
            named.Effects.Select(e => (e.Effect, e.Value, e.DiceNum, e.DiceSide)));
    }

    [Fact]
    public void Only_one_player_can_capture_the_fight_and_a_failed_claim_can_be_released()
    {
        var fight = new FightInstance(1, 1);
        Assert.True(fight.TryClaimSoulCapture(101));
        Assert.False(fight.TryClaimSoulCapture(202));
        fight.ReleaseSoulCapture(202);
        Assert.False(fight.TryClaimSoulCapture(202));
        fight.ReleaseSoulCapture(101);
        Assert.True(fight.TryClaimSoulCapture(202));
        Assert.False(fight.TryClaimSoulCapture(101));
    }

    [Fact]
    public void Shared_archmonster_capture_is_once_per_character_and_releases_only_that_character()
    {
        var fight = new FightInstance(1, 1);
        Assert.True(fight.TryClaimSoulCapture(101, shared: true));
        Assert.True(fight.TryClaimSoulCapture(202, shared: true));
        Assert.False(fight.TryClaimSoulCapture(101, shared: true));
        fight.ReleaseSoulCapture(202);
        Assert.False(fight.TryClaimSoulCapture(101, shared: true));
        Assert.True(fight.TryClaimSoulCapture(202, shared: true));
    }

    [Theory]
    [InlineData(1, 50)]
    [InlineData(50, 50)]
    [InlineData(51, 100)]
    [InlineData(100, 100)]
    [InlineData(101, 150)]
    [InlineData(150, 150)]
    [InlineData(151, 190)]
    [InlineData(190, 190)]
    [InlineData(191, 1000)]
    [InlineData(1000, 1000)]
    [InlineData(1001, 0)]
    public void Shared_capture_requires_the_smallest_sufficient_stone(int level, int power)
        => Assert.Equal(power, SoulCapture.MinimumPowerFor(level));

    [Fact]
    public void Eternal_Harvest_reset_policy_only_marks_steps_with_uncapturable_souls()
    {
        var step = new QuestStep
        {
            Objectives =
            [
                new WorldQuestObjective { TypeId = QuestCatalogue.BringSouls, Parameters = [6693, 101, 1] },
                new WorldQuestObjective { TypeId = QuestCatalogue.BringSouls, Parameters = [6693, 201, 1] },
            ],
        };

        Assert.True(Quests.HasClassicSoulObjective(step, id => id == 201, _ => false));
        Assert.False(Quests.HasClassicSoulObjective(step, id => id is 101 or 201, _ => false));
        Assert.False(Quests.HasClassicSoulObjective(step, _ => false, id => id is 101 or 201));
    }
}
